using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;

public enum ZombieState { Idle, Wander, Investigate, Chase, Attack, Assault }
public enum CombatEventKind { Shot, Noise, Damage, Death }

public readonly record struct CombatEvent(int Tick, int Sequence, CombatEventKind Kind,
    int SourceId, int TargetId, Vector2 From, Vector2 To, int Amount);

// Eligibility (range and physical access) is separate from the replaceable ranking rule.
public readonly record struct ZombieTarget(int Id, Vector2 Point, float DistanceSquared, int Attraction)
{
    public static bool PreferNearest(ZombieTarget candidate, ZombieTarget current)
    {
        if (candidate.DistanceSquared != current.DistanceSquared)
            return candidate.DistanceSquared < current.DistanceSquared;
        if (candidate.Attraction != current.Attraction) return candidate.Attraction > current.Attraction;
        return candidate.Id < current.Id;
    }
}

public sealed partial class UnitWorld
{
    private readonly Func<ZombieTarget, ZombieTarget, bool> _preferTarget;
    private readonly List<CombatEvent> _combatEvents = new();
    private List<CombatEvent> _pendingNoise = new();
    private List<CombatEvent> _audibleNoise = new();
    private readonly Dictionary<int, (Vector2 Point, float Score)> _heard = new();
    private readonly List<Unit> _combatNearby = new();
    private readonly List<Unit> _combatUnits = new();

    // Only map zombies investigating an obstructed sound need a local field.
    private readonly Dictionary<(int Region, Vector2I Goal), (Vector2 Stop, FlowField Field)> _localPaths = new();
    private int _localPathVersion = -1;
    private int _localBuilds;

    public int ZombieCount { get; private set; }
    public int AssaultCount { get; private set; }
    public IReadOnlyList<CombatEvent> Events => _combatEvents;
    internal double NoiseMs { get; private set; }
    internal double CombatMs { get; private set; }
    internal long CombatCandidates { get; private set; }

    private void BeginCombatStep()
    {
        _combatEvents.Clear();
        (_pendingNoise, _audibleNoise) = (_audibleNoise, _pendingNoise);
        _pendingNoise.Clear();
        _heard.Clear();
        _localBuilds = 0;
    }

    private CombatEvent EmitCombat(CombatEventKind kind, int source, int target,
        Vector2 from, Vector2 to, int amount)
    {
        var entry = new CombatEvent(Tick, _combatEvents.Count + 1, kind, source, target, from, to, amount);
        _combatEvents.Add(entry);
        return entry;
    }

    internal void EmitNoise(int source, Vector2 point, int radius) =>
        _pendingNoise.Add(EmitCombat(CombatEventKind.Noise, source, 0, point, point, radius));

    private void ResolveCombat()
    {
        if (ZombieCount == 0)
        {
            foreach (var unit in _units.Values) unit.TargetId = 0;
            return;
        }

        long start = Stopwatch.GetTimestamp();
        long candidates = Candidates;
        // Sounds are immutable observations of their original positions, consumed exactly
        // one tick after emission. Prefer a stronger/closer stimulus if several overlap.
        foreach (var noise in _audibleNoise)
        {
            if (AssaultCount == ZombieCount) break;
            _index.Query(noise.From, noise.Amount, _combatNearby);
            foreach (var unit in _combatNearby)
            {
                if (!unit.IsZombie || unit.Assailant) continue;
                float score = unit.Position.DistanceSquaredTo(noise.From) / (noise.Amount * noise.Amount);
                if (!_heard.TryGetValue(unit.Id, out var old) || score < old.Score)
                    _heard[unit.Id] = (noise.From, score);
            }
        }

        NoiseMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        start = Stopwatch.GetTimestamp();
        // Snapshot references before any deaths. Resolve in ID order, checking each
        // actor and target's health before applying damage. Dead actors cannot fire.
        _combatUnits.Clear();
        _combatUnits.AddRange(_units.Values);
        _combatUnits.Sort((a, b) => a.Id.CompareTo(b.Id));
        foreach (var unit in _combatUnits)
        {
            if (unit.HealthHundredths == 0) continue;
            if (unit.IsZombie) ResolveZombie(unit);
            else ResolveDefender(unit);
        }
        foreach (var building in _buildings.Values)
        {
            if (!building.Complete || building.Definition.Weapon is not WeaponDefinition weapon ||
                Tick < building.NextAttackTick) continue;
            var target = FindVisibleZombie(building.Center, building.Id, weapon.AttackRange);
            if (target == null) continue;
            building.NextAttackTick = Tick + weapon.AttackTicks;
            Shoot(building.Id, building.Center, target, weapon);
        }

        foreach (var unit in _units.Values)
        {
            if (unit.TargetId == 0 || _units.ContainsKey(unit.TargetId) || _buildings.ContainsKey(unit.TargetId)) continue;
            unit.TargetId = 0;
            if (!unit.IsZombie) continue;
            unit.State = unit.Assailant ? ZombieState.Assault : ZombieState.Wander;
            unit.NextWanderTick = 0;
        }
        _combatUnits.Clear();
        _combatNearby.Clear();
        CombatMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        CombatCandidates += Candidates - candidates;
    }

