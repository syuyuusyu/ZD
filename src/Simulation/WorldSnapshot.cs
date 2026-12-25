using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public sealed partial class UnitWorld
{
    private const int MaxSnapshotUnits = 100_000;
    private const int MaxSnapshotOrders = 100_000;
    private const int MaxSnapshotEvents = 1_000_000;
    private const int MapCells = TestMap.Size * TestMap.Size;
    private const byte MeleeFlag = 1 << 6;
    private const byte BurnFlag = 1 << 7;

    // Scratch storage for the host's canonical order and the client's entity reconciliation.
    private readonly List<Unit> _snapshotUnits = new();
    private readonly List<Building> _snapshotBuildings = new();
    private readonly List<UnitOrder> _snapshotOrders = new();
    private readonly Dictionary<UnitOrder, int> _snapshotOrderIds = new();
    private readonly HashSet<int> _snapshotRemainingIds = new();

    internal void WriteSnapshot(BinaryWriter writer)
    {
        writer.Write7BitEncodedInt(Tick);
        writer.Write7BitEncodedInt(_lastEntityId);
        WriteAccounts(writer, _points);
        WriteAccounts(writer, _lastSequence);

        writer.Write((byte)Phase);
        writer.Write7BitEncodedInt(BaseId);
        writer.Write7BitEncodedInt(SecondBaseId);
        writer.Write7BitEncodedInt(ReadyMask);
        writer.Write7BitEncodedInt(Wave);
        writer.Write7BitEncodedInt(_waveTick);
        writer.Write(_startRequested);
        writer.Write7BitEncodedInt(PendingSpawns);
        writer.Write7BitEncodedInt(TotalSpawned);
        writer.Write(AssaultBlocked);
        foreach (int pending in _pendingFronts) writer.Write7BitEncodedInt(pending);

        _snapshotBuildings.Clear();
        _snapshotBuildings.AddRange(_buildings.Values);
        _snapshotBuildings.Sort((a, b) => a.Id.CompareTo(b.Id));
        writer.Write7BitEncodedInt(_snapshotBuildings.Count);
        foreach (var building in _snapshotBuildings) WriteBuilding(writer, building);
        _snapshotBuildings.Clear();

        _snapshotUnits.Clear();
        _snapshotUnits.AddRange(_units.Values);
        _snapshotUnits.Sort((a, b) => a.Id.CompareTo(b.Id));
        // Encode shared move orders once, even when hundreds of units queue the same leg.
        _snapshotOrders.Clear();
        _snapshotOrderIds.Clear();
        foreach (var unit in _snapshotUnits)
            foreach (var order in unit.Orders)
                if (_snapshotOrderIds.TryAdd(order, _snapshotOrders.Count)) _snapshotOrders.Add(order);

        writer.Write7BitEncodedInt(_snapshotOrders.Count);
        foreach (var order in _snapshotOrders) WriteOrder(writer, order);
        writer.Write7BitEncodedInt(_snapshotUnits.Count);
        foreach (var unit in _snapshotUnits) WriteUnit(writer, unit);
        _snapshotUnits.Clear();
        _snapshotOrders.Clear();
        _snapshotOrderIds.Clear();

        writer.Write7BitEncodedInt(_exits.Count);
        foreach (var (id, exit) in _exits.OrderBy(pair => pair.Key))
        {
            writer.Write7BitEncodedInt(id);
            writer.Write7BitEncodedInt(exit.Site.Id);
            WriteCell(writer, exit.Inside);
            WritePoint(writer, exit.Destination);
        }

        WriteEvents(writer, _combatEvents);
        WriteEvents(writer, _pendingNoise);
        WriteEvents(writer, _audibleNoise);
    }

    // A client applies only host snapshots and never advances Step. Pathfinding caches
    // and transient scratch state are reconstructed as needed and have no wire format.
    internal void ReadSnapshot(BinaryReader reader)
    {
        Tick = ReadNumber(reader);
        _lastEntityId = ReadNumber(reader);
        ReadAccounts(reader, _points);
        ReadAccounts(reader, _lastSequence);

        Phase = (DefensePhase)ReadByte(reader, (byte)DefensePhase.Defeat);
        BaseId = ReadNumber(reader, _lastEntityId);
        SecondBaseId = ReadNumber(reader, _lastEntityId);
        ReadyMask = ReadNumber(reader, 3);
        Wave = ReadNumber(reader, Waves.Length);
        _waveTick = ReadNumber(reader);
        _startRequested = reader.ReadBoolean();
        PendingSpawns = ReadNumber(reader);
        TotalSpawned = ReadNumber(reader);
        AssaultBlocked = reader.ReadBoolean();
        for (int i = 0; i < _pendingFronts.Length; i++) _pendingFronts[i] = ReadNumber(reader);

        ReadBuildings(reader);
        ReadOrders(reader);
        ReadUnits(reader);
        _snapshotOrders.Clear();

        _exits.Clear();
        int exitCount = ReadNumber(reader, _units.Count);
        for (int i = 0; i < exitCount; i++)
        {
            int id = ReadNumber(reader, _lastEntityId);
            int siteId = ReadNumber(reader, _lastEntityId);
            var inside = ReadCell(reader);
            var destination = ReadPosition(reader);
            if (!_units.TryGetValue(id, out var unit) || unit.IsZombie ||
                !_buildings.TryGetValue(siteId, out var site) ||
                !_exits.TryAdd(id, new Exit(site, inside, destination)))
                throw new InvalidDataException("Invalid construction exit.");
        }

        ReadEvents(reader, _combatEvents);
        ReadEvents(reader, _pendingNoise);
        ReadEvents(reader, _audibleNoise);
    }

    private static void WriteAccounts(BinaryWriter writer, Dictionary<int, int> accounts)
    {
        writer.Write7BitEncodedInt(accounts.Count);
        foreach (var (id, amount) in accounts.OrderBy(pair => pair.Key))
        {
            writer.Write7BitEncodedInt(id);
            writer.Write7BitEncodedInt(amount);
        }
    }

    private static void ReadAccounts(BinaryReader reader, Dictionary<int, int> accounts)
    {
        accounts.Clear();
        int count = ReadNumber(reader, 1024);
        for (int i = 0; i < count; i++)
            if (!accounts.TryAdd(reader.Read7BitEncodedInt(), ReadNumber(reader)))
                throw new InvalidDataException("Duplicate player account.");
    }

    private static void WriteBuilding(BinaryWriter writer, Building building)
    {
        writer.Write7BitEncodedInt(building.Id);
        writer.Write7BitEncodedInt(building.OwnerId);
        writer.Write((byte)building.Definition.Kind);
        WriteCell(writer, building.Origin);
        writer.Write7BitEncodedInt(building.Health);
        writer.Write7BitEncodedInt(building.ProgressTicks);
        writer.Write7BitEncodedInt(building.NextAttackTick);
        writer.Write((byte)((building.Clearing ? 1 : 0) | (building.Paused ? 2 : 0) |
            (building.NoiseOnResume ? 4 : 0)));
    }

    private void ReadBuildings(BinaryReader reader)
    {
        _snapshotRemainingIds.Clear();
        _snapshotRemainingIds.UnionWith(_buildings.Keys);
        _map.ResetOccupancy();
        int count = ReadNumber(reader, MapCells);
        int lastId = 0;
        for (int i = 0; i < count; i++)
        {
            int id = ReadEntityId(reader, ref lastId);
            int owner = ReadNumber(reader);
            var definition = BuildingDefinition.For((BuildingKind)reader.ReadByte());
            var origin = ReadCell(reader);
            if (owner == 0 || definition == null || origin.X + definition.Size > TestMap.Size ||
                origin.Y + definition.Size > TestMap.Size)
                throw new InvalidDataException("Invalid building.");

            if (!_buildings.TryGetValue(id, out var building) || building.OwnerId != owner ||
                building.Definition != definition || building.Origin != origin)
                _buildings[id] = building = new Building(id, owner, definition, origin);
            building.Health = ReadNumber(reader, definition.MaxHealth);
            building.ProgressTicks = ReadNumber(reader, definition.BuildTicks);
            building.NextAttackTick = ReadNumber(reader);
            byte flags = ReadByte(reader, 7);
            building.Clearing = (flags & 1) != 0;
            building.Paused = (flags & 2) != 0;
            building.NoiseOnResume = (flags & 4) != 0;
            for (int y = 0; y < definition.Size; y++)
            for (int x = 0; x < definition.Size; x++)
                if (_map.BuildingAt(origin + new Vector2I(x, y)) != 0)
                    throw new InvalidDataException("Overlapping buildings.");
            _map.RestoreBuilding(origin, definition.Size, id);
            _snapshotRemainingIds.Remove(id);
        }
        foreach (int id in _snapshotRemainingIds) _buildings.Remove(id);
        _snapshotRemainingIds.Clear();
    }

    private static void WriteOrder(BinaryWriter writer, UnitOrder order)
    {
        writer.Write((byte)order.Kind);
        WritePoint(writer, order.Target);
        writer.Write7BitEncodedInt(order.Version);
        writer.Write7BitEncodedInt(order.Members.Length);
        foreach (int id in order.Members) writer.Write7BitEncodedInt(id);
    }

    private void ReadOrders(BinaryReader reader)
    {
        _snapshotOrders.Clear();
        int count = ReadNumber(reader, MaxSnapshotOrders);
        for (int i = 0; i < count; i++)
        {
            var kind = (UnitOrderKind)ReadByte(reader, (byte)UnitOrderKind.AttackMove);
            var target = ReadPosition(reader);
            int version = ReadVersion(reader);
            int memberCount = ReadNumber(reader, MaxSnapshotUnits);
            if (memberCount == 0) throw new InvalidDataException("Empty movement order.");
            var members = new int[memberCount];
            for (int j = 0; j < members.Length; j++)
                members[j] = ReadNumber(reader, _lastEntityId);
            _snapshotOrders.Add(new UnitOrder(kind, target, members) { Version = version });
        }
    }

    private void WriteUnit(BinaryWriter writer, Unit unit)
    {
        writer.Write7BitEncodedInt(unit.Id);
        writer.Write7BitEncodedInt(unit.OwnerId);
        writer.Write((byte)unit.Definition.Type);
        bool moved = unit.Position != unit.PreviousPosition;
        writer.Write((byte)(((int)unit.State << 3) | (moved ? 1 : 0) |
            (unit.Holding ? 2 : 0) | (unit.Assailant ? 4 : 0) |
            (unit.MeleeMode ? MeleeFlag : 0) | (unit.Burning ? BurnFlag : 0)));
        writer.Write7BitEncodedInt(unit.HealthHundredths);
        WritePoint(writer, unit.Position);
        if (moved) WritePoint(writer, unit.PreviousPosition);
        writer.Write7BitEncodedInt(unit.TargetId);
        writer.Write7BitEncodedInt(unit.NextAttackTick);
        if (unit.Burning)
        {
            writer.Write7BitEncodedInt(unit.BurnSourceId);
            writer.Write7BitEncodedInt(unit.NextBurnTick);
            writer.Write7BitEncodedInt(unit.BurnUntilTick);
        }

        if (unit.IsZombie)
        {
            WriteZombie(writer, unit);
            return;
        }
        writer.Write7BitEncodedInt(unit.Experience);
        writer.Write7BitEncodedInt(unit.RegenAtTick);
        writer.Write7BitEncodedInt(unit.RouteVersion);
        WritePoint(writer, unit.Slot);
        WritePoint(writer, unit.FormationCenter);
        writer.Write7BitEncodedInt(unit.Route.Count);
        foreach (var point in unit.Route) WritePoint(writer, point);
        writer.Write7BitEncodedInt(unit.Orders.Count);
        foreach (var order in unit.Orders) writer.Write7BitEncodedInt(_snapshotOrderIds[order]);
    }

    private void ReadUnits(BinaryReader reader)
    {
        _snapshotRemainingIds.Clear();
        _snapshotRemainingIds.UnionWith(_units.Keys);
        ZombieCount = AssaultCount = 0;
        int count = ReadNumber(reader, MaxSnapshotUnits);
        int lastId = 0;
        for (int i = 0; i < count; i++)
        {
            int id = ReadEntityId(reader, ref lastId);
            int owner = ReadNumber(reader);
            var definition = UnitDefinition.For((UnitType)reader.ReadByte());
            if (definition == null || definition.IsZombie != (owner == 0))
                throw new InvalidDataException("Unknown unit type or incompatible owner.");
            byte flags = reader.ReadByte();
            var state = (ZombieState)((flags >> 3) & 7);
            bool assault = (flags & 4) != 0;
            bool melee = (flags & MeleeFlag) != 0;
            if (state > ZombieState.Windup || (owner != 0 && (assault || state == ZombieState.Windup)) ||
                (melee && definition.SecondaryWeapon == null) ||
                (assault && definition.InitialMapOnly) || _buildings.ContainsKey(id))
                throw new InvalidDataException("Invalid unit.");
            int health = ReadNumber(reader, definition.MaxHealth * 100);
            if (health == 0) throw new InvalidDataException("Dead unit in active roster.");
            var position = ReadPosition(reader);
            var previous = (flags & 1) != 0 ? ReadPosition(reader) : position;

            bool addToIndex;
            if (!_units.TryGetValue(id, out var unit) || unit.OwnerId != owner || unit.Assailant != assault ||
                unit.Definition.Type != definition.Type)
            {
                RemoveSnapshotUnit(id);
                _units[id] = unit = new Unit(id, owner, position, definition, assault);
                addToIndex = true;
            }
            else
            {
                addToIndex = (Vector2I)unit.Position != (Vector2I)position;
                if (addToIndex) _index.Remove(unit, unit.Position);
            }
            unit.RestorePosition(position, previous);
            if (addToIndex) _index.Add(unit);
            _snapshotRemainingIds.Remove(id);

            unit.HealthHundredths = health;
            unit.Holding = (flags & 2) != 0;
            unit.State = state;
            unit.TargetId = ReadNumber(reader, _lastEntityId);
            unit.NextAttackTick = ReadNumber(reader);
            unit.MeleeMode = melee;
            if ((flags & BurnFlag) != 0)
            {
                unit.BurnSourceId = ReadNumber(reader, _lastEntityId);
                unit.NextBurnTick = ReadNumber(reader);
                unit.BurnUntilTick = ReadNumber(reader);
                if (unit.BurnSourceId == 0 || unit.NextBurnTick <= Tick || unit.NextBurnTick > unit.BurnUntilTick)
                    throw new InvalidDataException("Invalid burn state.");
            }
            else unit.BurnSourceId = unit.NextBurnTick = unit.BurnUntilTick = 0;
            if (unit.IsZombie)
            {
                ZombieCount++;
                if (assault) AssaultCount++;
                ReadZombie(reader, unit);
                continue;
            }
            unit.Experience = ReadNumber(reader, definition.VeteranThreshold);
            unit.RegenAtTick = ReadNumber(reader);
            unit.RouteVersion = ReadVersion(reader);
            unit.Slot = ReadPoint(reader);
            unit.FormationCenter = ReadPoint(reader);
            unit.Route.Clear();
            int routeCount = ReadNumber(reader, MapCells + 1);
            for (int j = 0; j < routeCount; j++) unit.Route.Enqueue(ReadPoint(reader));
            unit.Orders.Clear();
            int orderCount = ReadNumber(reader, _snapshotOrders.Count);
            for (int j = 0; j < orderCount; j++)
                unit.Orders.Enqueue(_snapshotOrders[ReadNumber(reader, _snapshotOrders.Count - 1)]);
        }
        foreach (int id in _snapshotRemainingIds) RemoveSnapshotUnit(id);
        _snapshotRemainingIds.Clear();
    }

    private void RemoveSnapshotUnit(int id)
    {
        if (!_units.Remove(id, out var unit)) return;
        _index.Remove(unit, unit.Position);
        unit.Health = 0;
    }

    private static void WriteZombie(BinaryWriter writer, Unit unit)
    {
        writer.Write7BitEncodedInt(unit.AssaultBaseId);
        writer.Write7BitEncodedInt(unit.NextWanderTick);
        byte flags = (byte)((unit.Investigation.HasValue ? 1 : 0) |
            (unit.InvestigatedPoint.HasValue ? 2 : 0) | (unit.InvestigationEnded ? 4 : 0) |
            (unit.Approach != Vector2.Zero ? 8 : 0));
        writer.Write(flags);
        if (unit.Investigation is Vector2 investigation) WritePoint(writer, investigation);
        if (unit.InvestigatedPoint is Vector2 investigated)
        {
            WritePoint(writer, investigated);
            WritePoint(writer, unit.InvestigationStop);
            writer.Write7BitEncodedInt(unit.InvestigationVersion);
        }
        if ((flags & 8) != 0) WritePoint(writer, unit.Approach);
    }

    private void ReadZombie(BinaryReader reader, Unit unit)
    {
        unit.AssaultBaseId = ReadNumber(reader, _lastEntityId);
        unit.NextWanderTick = ReadNumber(reader);
        byte flags = ReadByte(reader, 15);
        unit.Investigation = (flags & 1) != 0 ? ReadPoint(reader) : null;
        unit.InvestigatedPoint = (flags & 2) != 0 ? ReadPoint(reader) : null;
        unit.InvestigationStop = unit.InvestigatedPoint.HasValue ? ReadPoint(reader) : Vector2.Zero;
        unit.InvestigationVersion = unit.InvestigatedPoint.HasValue ? ReadNumber(reader) : 0;
        unit.InvestigationEnded = (flags & 4) != 0;
        unit.Approach = (flags & 8) != 0 ? ReadPoint(reader) : Vector2.Zero;
    }

    private static void WriteEvents(BinaryWriter writer, List<CombatEvent> events)
    {
        writer.Write7BitEncodedInt(events.Count);
        foreach (var entry in events)
        {
            writer.Write7BitEncodedInt(entry.Tick);
            writer.Write7BitEncodedInt(entry.Sequence);
            writer.Write((byte)entry.Kind);
            writer.Write7BitEncodedInt(entry.SourceId);
            writer.Write7BitEncodedInt(entry.TargetId);
            WritePoint(writer, entry.From);
            WritePoint(writer, entry.To);
            writer.Write7BitEncodedInt(entry.Amount);
        }
    }

    private static void ReadEvents(BinaryReader reader, List<CombatEvent> events)
    {
        events.Clear();
        int count = ReadNumber(reader, MaxSnapshotEvents);
        for (int i = 0; i < count; i++)
            events.Add(new CombatEvent(ReadNumber(reader), ReadNumber(reader),
                (CombatEventKind)ReadByte(reader, (byte)CombatEventKind.Death),
                ReadNumber(reader), ReadNumber(reader), ReadPoint(reader), ReadPoint(reader), ReadNumber(reader)));
    }

    private int ReadEntityId(BinaryReader reader, ref int lastId)
    {
        int id = ReadNumber(reader, _lastEntityId);
        if (id <= lastId) throw new InvalidDataException("Entity IDs must increase.");
        lastId = id;
        return id;
    }

    private static int ReadNumber(BinaryReader reader, int max = int.MaxValue)
    {
        int value = reader.Read7BitEncodedInt();
        if (value < 0 || value > max) throw new InvalidDataException("Snapshot number outside allowed range.");
        return value;
    }

    private static int ReadVersion(BinaryReader reader)
    {
        int version = reader.Read7BitEncodedInt();
        if (version < -1) throw new InvalidDataException("Invalid order or route version.");
        return version;
    }

    private static byte ReadByte(BinaryReader reader, byte max)
    {
        byte value = reader.ReadByte();
        if (value > max) throw new InvalidDataException("Invalid snapshot enum or flags.");
        return value;
    }

    private static void WriteCell(BinaryWriter writer, Vector2I cell)
    {
        writer.Write((byte)cell.X);
        writer.Write((byte)cell.Y);
    }

    private static Vector2I ReadCell(BinaryReader reader)
    {
        return new Vector2I(ReadByte(reader, TestMap.Size - 1), ReadByte(reader, TestMap.Size - 1));
    }

    private static void WritePoint(BinaryWriter writer, Vector2 point)
    {
        writer.Write(point.X);
        writer.Write(point.Y);
    }

    private static Vector2 ReadPoint(BinaryReader reader)
    {
        var point = new Vector2(reader.ReadSingle(), reader.ReadSingle());
        if (!float.IsFinite(point.X) || !float.IsFinite(point.Y)) throw new InvalidDataException("Invalid snapshot point.");
        return point;
    }

    private static Vector2 ReadPosition(BinaryReader reader)
    {
        var position = ReadPoint(reader);
        if (!InBounds(position)) throw new InvalidDataException("Snapshot position outside the map.");
        return position;
    }
}
