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
    private const byte MeleeFlag = 1 << 6;
    private const byte BurnFlag = 1 << 7;
    private const byte ZombieRegenFlag = 1 << 5;
    private const int DifficultyShift = 5;
    private const byte DifficultyMask = 3 << DifficultyShift;
    private const byte EconomyFlag = 1 << 7;
    private const byte ObserverFlag = 1 << 5;
    // Optional extensions keep snapshots from older developer saves readable.
    private const byte RepairFlag = 1 << 6;
    private const byte RallyFlag = 1 << 7;
    private const byte GarrisonTypeFlag = 1 << 7;
    private readonly Dictionary<int, int> _snapshotGarrisons = new();

    // Scratch storage for the host's canonical order and the client's entity reconciliation.
    private readonly List<Unit> _snapshotUnits = new();
    private readonly List<Building> _snapshotBuildings = new();
    private readonly List<UnitOrder> _snapshotOrders = new();
    private readonly Dictionary<UnitOrder, int> _snapshotOrderIds = new();
    private readonly HashSet<int> _snapshotRemainingIds = new();
    private int _collectionTerrainVersion = -1;

    internal void WriteSnapshot(BinaryWriter writer)
    {
        writer.Write7BitEncodedInt(Tick);
        writer.Write7BitEncodedInt(_lastEntityId);
        WriteAccounts(writer, _points);
        WriteAccounts(writer, _lastSequence);

        writer.Write((byte)((int)Phase | ((int)Difficulty << DifficultyShift) | (EconomyEnabled ? EconomyFlag : 0)));
        if (EconomyEnabled)
            for (int player = 1; player <= 2; player++)
            {
                var stock = _stock[player];
                writer.Write7BitEncodedInt(stock.Gold);
                writer.Write7BitEncodedInt(stock.Wood);
                writer.Write7BitEncodedInt(stock.Stone);
                writer.Write7BitEncodedInt(stock.Iron);
                writer.Write7BitEncodedInt(stock.Oil);
                writer.Write7BitEncodedInt(_tech[player]);
                writer.Write((byte)_saleRemainder[player]);
            }
        writer.Write7BitEncodedInt(BaseId);
        writer.Write7BitEncodedInt(SecondBaseId);
        writer.Write7BitEncodedInt(ReadyMask);
        writer.Write7BitEncodedInt(Wave);
        writer.Write7BitEncodedInt(_waveTick);
        writer.Write(_startRequested);
        writer.Write7BitEncodedInt(PendingSpawns);
        writer.Write7BitEncodedInt(TotalSpawned);
        if (Survival && Wave == WaveCount) writer.Write7BitEncodedInt(MobilizedCount);
        writer.Write(AssaultBlocked);
        foreach (int pending in _pendingFronts) writer.Write7BitEncodedInt(pending);

        _snapshotUnits.Clear();
        _snapshotUnits.AddRange(_units.Values);
        _snapshotUnits.Sort((a, b) => a.Id.CompareTo(b.Id));
        // Encode shared move orders once, even when hundreds of units queue the same leg.
        _snapshotOrders.Clear();
        _snapshotOrderIds.Clear();
        foreach (var unit in _snapshotUnits)
            foreach (var order in unit.Orders)
                if (_snapshotOrderIds.TryAdd(order, _snapshotOrders.Count)) _snapshotOrders.Add(order);

        _snapshotBuildings.Clear();
        _snapshotBuildings.AddRange(_buildings.Values);
        _snapshotBuildings.Sort((a, b) => a.Id.CompareTo(b.Id));
        if (_map.RandomEconomy) WriteSavedDoomTown(writer);
        writer.Write7BitEncodedInt(_snapshotBuildings.Count);
        foreach (var building in _snapshotBuildings) WriteBuilding(writer, building);
        _snapshotBuildings.Clear();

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

        writer.Write7BitEncodedInt(_acidShots.Count);
        foreach (var shot in _acidShots)
        {
            writer.Write7BitEncodedInt(shot.SourceId);
            WritePoint(writer, shot.From);
            WritePoint(writer, shot.To);
            writer.Write7BitEncodedInt(shot.ImpactTick);
        }

        WriteEvents(writer, _combatEvents);
        WriteEvents(writer, _pendingNoise);
        WriteEvents(writer, _audibleNoise);
    }

    // Random-map guests need the same continuation data as a resumed game.
    // An existing spatial index may have a different order even in a sorted host bucket.
    internal void WriteLanContinuation(BinaryWriter writer)
    {
        WriteFormations(writer);
        WriteIterationOrder(writer, _units);
        WriteIterationOrder(writer, _buildings);
        WriteSpatialOrder(writer, includeSorted: true);
        WriteLocalPaths(writer);
    }

    internal void ReadLanContinuation(BinaryReader reader)
    {
        _sightVersion = _assaultVersion = -1;
        ReadFormations(reader);
        RestoreOrder(_units);
        RestoreOrder(_buildings);
        ReadSpatialOrder(reader);
        _localPaths.Clear();
        ReadLocalPaths(reader);

        // Preserve the dictionary's free slots when both peers removed the same
        // entities. Rebuilding a matching dictionary would change future insertion order.
        void RestoreOrder<T>(Dictionary<int, T> entities)
        {
            long start = reader.BaseStream.Position;
            foreach (int id in entities.Keys)
            {
                if (id == reader.Read7BitEncodedInt()) continue;
                reader.BaseStream.Position = start;
                ReadIterationOrder(reader, entities);
                break;
            }
        }
    }

    internal void ReadSnapshot(BinaryReader reader, bool legacyRepair = false)
    {
        ResetWideFields();
        Tick = ReadNumber(reader);
        _lastEntityId = ReadNumber(reader);
        ReadAccounts(reader, _points);
        ReadAccounts(reader, _lastSequence);

        byte phase = reader.ReadByte();
        EconomyEnabled = (phase & EconomyFlag) != 0;
        Difficulty = (HordeDifficulty)((phase & DifficultyMask) >> DifficultyShift);
        if (Difficulty > HordeDifficulty.Maximum || (Survival && !EconomyEnabled))
            throw new InvalidDataException("Invalid horde difficulty.");
        Phase = (DefensePhase)(phase & ~(EconomyFlag | DifficultyMask));
        if (Phase > DefensePhase.Defeat) throw new InvalidDataException("Invalid defense phase.");
        if (EconomyEnabled)
        {
            Array.Clear(_economyUnits);
            for (int player = 1; player <= 2; player++)
            {
                int limit = EconomyRules.MaxStorage;
                if (_map.RandomEconomy)
                {
                    int across = (_map.BuildArea.Size.X + EconomyRules.WarehouseMargin) /
                        (EconomyRules.WarehouseSize + EconomyRules.WarehouseMargin);
                    limit = EconomyRules.Capacity + EconomyRules.WarehouseStorage * across * across;
                }
                _stock[player] = new Price(ReadNumber(reader, limit * EconomyRules.GoldStorageFactor),
                    ReadNumber(reader, limit), ReadNumber(reader, limit), ReadNumber(reader, limit),
                    Oil: ReadNumber(reader, limit));
                _tech[player] = ReadNumber(reader);
                if (!EconomyRules.ValidResearch(_tech[player]))
                    throw new InvalidDataException("Invalid research flags.");
                _saleRemainder[player] = ReadByte(reader, EconomyRules.TradeSize - 1);
            }
        }
        BaseId = ReadNumber(reader, _lastEntityId);
        SecondBaseId = ReadNumber(reader, _lastEntityId);
        ReadyMask = ReadNumber(reader, 3);
        Wave = ReadNumber(reader, WaveCount);
        _waveTick = ReadNumber(reader);
        _startRequested = reader.ReadBoolean();
        PendingSpawns = ReadNumber(reader);
        TotalSpawned = ReadNumber(reader);
        MobilizedCount = Survival && Wave == WaveCount ? ReadNumber(reader, MaxSnapshotUnits) : 0;
        if (Phase == DefensePhase.Preparing && MobilizedCount != 0)
            throw new InvalidDataException("Premature mobilization.");
        AssaultBlocked = reader.ReadBoolean();
        for (int i = 0; i < _pendingFronts.Length; i++) _pendingFronts[i] = ReadNumber(reader);

        var doomSites = ReadBuildings(reader, legacyRepair);
        ReadOrders(reader, doomSites);
        ReadUnits(reader, doomSites);
        _snapshotOrders.Clear();

        _exits.Clear();
        int exitCount = ReadNumber(reader, _units.Count);
        for (int i = 0; i < exitCount; i++)
        {
            int id = ReadNumber(reader, _lastEntityId);
            int siteId = ReadNumber(reader, _lastEntityId);
            var inside = ReadCell(reader);
            var destination = ReadPosition(reader);
            if (!_units.TryGetValue(id, out var unit) || unit.IsZombie || unit.Garrisoned ||
                !_buildings.TryGetValue(siteId, out var site) ||
                !_exits.TryAdd(id, new Exit(site, inside, destination)))
                throw new InvalidDataException("Invalid construction exit.");
        }

        ReadAcidShots(reader);
        ReadEvents(reader, _combatEvents);
        ReadEvents(reader, _pendingNoise);
        ReadEvents(reader, _audibleNoise);
        Fog?.Update();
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

    private void WriteBuilding(BinaryWriter writer, Building building)
    {
        writer.Write7BitEncodedInt(building.Id);
        writer.Write7BitEncodedInt(building.OwnerId);
        writer.Write((byte)building.Definition.Kind);
        if (building.Definition.IsGate) writer.Write((byte)building.Definition.Direction);
        WriteCell(writer, building.Origin);
        writer.Write7BitEncodedInt(building.Health);
        writer.Write7BitEncodedInt(building.ProgressTicks);
        writer.Write7BitEncodedInt(building.NextAttackTick);
        writer.Write((byte)((building.Clearing ? 1 : 0) | (building.Paused ? 2 : 0) |
            (building.NoiseOnResume ? 4 : 0) | (building.Infected ? 8 : 0) | (building.Upgrading ? 16 : 0) |
            (building.HasObserver ? ObserverFlag : 0) |
            (building.RepairAllowedTick > 0 ? RepairFlag : 0) |
            (building.RallyPoint.HasValue ? RallyFlag : 0)));
        if (building.RepairAllowedTick > 0) writer.Write7BitEncodedInt(building.RepairAllowedTick);
        if (building.RallyPoint is Vector2 rally) WritePoint(writer, rally);
        if (!EconomyEnabled) return;
        if (DeveloperEnabled)
            writer.Write((byte)((building.FreeConstruction ? 1 : 0) | (building.FreeUpgrade ? 2 : 0) |
                                (building.FreeJobs << 2)));
        if (building.Upgrading) writer.Write7BitEncodedInt(building.UpgradeTicks);
        if (EconomyRules.IsTimedCollector(building.Definition.Kind))
            writer.Write7BitEncodedInt(building.HarvestTicks);
        writer.Write((byte)building.Jobs.Count);
        if (building.Jobs.Count == 0) return;
        foreach (var product in building.Jobs) writer.Write((byte)product);
        writer.Write7BitEncodedInt(building.WorkTicks);
    }

    private Dictionary<int, DoomBuilding> ReadBuildings(BinaryReader reader, bool legacyRepair)
    {
        bool collectionsChanged = _collectionTerrainVersion != _map.TerrainVersion;
        bool gridChanged = false;
        bool observerClaimed = false;
        _warehouses.Clear();
        _markets.Clear();
        _banks.Clear();
        _wonders.Clear();
        _snapshotRemainingIds.Clear();
        _snapshotRemainingIds.UnionWith(_buildings.Keys);
        _map.ResetOccupancy();
        var doomSites = _map.RandomEconomy ? ReadSavedDoomTown(reader) : null;
        int count = ReadNumber(reader, _map.Extent * _map.Extent);
        int lastId = 0;
        for (int i = 0; i < count; i++)
        {
            int id = ReadEntityId(reader, ref lastId);
            int owner = ReadNumber(reader);
            var definition = DefinitionFor((BuildingKind)reader.ReadByte());
            if (definition?.IsGate == true)
                definition = DefinitionFor(definition.Kind, (GateDirection)ReadByte(reader, (byte)GateDirection.DiagonalUp));
            var origin = ReadCell(reader);
            if (owner == 0 || (EconomyEnabled && owner > 2) || definition == null || origin.X + definition.Size > _map.Extent ||
                origin.Y + definition.Size > _map.Extent || doomSites?.ContainsKey(id) == true)
                throw new InvalidDataException("Invalid building.");

            bool observerHost = EconomyEnabled && definition.Kind == BuildingKind.Headquarters && IsObserverHost(id, owner);
            int health = ReadNumber(reader, observerHost ? EconomyRules.ObserverHeadquarters.MaxHealth : definition.MaxHealth);
            int progress = ReadNumber(reader, definition.BuildTicks);
            int nextAttack = ReadNumber(reader);
            byte flags = reader.ReadByte();
            if (legacyRepair && (flags & ObserverFlag) != 0)
                flags = (byte)((flags & ~ObserverFlag) | RepairFlag);
            int allowed = RepairFlag | (observerHost ? 31 | ObserverFlag : EconomyEnabled ? 31 : 7);
            if (EconomyEnabled && definition.SupportsRally && progress == definition.BuildTicks)
                allowed |= RallyFlag;
            if ((flags & ~allowed) != 0) throw new InvalidDataException("Invalid building flags.");
            if ((flags & ObserverFlag) != 0)
            {
                if ((flags & ~RepairFlag) != ObserverFlag || health == 0 || progress != definition.BuildTicks ||
                    !DeveloperEnabled && (_tech[owner] & EconomyRules.ObserverUnlockFlag) == 0)
                    throw new InvalidDataException("Invalid Observer installation.");
                definition = EconomyRules.ObserverHeadquarters;
            }
            else if (health > definition.MaxHealth) throw new InvalidDataException("Invalid building health.");

            if (!_buildings.TryGetValue(id, out var building) || building.OwnerId != owner ||
                building.Definition != definition || building.Origin != origin)
            {
                // Recalculate food after restoring all footprints, including walls.
                collectionsChanged = true;
                gridChanged |= PowerGridRules.IsSource(definition.Kind) ||
                    building != null && PowerGridRules.IsSource(building.Definition.Kind);
                _buildings[id] = building = new Building(id, owner, definition, origin)
                {
                    // A later topology change in this frame refreshes all sites together.
                    Powered = HasPower(definition, origin)
                };
            }
            bool wasSource = building.Complete && !building.Infected && building.Health > 0;
            building.Health = health;
            building.ProgressTicks = progress;
            building.NextAttackTick = nextAttack;
            building.RepairAllowedTick = (flags & RepairFlag) == 0 ? 0 : ReadNumber(reader);
            if ((long)building.RepairAllowedTick > (long)Tick + 5 * TicksPerSecond)
                throw new InvalidDataException("Invalid repair cooldown.");
            building.RallyPoint = (flags & RallyFlag) != 0 ? ReadPosition(reader) : null;
            building.Clearing = (flags & 1) != 0;
            building.Paused = (flags & 2) != 0;
            building.NoiseOnResume = (flags & 4) != 0;
            building.Infected = (flags & 8) != 0;
            if (DeveloperEnabled)
            {
                byte paid = ReadByte(reader, 127);
                building.FreeConstruction = (paid & 1) != 0;
                building.FreeUpgrade = (paid & 2) != 0;
                building.FreeJobs = paid >> 2;
                if (building.FreeUpgrade && (flags & 16) == 0)
                    throw new InvalidDataException("Unexpected trial upgrade flag.");
            }
            building.UpgradeTicks = -1;
            if ((flags & 16) != 0)
            {
                var target = UpgradeRule(building);
                if (!building.Complete || building.Paused || building.Clearing || target == null ||
                    (target.Requires is Product tech && !building.FreeUpgrade && !EconomyRules.IsResearched(_tech[owner], tech)))
                    throw new InvalidDataException("Invalid building upgrade.");
                building.UpgradeTicks = ReadNumber(reader, target.Definition.BuildTicks - 1);
            }
            if (PowerGridRules.IsSource(definition.Kind))
                gridChanged |= wasSource != (building.Complete && !building.Infected && building.Health > 0);
            if (EconomyEnabled) ReadProduction(reader, building);
            if (observerHost && ClaimsObserver(building))
            {
                if (observerClaimed) throw new InvalidDataException("Duplicate Observer installation.");
                observerClaimed = true;
            }
            for (int j = 0; j < definition.CellCount; j++)
            {
                var cell = definition.CellAt(origin, j);
                if (!_map.InBounds(cell) || _map.BuildingAt(cell) != 0 || EconomyEnabled &&
                    CheckFoundation(definition.Kind, _map[cell], true) != CommandResult.Success)
                    throw new InvalidDataException("Invalid building footprint.");
            }
            _map.RestoreBuilding(building);
            if (definition.Kind == BuildingKind.Warehouse) _warehouses.Add(building);
            if (definition.Kind == BuildingKind.Market) _markets.Add(building);
            if (definition.Kind == BuildingKind.Bank) _banks.Add(building);
            if (EconomyRules.IsWonder(definition.Kind) && !_wonders.TryAdd(definition.Kind, building))
                throw new InvalidDataException("Duplicate wonder.");
            _snapshotRemainingIds.Remove(id);
        }
        foreach (int id in _snapshotRemainingIds)
        {
            if (!_buildings.Remove(id, out var removed) || !EconomyEnabled) continue;
            collectionsChanged = true;
            gridChanged |= PowerGridRules.IsSource(removed.Definition.Kind);
        }
        _snapshotRemainingIds.Clear();
        // Progress, damage and infection do not change the collection area.
        if (EconomyEnabled && collectionsChanged) RebuildCollections();
        if (EconomyEnabled && gridChanged) RebuildPowerGrid(promoteAcademy: false);
        _collectionTerrainVersion = EconomyEnabled ? _map.TerrainVersion : -1;
        return doomSites;
    }

    private void ReadProduction(BinaryReader reader, Building building)
    {
        var kind = building.Definition.Kind;
        if (!building.FreeConstruction && EconomyRules.Building(kind).Requires is Product prerequisite &&
            !EconomyRules.IsResearched(_tech[building.OwnerId], prerequisite))
            throw new InvalidDataException("Building technology is missing.");
        if (building.Infected && (!building.Complete || EconomyRules.Building(kind).Defense == 0))
            throw new InvalidDataException("Invalid infected building.");
        if (EconomyRules.IsTimedCollector(kind))
            building.HarvestTicks = ReadNumber(reader, building.Complete ? EconomyRules.HarvestPeriod - 1 : 0);
        building.Jobs.Clear();
        int count = ReadByte(reader, EconomyRules.QueueLimit);
        if (building.FreeJobs >> count != 0) throw new InvalidDataException("Unexpected trial queue flags.");
        for (int i = 0; i < count; i++)
        {
            var product = (Product)reader.ReadByte();
            var item = EconomyRules.Item(product);
            int tech = _tech[building.OwnerId];
            bool free = (building.FreeJobs & (1 << i)) != 0;
            if (!building.Complete || item == null || item.Facility != kind)
                throw new InvalidDataException("Invalid production queue.");
            if (product == Product.Observer)
            {
                if (count != 1 || building.HasObserver || building.Health == 0 || building.Infected ||
                    !IsObserverHost(building.Id, building.OwnerId) ||
                    (!free && (tech & EconomyRules.ObserverUnlockFlag) == 0))
                    throw new InvalidDataException("Invalid Observer installation queue.");
            }
            else if ((free && item.Unit == null) ||
                (!free && !item.PrerequisitesMet(tech)) ||
                (item.Unit == null && (building.Jobs.Contains(product) || EconomyRules.IsResearched(tech, product))))
                throw new InvalidDataException("Invalid production queue.");
            building.Jobs.Add(product);
        }
        building.WorkTicks = 0;
        if (count == 0) return;
        var first = building.Jobs[0];
        int workLimit = EconomyRules.Item(first).Ticks;
        if (first == Product.Observer) workLimit--;
        building.WorkTicks = ReadNumber(reader, workLimit);
    }

    private void WriteOrder(BinaryWriter writer, UnitOrder order)
    {
        writer.Write((byte)order.Kind);
        WritePoint(writer, order.Target);
        writer.Write7BitEncodedInt(order.Version);
        writer.Write7BitEncodedInt(order.Members.Length);
        foreach (int id in order.Members) writer.Write7BitEncodedInt(id);
        if (_map.RandomEconomy) writer.Write7BitEncodedInt(order.Focus?.Id ?? 0);
        if (order.Kind == UnitOrderKind.Patrol) writer.Write(order.PatrolOrigin);
        if (order.Kind == UnitOrderKind.AttackUnit) writer.Write7BitEncodedInt(order.TargetUnitId);
    }

    private void ReadOrders(BinaryReader reader, Dictionary<int, DoomBuilding> doomSites)
    {
        _snapshotOrders.Clear();
        int count = ReadNumber(reader, MaxSnapshotOrders);
        for (int i = 0; i < count; i++)
        {
            var kind = (UnitOrderKind)ReadByte(reader, (byte)UnitOrderKind.AttackUnit);
            var target = ReadPosition(reader);
            int version = ReadVersion(reader);
            int memberCount = ReadNumber(reader, MaxSnapshotUnits);
            if (memberCount == 0) throw new InvalidDataException("Empty movement order.");
            var members = new int[memberCount];
            for (int j = 0; j < members.Length; j++)
                members[j] = ReadNumber(reader, _lastEntityId);
            DoomBuilding focus = null;
            if (doomSites != null)
            {
                int focusId = ReadNumber(reader, _lastEntityId);
                if (focusId != 0 && (kind != UnitOrderKind.AttackMove || !doomSites.TryGetValue(focusId, out focus) ||
                    !new Rect2I(focus.Origin, Vector2I.One * focus.Size).HasPoint((Vector2I)target)))
                    throw new InvalidDataException("Invalid Doom Town attack order.");
            }
            bool patrolOrigin = kind == UnitOrderKind.Patrol && ReadByte(reader, 1) != 0;
            if (patrolOrigin && memberCount != 1)
                throw new InvalidDataException("A patrol return point must belong to one unit.");
            // A queued target can die before its turn. IDs are never reused.
            int targetUnitId = kind == UnitOrderKind.AttackUnit ? ReadNumber(reader, _lastEntityId) : 0;
            if (kind == UnitOrderKind.AttackUnit && targetUnitId == 0)
                throw new InvalidDataException("Missing attack target.");
            _snapshotOrders.Add(new UnitOrder(kind, target, members)
            {
                Version = version, Focus = focus, PatrolOrigin = patrolOrigin, TargetUnitId = targetUnitId
            });
        }
    }

    private void WriteUnit(BinaryWriter writer, Unit unit)
    {
        writer.Write7BitEncodedInt(unit.Id);
        writer.Write7BitEncodedInt(unit.OwnerId);
        writer.Write((byte)((int)unit.Definition.Type | (unit.GarrisonId != 0 ? GarrisonTypeFlag : 0)));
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
        if (unit.GarrisonId != 0)
        {
            writer.Write7BitEncodedInt(unit.GarrisonId);
            writer.Write(unit.Garrisoned);
        }
    }

    private void ReadUnits(BinaryReader reader, Dictionary<int, DoomBuilding> doomSites)
    {
        _snapshotGarrisons.Clear();
        _snapshotRemainingIds.Clear();
        _snapshotRemainingIds.UnionWith(_units.Keys);
        ZombieCount = AssaultCount = 0;
        int initialMapAttackers = 0;
        int count = ReadNumber(reader, MaxSnapshotUnits);
        int lastId = 0;
        for (int i = 0; i < count; i++)
        {
            int id = ReadEntityId(reader, ref lastId);
            int owner = ReadNumber(reader);
            byte type = reader.ReadByte();
            bool hasTower = (type & GarrisonTypeFlag) != 0;
            var definition = Rules.For((UnitType)(type & ~GarrisonTypeFlag));
            if (hasTower && (owner == 0 || !EconomyEnabled))
                throw new InvalidDataException("Invalid garrison owner.");
            if (definition == null || definition.IsZombie != (owner == 0) || (EconomyEnabled && owner > 2))
                throw new InvalidDataException("Unknown unit type or incompatible owner.");
            byte flags = reader.ReadByte();
            var state = (ZombieState)((flags >> 3) & 7);
            bool assault = (flags & 4) != 0;
            bool melee = (flags & MeleeFlag) != 0;
            if ((state == ZombieState.Vaulting && definition.Type != UnitType.Vaulter) ||
                (owner != 0 && (assault || state == ZombieState.Windup)) ||
                (melee && definition.SecondaryWeapon == null) ||
                (assault && definition.InitialMapOnly && ++initialMapAttackers > MobilizedCount) ||
                _buildings.ContainsKey(id) || doomSites?.ContainsKey(id) == true)
                throw new InvalidDataException("Invalid unit.");
            int health = ReadNumber(reader, definition.MaxHealth * 100);
            if (health == 0) throw new InvalidDataException("Dead unit in active roster.");
            var position = ReadPosition(reader);
            if (definition.NeedsWidePath && !CanStandWide(position))
                throw new InvalidDataException("Invalid wide unit footprint.");
            var previous = (flags & 1) != 0 ? ReadPosition(reader) : position;

            bool addToIndex;
            if (!_units.TryGetValue(id, out var unit) || unit.OwnerId != owner || unit.Assailant != assault ||
                unit.Definition.Type != definition.Type)
            {
                RemoveSnapshotUnit(id);
                _units[id] = unit = new Unit(id, owner, position, definition, assault);
                Fog?.Add(unit);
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
            if (EconomyEnabled) ChangeEconomyUnits(unit, 1);
            unit.Experience = ReadNumber(reader, definition.VeteranThreshold);
            unit.RegenAtTick = ReadRegenAtTick(reader, unit);
            unit.RouteVersion = ReadVersion(reader);
            unit.Slot = ReadPoint(reader);
            unit.FormationCenter = ReadPoint(reader);
            unit.Route.Clear();
            int routeCount = ReadNumber(reader, _map.Extent * _map.Extent + 1);
            for (int j = 0; j < routeCount; j++) unit.Route.Enqueue(ReadPoint(reader));
            unit.Orders.Clear();
            int orderCount = ReadNumber(reader, _snapshotOrders.Count);
            for (int j = 0; j < orderCount; j++)
                unit.Orders.Enqueue(_snapshotOrders[ReadNumber(reader, _snapshotOrders.Count - 1)]);
            unit.GarrisonId = 0;
            unit.Garrisoned = false;
            if (!hasTower) continue;
            int towerId = ReadNumber(reader, _lastEntityId);
            bool inside = ReadByte(reader, 1) == 1;
            int reserved = _snapshotGarrisons.GetValueOrDefault(towerId) + 1;
            if (!_buildings.TryGetValue(towerId, out var tower) || !tower.Definition.IsWatchtower ||
                !tower.Complete || tower.Infected || tower.OwnerId != owner || !CanGarrison(unit) ||
                reserved > GarrisonCapacity || (inside
                    ? position != tower.Center || unit.CurrentOrder is not (null or UnitOrderKind.AttackUnit) ||
                        routeCount != 0 || melee
                    : orderCount != 1 || unit.Holding || unit.CurrentOrder != UnitOrderKind.Move ||
                        unit.Destination != tower.Center || unit.Orders.Peek().Members is not [var member] || member != id))
                throw new InvalidDataException("Invalid watchtower reservation.");
            _snapshotGarrisons[towerId] = reserved;
            unit.GarrisonId = towerId;
            unit.Garrisoned = inside;
        }
        foreach (int id in _snapshotRemainingIds) RemoveSnapshotUnit(id);
        _snapshotRemainingIds.Clear();
    }

    private void RemoveSnapshotUnit(int id)
    {
        if (!_units.Remove(id, out var unit)) return;
        _index.Remove(unit, unit.Position);
        Fog?.Remove(unit);
        unit.Health = 0;
    }

    private int ReadRegenAtTick(BinaryReader reader, Unit unit)
    {
        int tick = ReadNumber(reader);
        if (tick != 0 && (tick - Tick is <= 0 or > RegenDelay || unit.Definition.RegenFactor <= 0 ||
            unit.HealthHundredths >= unit.Definition.MaxHealth * 100))
            throw new InvalidDataException("Invalid regeneration state.");
        return tick;
    }

    private void WriteZombie(BinaryWriter writer, Unit unit)
    {
        writer.Write7BitEncodedInt(unit.AssaultBaseId);
        writer.Write7BitEncodedInt(unit.NextWanderTick);
        byte flags = (byte)((unit.Investigation.HasValue ? 1 : 0) |
            (unit.InvestigatedPoint.HasValue ? 2 : 0) | (unit.InvestigationEnded ? 4 : 0) |
            (unit.Approach != Vector2.Zero ? 8 : 0) | (unit.AggroSourceId != 0 ? 16 : 0) |
            (unit.RegenAtTick != 0 ? ZombieRegenFlag : 0));
        writer.Write(flags);
        if (unit.Investigation is Vector2 investigation) WritePoint(writer, investigation);
        if (unit.InvestigatedPoint is Vector2 investigated)
        {
            WritePoint(writer, investigated);
            WritePoint(writer, unit.InvestigationStop);
            writer.Write7BitEncodedInt(unit.InvestigationVersion);
        }
        if ((flags & 8) != 0) WritePoint(writer, unit.Approach);
        if ((flags & 16) != 0)
        {
            writer.Write7BitEncodedInt(unit.AggroSourceId);
            writer.Write7BitEncodedInt(unit.AggroUntilTick);
        }
        if ((flags & ZombieRegenFlag) != 0) writer.Write7BitEncodedInt(unit.RegenAtTick);
        if (unit.Definition.Type != UnitType.Vaulter) return;
        writer.Write((sbyte)unit.VaultDirection.X);
        writer.Write((sbyte)unit.VaultDirection.Y);
        if (unit.State == ZombieState.Vaulting) writer.Write7BitEncodedInt(unit.VaultEndTick);
        else if (unit.VaultDirection != Vector2I.Zero) WriteCell(writer, unit.VaultLanding);
    }

    private void ReadZombie(BinaryReader reader, Unit unit)
    {
        unit.AssaultBaseId = ReadNumber(reader, _lastEntityId);
        unit.NextWanderTick = ReadNumber(reader);
        byte flags = ReadByte(reader, 63);
        unit.Investigation = (flags & 1) != 0 ? ReadPoint(reader) : null;
        unit.InvestigatedPoint = (flags & 2) != 0 ? ReadPoint(reader) : null;
        unit.InvestigationStop = unit.InvestigatedPoint.HasValue ? ReadPoint(reader) : Vector2.Zero;
        unit.InvestigationVersion = unit.InvestigatedPoint.HasValue ? ReadNumber(reader) : 0;
        unit.InvestigationEnded = (flags & 4) != 0;
        unit.Approach = (flags & 8) != 0 ? ReadPoint(reader) : Vector2.Zero;
        if ((flags & 16) != 0)
        {
            unit.AggroSourceId = ReadNumber(reader, _lastEntityId);
            unit.AggroUntilTick = ReadNumber(reader);
            if (unit.AggroSourceId == 0 || unit.AggroSourceId == unit.Id ||
                unit.AggroUntilTick - Tick is <= 0 or > AggroTicks)
                throw new InvalidDataException("Invalid retaliation state.");
        }
        else unit.AggroSourceId = unit.AggroUntilTick = 0;
        unit.RegenAtTick = (flags & ZombieRegenFlag) != 0 ? ReadRegenAtTick(reader, unit) : 0;
        if (unit.Definition.Type != UnitType.Vaulter) return;
        var direction = new Vector2I(reader.ReadSByte(), reader.ReadSByte());
        if (direction.LengthSquared() > 1) throw new InvalidDataException("Invalid vault direction.");
        unit.VaultDirection = direction;
        unit.VaultEndTick = 0;
        unit.VaultLanding = Vector2I.Zero;
        if (unit.State == ZombieState.Vaulting)
        {
            unit.VaultEndTick = ReadNumber(reader);
            if (unit.VaultEndTick - Tick is <= 0 or > VaultTicks || direction == Vector2I.Zero ||
                !_buildings.TryGetValue(unit.TargetId, out var wall) || !wall.Definition.IsWall ||
                wall.Origin != (Vector2I)unit.Position + direction)
                throw new InvalidDataException("Invalid vault state.");
        }
        else if (direction != Vector2I.Zero) unit.VaultLanding = ReadCell(reader);
    }

    private void ReadAcidShots(BinaryReader reader)
    {
        _acidShots.Clear();
        int count = ReadNumber(reader, MaxSnapshotUnits);
        if (count == 0) return;
        var weapon = Rules.For(UnitType.Spitter)?.Weapon ?? throw new InvalidDataException("Missing acid weapon.");
        float range = weapon.AttackRange;
        for (int i = 0; i < count; i++)
        {
            int source = ReadNumber(reader, _lastEntityId);
            var from = ReadPosition(reader);
            var to = ReadPosition(reader);
            int impact = ReadNumber(reader);
            // A dead source is legal. Equal deadlines follow the launchers' combat order.
            if (source == 0 || impact - Tick is <= 0 or > AcidFlightTicks ||
                from.DistanceSquaredTo(to) > range * range || _buildings.ContainsKey(source) ||
                (_units.TryGetValue(source, out var unit) && unit.Definition.Type != UnitType.Spitter) ||
                (i != 0 && (impact < _acidShots[^1].ImpactTick ||
                    (impact == _acidShots[^1].ImpactTick && source <= _acidShots[^1].SourceId))))
                throw new InvalidDataException("Invalid acid shot.");
            _acidShots.Add(new AcidShot(source, from, to, impact));
        }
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
        {
            var entry = new CombatEvent(ReadNumber(reader), ReadNumber(reader),
                (CombatEventKind)ReadByte(reader, (byte)CombatEventKind.Sweep),
                ReadNumber(reader), ReadNumber(reader), ReadPoint(reader), ReadPoint(reader), ReadNumber(reader));
            if (entry.Kind == CombatEventKind.Sweep &&
                entry.Amount is not ((int)UnitType.Behemoth or (int)UnitType.Giant))
                throw new InvalidDataException("Invalid sweep source type.");
            events.Add(entry);
        }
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

    private void WriteCell(BinaryWriter writer, Vector2I cell)
    {
        if (_map.RandomEconomy)
        {
            writer.Write((ushort)cell.X);
            writer.Write((ushort)cell.Y);
        }
        else
        {
            writer.Write((byte)cell.X);
            writer.Write((byte)cell.Y);
        }
    }

    private Vector2I ReadCell(BinaryReader reader)
    {
        var cell = _map.RandomEconomy ? new Vector2I(reader.ReadUInt16(), reader.ReadUInt16()) :
            new Vector2I(reader.ReadByte(), reader.ReadByte());
        if (!_map.InBounds(cell)) throw new InvalidDataException("Snapshot cell outside the map.");
        return cell;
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

    private Vector2 ReadPosition(BinaryReader reader)
    {
        var position = ReadPoint(reader);
        if (!InBounds(position, _map.Extent)) throw new InvalidDataException("Snapshot position outside the map.");
        return position;
    }
}