    private bool AttackMovePaused(Unit unit) =>
        unit.CurrentOrder == UnitOrderKind.AttackMove &&
        _units.TryGetValue(unit.TargetId, out var target) && CanShoot(unit, target);

    private bool CanShoot(Unit defender, Unit target)
    {
        float range = defender.Definition.Weapon.AttackRange;
        return target.IsZombie && target.Position.DistanceSquaredTo(defender.Position) <= range * range &&
            CanFireThrough(defender.Position, target.Position, 0);
    }

    private void ResolveDefender(Unit unit)
    {
        if (unit.CurrentOrder is UnitOrderKind.Move or UnitOrderKind.ForceMove)
        {
            unit.TargetId = 0;
            return;
        }
        // Attack-move interrupts its existing route without mutating the command queue.
        // Idle units and hold orders fire from their current position.
        bool marching = unit.CurrentOrder == UnitOrderKind.AttackMove;
        var weapon = unit.Definition.Weapon;
        Unit target = _units.GetValueOrDefault(unit.TargetId);
        if (target != null && !CanShoot(unit, target)) target = null;
        if (target == null && (marching || Tick >= unit.NextAttackTick))
            target = FindVisibleZombie(unit.Position, 0, weapon.AttackRange);
        unit.TargetId = target?.Id ?? 0;
        if (target == null || Tick < unit.NextAttackTick) return;
        unit.NextAttackTick = Tick + weapon.AttackTicks;
        Shoot(unit.Id, unit.Position, target, weapon);
    }

    private Unit FindVisibleZombie(Vector2 from, int sourceId, float range)
    {
        _index.Query(from, range, _combatNearby);
        Unit best = null;
        float bestDistance = range * range;
        foreach (var unit in _combatNearby)
        {
            if (!unit.IsZombie) continue;
            float distance = unit.Position.DistanceSquaredTo(from);
            if ((distance < bestDistance || (distance == bestDistance && (best == null || unit.Id < best.Id))) &&
                CanFireThrough(from, unit.Position, sourceId))
            {
                best = unit;
                bestDistance = distance;
            }
        }
        return best;
    }

    private void Shoot(int sourceId, Vector2 from, Unit target, WeaponDefinition weapon)
    {
        EmitCombat(CombatEventKind.Shot, sourceId, target.Id, from, target.Position, weapon.Damage);
        if (weapon.NoiseRadius > 0) EmitNoise(sourceId, from, weapon.NoiseRadius);
        DamageUnit(sourceId, from, target, weapon);
    }

    private void DamageUnit(int source, Vector2 from, Unit target, WeaponDefinition weapon)
    {
        int damage = Math.Min(target.HealthHundredths,
            target.Definition.Defense.DamageHundredths(weapon.Damage, weapon.DamageType));
        if (damage <= 0) return;
        int previousHealth = target.Health;
        target.HealthHundredths -= damage;
        // Preserve the integer presentation event. Fractional health stays in the simulation.
        EmitCombat(CombatEventKind.Damage, source, target.Id, from, target.Position, previousHealth - target.Health);
        if (target.HealthHundredths != 0) return;
        EmitCombat(CombatEventKind.Death, source, target.Id, target.Position, target.Position, 0);
        Destroy(target.Id);
    }

    private void DamageBuilding(Unit attacker, Building target, int amount)
    {
        int damage = Math.Min(target.Health, amount);
        if (damage <= 0) return;
        target.Health -= damage;
        EmitCombat(CombatEventKind.Damage, attacker.Id, target.Id, attacker.Position, target.Center, damage);
        if (target.Health != 0) return;
        EmitCombat(CombatEventKind.Death, attacker.Id, target.Id, target.Center, target.Center, 0);
        RemoveBuilding(target);
    }

