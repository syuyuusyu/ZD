using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

public sealed partial class UnitWorld
{
    private readonly Dictionary<UnitOrder, ulong> _lanOrderStamps = new();

    // A simulation consistency check, independent of snapshot encoding and wall-clock metrics.
    internal ulong LanStateStamp()
    {
        var stamp = new StateStamp(StateStamp.Offset);
        stamp.Add(Tick, _lastEntityId);
        stamp.Add(_map.Version, _map.TerrainVersion);
        stamp.Add(_map.Extent, _map.BattleLayout?.Seed ?? 0);
        stamp.Add((int)Phase, (int)Difficulty);
        stamp.Add(EconomyEnabled);
        stamp.Add(BaseId, SecondBaseId);
        stamp.Add(Wave, _waveTick);
        stamp.Add(ReadyMask, MobilizedCount);
        stamp.Add(PendingSpawns, TotalSpawned);
        stamp.Add(ZombieCount, AssaultCount);
        stamp.Add(DoomAssaultSpawned);
        stamp.Add(_startRequested);
        stamp.Add(AssaultBlocked);
        foreach (int pending in _pendingFronts) stamp.Add(pending);

        for (int player = 1; player <= 2; player++)
        {
            stamp.Add(_points.GetValueOrDefault(player), _lastSequence.GetValueOrDefault(player));
            if (!EconomyEnabled) continue;
            var stock = _stock[player];
            stamp.Add(stock.Gold, stock.Wood);
            stamp.Add(stock.Stone, stock.Iron);
            stamp.Add(stock.Oil, _tech[player]);
            stamp.Add(_saleRemainder[player]);
            foreach (var product in TrainedUnits) stamp.Add(_economyUnits[player, (int)product]);
        }

        // Movement iterates the live dictionaries. Preserve that order without an ID sort.
        stamp.Add(_buildings.Count);
        foreach (var building in _buildings.Values) StampBuilding(ref stamp, building);
        StampDoomSites(ref stamp, _doomBuildings);
        StampDoomSites(ref stamp, _collapsedDoomBuildings);

        _lanOrderStamps.Clear();
        stamp.Add(_units.Count);
        foreach (var unit in _units.Values) StampUnit(ref stamp, unit);
        _lanOrderStamps.Clear();

        // Construction exits are looked up by unit. Their dictionary order is not significant.
        ulong exits = 0;
        foreach (var (id, exit) in _exits)
        {
            var entry = new StateStamp(StateStamp.Offset);
            entry.Add(id, exit.Site.Id);
            entry.Add(exit.Inside);
            entry.Add(exit.Destination);
            exits = unchecked(exits + entry.Value);
        }
        stamp.Add(_exits.Count);
        stamp.Add(exits);

        // These cached goals affect which investigations can use the limited field budget.
        int localPaths = _localPathVersion == _map.Version ? _localPaths.Count : 0;
        stamp.Add(localPaths);
        if (localPaths > 0)
            foreach (var (key, path) in _localPaths)
            {
                stamp.Add(key.Region);
                stamp.Add(key.Goal);
                stamp.Add(path.Stop);
            }

        stamp.Add(_acidShots.Count);
        foreach (var shot in _acidShots)
        {
            stamp.Add(shot.SourceId, shot.ImpactTick);
            stamp.Add(shot.From);
            stamp.Add(shot.To);
        }
        StampEvents(ref stamp, _pendingNoise);
        StampEvents(ref stamp, _audibleNoise);
        StampEvents(ref stamp, _combatEvents);

        // Pixel content survives corrections even if the presentation version counter changes.
        stamp.Add(Fog != null);
        if (Fog != null) stamp.Add(Fog.Pixels.AsSpan());
        return stamp.Value;
    }

    private static void StampBuilding(ref StateStamp stamp, Building building)
    {
        stamp.Add(building.Id, building.OwnerId);
        stamp.Add((int)building.Definition.Kind, (int)building.Definition.Direction);
        stamp.Add(building.Origin);
        stamp.Add(building.Health, building.ProgressTicks);
        stamp.Add(building.NextAttackTick, building.RepairAllowedTick);
        int flags = (building.Clearing ? 1 : 0) | (building.Paused ? 2 : 0) |
            (building.NoiseOnResume ? 4 : 0) | (building.Infected ? 8 : 0) |
            (building.Powered ? 16 : 0) | (building.HasObserver ? 32 : 0);
        stamp.Add(flags, building.UpgradeTicks);
        stamp.Add(building.HarvestTicks, building.WorkTicks);
        var harvest = building.Harvest;
        stamp.Add(harvest.Wood, harvest.Stone);
        stamp.Add(harvest.Iron, harvest.Food);
        stamp.Add(harvest.Gold, harvest.Oil);
        stamp.Add(building.RallyPoint);
        stamp.Add(building.Jobs.Count);
        foreach (var job in building.Jobs) stamp.Add((int)job);
    }

    private static void StampDoomSites(ref StateStamp stamp, List<DoomBuilding> sites)
    {
        stamp.Add(sites.Count);
        foreach (var site in sites)
        {
            stamp.Add(site.Id, (int)site.Kind);
            stamp.Add(site.Origin);
            stamp.Add(site.Health, site.Remaining);
            stamp.Add(site.Discarded, site.Pending);
            stamp.Add(site.NextRelease);
            stamp.Add(site.Stimulus);
        }
    }