    private void ResolveZombie(Unit unit)
    {
        // Re-rank even during cooldown. Changing targets never resets the attack timer.
        var target = FindLocalTarget(unit);
        unit.TargetId = target.Id;
        if (target.Id != 0)
        {
            unit.Investigation = null;
            unit.NextWanderTick = 0;
            unit.Approach = target.Point.MoveToward(unit.Position, 0.01f);
            var weapon = unit.Definition.Weapon;
            float reach = weapon.AttackRange;
            if (target.DistanceSquared > reach * reach)
            {
                unit.State = ZombieState.Chase;
                return;
            }
            unit.State = ZombieState.Attack;
            if (Tick < unit.NextAttackTick) return;
            unit.NextAttackTick = Tick + weapon.AttackTicks;
            if (_units.TryGetValue(target.Id, out var soldier))
                DamageUnit(unit.Id, unit.Position, soldier, weapon);
            else
                DamageBuilding(unit, _buildings[target.Id], weapon.Damage);
            return;
        }

        if (unit.Assailant)
        {
            unit.State = ZombieState.Assault;
            return;
        }

        if (unit.InvestigationEnded && unit.Investigation is Vector2 point)
        {
            unit.InvestigatedPoint = point;
            unit.InvestigationStop = unit.Position;
            unit.InvestigationVersion = _map.Version;
            unit.Investigation = null;
        }
        // Finish one investigation before considering other noises. Direct contact always wins.
        if (!unit.Investigation.HasValue && _heard.TryGetValue(unit.Id, out var sound) &&
            unit.Position.DistanceSquaredTo(sound.Point) > 0.36f &&
            (unit.InvestigatedPoint != sound.Point || unit.InvestigationVersion != _map.Version ||
                unit.Position.DistanceSquaredTo(unit.InvestigationStop) > 1))
        {
            unit.Investigation = sound.Point;
            unit.NextWanderTick = 0;
        }
        unit.State = unit.Investigation.HasValue ? ZombieState.Investigate : ZombieState.Wander;
    }

    private ZombieTarget FindLocalTarget(Unit zombie)
    {
        var from = zombie.Position;
        float radius = zombie.Definition.SightRange;
        ZombieTarget best = default;
        void Consider(int id, Vector2 point, int attraction)
        {
            float distance = from.DistanceSquaredTo(point);
            if (distance > radius * radius) return;
            var candidate = new ZombieTarget(id, point, distance, attraction);
            if (best.Id != 0 && !_preferTarget(candidate, best)) return;
            // Stop just outside a footprint. A wall on this segment is itself a candidate,
            // so a tower behind it cannot be selected through the wall.
            if (_planner.Grid.Clear(from, point.MoveToward(from, 0.01f))) best = candidate;
        }

        if (_units.Count > ZombieCount)
        {
            _index.Query(from, radius, _combatNearby, soldiersOnly: true);
            foreach (var other in _combatNearby)
                Consider(other.Id, other.Position, other.Definition.Attraction);
        }
        if (_buildings.Count == 0) return best;
        foreach (var building in NearbyBuildings((Vector2I)from))
        {
            Vector2 origin = building.Origin;
            var edge = from.Clamp(origin, origin + Vector2.One * building.Definition.Size);
            Consider(building.Id, edge, building.Definition.Attraction);
        }
        return best;
    }

    // A bucket contains every footprint intersecting its expanded sight rectangle, in
    // the same order as _buildings. The exact distance and line tests still run per zombie.
    private const int Block = 8;
    private readonly List<Building>[,] _sight = new List<Building>[TestMap.Size / Block, TestMap.Size / Block];
    private int _sightVersion = -1;

    private List<Building> NearbyBuildings(Vector2I cell)
    {
        if (_sightVersion != _map.Version)
        {
            foreach (var list in _sight) list?.Clear();
            int range = Mathf.CeilToInt(UnitDefinition.MaxZombieSightRange);
            foreach (var building in _buildings.Values)
            {
                var min = (building.Origin - Vector2I.One * range).Max(Vector2I.Zero) / Block;
                var max = (building.Origin + Vector2I.One * (building.Definition.Size + range))
                    .Min(Vector2I.One * (TestMap.Size - 1)) / Block;
                for (int y = min.Y; y <= max.Y; y++)
                for (int x = min.X; x <= max.X; x++)
                    (_sight[x, y] ??= new()).Add(building);
            }
            _sightVersion = _map.Version;
        }
        return _sight[cell.X / Block, cell.Y / Block] ??= new();
    }

    private bool CanFireThrough(Vector2 from, Vector2 to, int sourceId)
    {
        // Combat sight differs from walkability: water passes sight, and defenders can
        // shoot over low walls. Sample the short combat ray, including its endpoints.
        int steps = Math.Max(1, Mathf.CeilToInt(from.DistanceTo(to) * 4));
        for (int i = 0; i <= steps; i++)
        {
            var cell = (Vector2I)from.Lerp(to, (float)i / steps);
            if (_map[cell] == Terrain.Rock) return false;
            int id = _map.BuildingAt(cell);
            if (id == 0 || id == sourceId) continue;
            if (_buildings.TryGetValue(id, out var wall) && wall.Definition.Kind == BuildingKind.Wall)
                continue;
            return false;
        }
        return true;
    }

    private Vector2 MoveZombie(Unit unit)
    {
        unit.InvestigationEnded = false;
        switch (unit.State)
        {
            case ZombieState.Chase:
                if (!_units.ContainsKey(unit.TargetId) && !_buildings.ContainsKey(unit.TargetId))
                    return unit.Position;
                return StepZombieToward(unit, unit.Approach);
            case ZombieState.Assault:
                return StepZombieToward(unit, AssaultStep(unit));
            case ZombieState.Investigate:
                return MoveToNoise(unit, unit.Investigation.Value);
            case ZombieState.Wander:
                if (Tick >= unit.NextWanderTick || !_planner.Grid.Clear(unit.Position, unit.Approach))
                {
                    // A short, deterministic walk with pauses. Never pathfind across the map to roam.
                    unit.NextWanderTick = Tick + 60 + unit.Id % 37;
                    float angle = (unit.Id * 137 + Tick * 17) % 360 * Mathf.Pi / 180;
                    unit.Approach = unit.Position;
                    for (int i = 0; i < 8; i++)
                    {
                        var point = unit.Position + Vector2.FromAngle(angle + i * Mathf.Pi / 4) * 2;
                        if (!_planner.Grid.Clear(unit.Position, point)) continue;
                        unit.Approach = point;
                        break;
                    }
                }
                return unit.Position.MoveToward(unit.Approach, unit.Definition.MoveSpeed / (3 * TicksPerSecond));
            default:
                return unit.Position;
        }
    }

    private Vector2 MoveToNoise(Unit unit, Vector2 goal)
    {
        var grid = _planner.Grid;
        if (unit.Position.DistanceSquaredTo(goal) < 0.15f * 0.15f)
        {
            unit.InvestigationEnded = true;
            return unit.Position;
        }
        if (grid.Clear(unit.Position, goal))
            return StepZombieToward(unit, goal);

        int region = grid.Region((Vector2I)unit.Position);
        if (_localPathVersion != _map.Version)
        {
            _localPaths.Clear();
            _localPathVersion = _map.Version;
        }
        var key = (region, (Vector2I)goal);
        if (!_localPaths.TryGetValue(key, out var path))
        {
            // Bound both retained storage and expensive new field computations per
            // tick. Actors without a field can safely wait for the next update.
            if (_localBuilds >= 2) return unit.Position;
            if (_localPaths.Count >= 32)
            {
                using var entries = _localPaths.Keys.GetEnumerator();
                entries.MoveNext();
                _localPaths.Remove(entries.Current);
            }
            _localBuilds++;
            var stop = grid.ClosestReachable(unit.Position, goal);
            path = (stop, _planner.Field((Vector2I)stop));
            _localPaths.Add(key, path);
        }
        var cell = (Vector2I)unit.Position;
        if (cell == (Vector2I)path.Stop)
        {
            if (unit.Position.DistanceSquaredTo(path.Stop) < 0.15f * 0.15f)
            {
                unit.InvestigationEnded = true;
                return unit.Position;
            }
            return StepZombieToward(unit, path.Stop);
        }
        if (path.Field.Next(cell) is not Vector2I next) return unit.Position;
        return StepZombieToward(unit, (Vector2)next + Vector2.One * 0.5f);
    }

    private Vector2 StepZombieToward(Unit unit, Vector2 goal)
    {
        if (!_planner.Grid.Clear(unit.Position, goal))
            goal = (Vector2)(Vector2I)unit.Position + Vector2.One * 0.5f;
        return Steer(unit, goal);
    }
}