    private void StampUnit(ref StateStamp stamp, Unit unit)
    {
        stamp.Add(unit.Id, unit.OwnerId);
        int flags = (int)unit.Definition.Type | ((int)unit.State << 8) |
            (unit.Holding ? 1 << 12 : 0) | (unit.Assailant ? 1 << 13 : 0) |
            (unit.MeleeMode ? 1 << 14 : 0) | (unit.Burning ? 1 << 15 : 0) |
            (unit.Garrisoned ? 1 << 16 : 0) | (unit.InvestigationEnded ? 1 << 17 : 0) |
            (unit.Investigation.HasValue ? 1 << 18 : 0) | (unit.InvestigatedPoint.HasValue ? 1 << 19 : 0);
        stamp.Add(flags, unit.HealthHundredths);
        stamp.Add(unit.Position);
        stamp.Add(unit.PreviousPosition);
        stamp.Add(unit.TargetId, unit.NextAttackTick);
        if (unit.Burning)
        {
            stamp.Add(unit.BurnSourceId, unit.NextBurnTick);
            stamp.Add(unit.BurnUntilTick);
        }

        if (unit.IsZombie)
        {
            stamp.Add(unit.AssaultBaseId, unit.NextWanderTick);
            stamp.Add(unit.AggroSourceId, unit.RegenAtTick);
            stamp.Add(unit.Approach == Vector2.Zero ? Vector2.Zero : unit.Approach);
            if (unit.AggroSourceId != 0) stamp.Add(unit.AggroUntilTick);
            if (unit.Investigation is Vector2 investigation) stamp.Add(investigation);
            if (unit.InvestigatedPoint is Vector2 remembered)
            {
                stamp.Add(remembered);
                stamp.Add(unit.InvestigationStop);
                stamp.Add(unit.InvestigationVersion);
            }
            if (unit.Definition.Type == UnitType.Vaulter)
            {
                stamp.Add(unit.VaultDirection);
                if (unit.State == ZombieState.Vaulting) stamp.Add(unit.VaultEndTick);
                else if (unit.VaultDirection != Vector2I.Zero) stamp.Add(unit.VaultLanding);
            }
            return;
        }

        stamp.Add(unit.Experience, unit.RegenAtTick);
        stamp.Add(unit.GarrisonId, unit.RouteVersion);
        stamp.Add(unit.Slot);
        stamp.Add(unit.FormationCenter);
        stamp.Add(unit.Route.Count, unit.Orders.Count);
        foreach (var point in unit.Route) stamp.Add(point);
        foreach (var order in unit.Orders) stamp.Add(GetLanOrderStamp(order));
    }

    private ulong GetLanOrderStamp(UnitOrder order)
    {
        if (_lanOrderStamps.TryGetValue(order, out ulong value)) return value;
        var stamp = new StateStamp(StateStamp.Offset);
        // Otherwise two identical orders would compare like one shared order.
        stamp.Add(_lanOrderStamps.Count);
        stamp.Add((int)order.Kind, order.Version);
        stamp.Add(order.Target);
        stamp.Add(order.TargetUnitId, order.Focus?.Id ?? 0);
        stamp.Add(order.PatrolOrigin);
        stamp.Add(order.Members.Length, order.Formation.Count);
        foreach (int id in order.Members)
        {
            stamp.Add(id);
            bool assigned = order.Formation.TryGetValue(id, out var assignment);
            stamp.Add(assigned);
            if (!assigned) continue;
            stamp.Add(assignment.Center);
            stamp.Add(assignment.Slot);
            stamp.Add(order.Version == _map.Version && assignment.Field != null);
        }
        _lanOrderStamps.Add(order, stamp.Value);
        return stamp.Value;
    }

    private static void StampEvents(ref StateStamp stamp, List<CombatEvent> events)
    {
        stamp.Add(events.Count);
        foreach (var entry in events)
        {
            stamp.Add(entry.Tick, entry.Sequence);
            stamp.Add((int)entry.Kind, entry.Amount);
            stamp.Add(entry.SourceId, entry.TargetId);
            stamp.Add(entry.From);
            stamp.Add(entry.To);
        }
    }

    private struct StateStamp(ulong value)
    {
        internal const ulong Offset = 14695981039346656037UL;
        internal ulong Value = value;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Add(ulong word) => Value = unchecked((Value ^ word) * 1099511628211UL);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Add(int number) => Add(unchecked((uint)number));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Add(int first, int second) => Add(unchecked(((ulong)(uint)first << 32) | (uint)second));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Add(Vector2 point) => Add(BitConverter.SingleToInt32Bits(point.X), BitConverter.SingleToInt32Bits(point.Y));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal void Add(Vector2I cell) => Add(cell.X, cell.Y);

        internal void Add(bool flag) => Add(flag ? 1UL : 0UL);

        internal void Add(Vector2? point)
        {
            Add(point.HasValue);
            if (point.HasValue) Add(point.Value);
        }

        internal void Add(ReadOnlySpan<byte> bytes)
        {
            Add(bytes.Length);
            while (bytes.Length >= sizeof(ulong))
            {
                Add(BinaryPrimitives.ReadUInt64LittleEndian(bytes));
                bytes = bytes[sizeof(ulong)..];
            }
            foreach (byte tail in bytes) Add((ulong)tail);
        }
    }
}
