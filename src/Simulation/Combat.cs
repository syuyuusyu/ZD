using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;

public enum ZombieState { Idle, Wander, Investigate, Chase, Attack, Assault, Windup }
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
    private const int BurnInterval = 5;
    private const int BurnDuration = BurnInterval * 4;
    private const int RegenDelay = TicksPerSecond * 5;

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
            foreach (var unit in _units.Values)
            {
                unit.TargetId = 0;
                unit.MeleeMode = false;
                if (unit.BurnUntilTick != 0 || unit.RegenAtTick != 0) _combatUnits.Add(unit);
            }
            _combatUnits.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var unit in _combatUnits) AdvanceCombatStatus(unit);
            _combatUnits.Clear();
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
            if (unit.BurnUntilTick != 0 || unit.RegenAtTick != 0)
            {
                AdvanceCombatStatus(unit);
                if (unit.HealthHundredths == 0) continue;
            }
            if (unit.IsZombie) ResolveZombie(unit);
            else ResolveDefender(unit);
        }
        foreach (var building in _buildings.Values)
        {
            if (!building.Complete || building.Definition.Weapon is not WeaponDefinition weapon ||
                Tick < building.NextAttackTick) continue;
            var target = FindVisibleZombie(building.Center, building.Id, weapon);
            if (target == null) continue;
            building.NextAttackTick = Tick + weapon.AttackTicks;
            Shoot(building.Id, building.Center, target, weapon);
        }

        foreach (var unit in _units.Values)
        {
            if (unit.TargetId == 0 || _units.ContainsKey(unit.TargetId) || _buildings.ContainsKey(unit.TargetId)) continue;
            unit.TargetId = 0;
            if (!unit.IsZombie || unit.State == ZombieState.Windup) continue;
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
        _units.TryGetValue(unit.TargetId, out var target) && CanShoot(unit.Position, target, unit.Weapon);

    private bool CanShoot(Vector2 from, Unit target, WeaponDefinition weapon)
    {
        if (!target.IsZombie) return false;
        float distance = target.Position.DistanceSquaredTo(from);
        return distance >= weapon.MinRange * weapon.MinRange && distance <= weapon.AttackRange * weapon.AttackRange &&
            CanFireThrough(from, target.Position, 0, weapon.BlocksOnWalls);
    }

    private void ResolveDefender(Unit unit)
    {
        if (unit.CurrentOrder is UnitOrderKind.Move or UnitOrderKind.ForceMove)
        {
            unit.TargetId = 0;
            unit.MeleeMode = false;
            return;
        }
        // Attack-move interrupts its existing route without mutating the command queue.
        // Idle units and hold orders fire from their current position.
        bool marching = unit.CurrentOrder == UnitOrderKind.AttackMove;
        bool ready = Tick >= unit.NextAttackTick;
        Unit target = null;
        if (unit.Definition.SecondaryWeapon is { } melee)
        {
            target = FindVisibleZombie(unit.Position, 0, melee);
            unit.MeleeMode = target != null;
        }
        var weapon = unit.Weapon;
        if (target == null)
        {
            bool preferThreat = ready && unit.Definition.Type == UnitType.Sniper;
            if (!preferThreat)
            {
                target = _units.GetValueOrDefault(unit.TargetId);
                if (target != null && !CanShoot(unit.Position, target, weapon)) target = null;
            }
            if (target == null && (marching || ready))
                target = FindVisibleZombie(unit.Position, 0, weapon, preferThreat);
        }
        unit.TargetId = target?.Id ?? 0;
        if (target == null || !ready) return;
        unit.NextAttackTick = Tick + weapon.AttackTicks;
        MarkCombat(unit);
        Shoot(unit.Id, unit.Position, target, weapon);
    }

    private Unit FindVisibleZombie(Vector2 from, int sourceId, WeaponDefinition weapon, bool preferThreat = false)
    {
        _index.Query(from, weapon.AttackRange, _combatNearby);
        Unit best = null;
        float minDistance = weapon.MinRange * weapon.MinRange;
        float bestDistance = weapon.AttackRange * weapon.AttackRange;
        int bestThreat = int.MinValue;
        foreach (var unit in _combatNearby)
        {
            if (!unit.IsZombie) continue;
            float distance = unit.Position.DistanceSquaredTo(from);
            int threat = preferThreat ? unit.Definition.Threat : 0;
            if (distance < minDistance || threat < bestThreat) continue;
            if (best != null && threat == bestThreat && (distance > bestDistance ||
                (distance == bestDistance && unit.Id >= best.Id))) continue;
            if (!CanFireThrough(from, unit.Position, sourceId, weapon.BlocksOnWalls)) continue;
            best = unit;
            bestDistance = distance;
            bestThreat = threat;
        }
        return best;
    }

    private void Shoot(int sourceId, Vector2 from, Unit target, WeaponDefinition weapon)
    {
        int directDamage = weapon.DirectDamage > 0 ? weapon.DirectDamage : weapon.Damage;
        EmitCombat(CombatEventKind.Shot, sourceId, target.Id, from, target.Position, directDamage);
        if (weapon.NoiseRadius > 0) EmitNoise(sourceId, from, weapon.NoiseRadius);
        if (weapon.Shape == AttackShape.Single)
        {
            DamageUnit(sourceId, from, target, directDamage, weapon.DamageType, weapon.Ignites);
            return;
        }

        bool cone = weapon.Shape == AttackShape.Cone;
        var center = cone ? from : target.Position;
        var aim = target.Position - from;
        var direction = cone ? (aim == Vector2.Zero ? Vector2.Right : aim.Normalized()) : Vector2.Zero;
        float arcCosine = cone ? Mathf.Cos(Mathf.DegToRad(weapon.ArcDegrees * 0.5f)) : 0;
        _index.Query(center, weapon.Radius, _combatNearby);
        // A melee weapon can reach its main target farther than its area of effect.
        if (center.DistanceSquaredTo(target.Position) > weapon.Radius * weapon.Radius)
            _combatNearby.Add(target);
        _combatNearby.Sort((a, b) => a.Id.CompareTo(b.Id));
        foreach (var victim in _combatNearby)
        {
            if (victim != target)
            {
                if (victim.Id == sourceId || (!victim.IsZombie && !weapon.FriendlyFire)) continue;
                var offset = victim.Position - center;
                if (cone && offset.Dot(direction) < arcCosine * offset.Length()) continue;
                if (!CanFireThrough(center, victim.Position, sourceId, weapon.BlocksOnWalls)) continue;
            }
            int damage = victim == target ? directDamage : weapon.Damage;
            DamageUnit(sourceId, from, victim, damage, weapon.DamageType, weapon.Ignites);
        }
    }

    private void DamageUnit(int source, Vector2 from, Unit target, int amount, DamageType type, bool ignites = false)
    {
        int damage = Math.Min(target.HealthHundredths,
            target.Definition.Defense.DamageHundredths(amount, type));
        if (damage <= 0) return;
        MarkCombat(target);
        int previousHealth = target.Health;
        target.HealthHundredths -= damage;
        // Preserve the integer presentation event. Fractional health stays in the simulation.
        EmitCombat(CombatEventKind.Damage, source, target.Id, from, target.Position, previousHealth - target.Health);
        if (target.HealthHundredths != 0)
        {
            if (ignites && target.Definition.Defense.Fire < 100)
            {
                if (target.NextBurnTick == 0) target.NextBurnTick = Tick + BurnInterval;
                target.BurnUntilTick = Tick + BurnDuration;
                target.BurnSourceId = source;
            }
            return;
        }
        int experience = target.Definition.ExperienceReward;
        if (experience > 0 && _units.TryGetValue(source, out var attacker) && attacker.IsZombie != target.IsZombie)
            attacker.Experience = Math.Min(attacker.Definition.VeteranThreshold, attacker.Experience + experience);
        EmitCombat(CombatEventKind.Death, source, target.Id, target.Position, target.Position, 0);
        Destroy(target.Id);
    }

    private void MarkCombat(Unit unit)
    {
        if (!unit.IsZombie && unit.Definition.RegenPerSecond > 0) unit.RegenAtTick = Tick + RegenDelay;
    }

    private void AdvanceCombatStatus(Unit unit)
    {
        if (unit.BurnUntilTick != 0)
        {
            if (Tick >= unit.NextBurnTick)
            {
                DamageUnit(unit.BurnSourceId, unit.Position, unit, 1, DamageType.Fire);
                unit.NextBurnTick += BurnInterval;
            }
            if (unit.NextBurnTick > unit.BurnUntilTick || unit.HealthHundredths == 0)
                unit.BurnUntilTick = unit.NextBurnTick = unit.BurnSourceId = 0;
        }
        if (unit.HealthHundredths == 0 || unit.RegenAtTick == 0 || Tick < unit.RegenAtTick) return;
        int maximum = unit.Definition.MaxHealth * 100;
        int healing = unit.Definition.RegenPerSecond * (100 / TicksPerSecond);
        unit.HealthHundredths = Math.Min(maximum, unit.HealthHundredths + healing);
        if (unit.HealthHundredths == maximum) unit.RegenAtTick = 0;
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
        var weapon = unit.Definition.Weapon;
        if (unit.State == ZombieState.Windup)
        {
            // The cooldown starts with the swing. Its deadline also identifies the
            // impact tick, so the existing snapshot fields suffice during windup.
            int start = unit.NextAttackTick - weapon.AttackTicks;
            if (Tick < start + weapon.WindupTicks) return;
            Strike(unit, weapon);
        }

        // Re-rank even during cooldown. Changing targets never resets the attack timer.
        var target = FindLocalTarget(unit);
        unit.TargetId = target.Id;
        if (target.Id != 0)
        {
            unit.Investigation = null;
            unit.NextWanderTick = 0;
            unit.Approach = target.Point.MoveToward(unit.Position, 0.01f);
            float reach = weapon.AttackRange;
            if (target.DistanceSquared > reach * reach)
            {
                unit.State = ZombieState.Chase;
                return;
            }
            unit.State = ZombieState.Attack;
            if (Tick < unit.NextAttackTick) return;
            unit.NextAttackTick = Tick + weapon.AttackTicks;
            if (weapon.WindupTicks > 0) unit.State = ZombieState.Windup;
            else Strike(unit, weapon);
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

    private void Strike(Unit attacker, WeaponDefinition weapon)
    {
        var from = attacker.Position;
        bool InReach(Vector2 point) => from.DistanceSquaredTo(point) <= weapon.AttackRange * weapon.AttackRange &&
            _planner.Grid.Clear(from, point.MoveToward(from, 0.01f));

        if (_units.TryGetValue(attacker.TargetId, out var defender))
        {
            if (InReach(defender.Position)) DamageUnit(attacker.Id, from, defender, weapon.Damage, weapon.DamageType);
        }
        else if (_buildings.TryGetValue(attacker.TargetId, out var building))
        {
            Vector2 origin = building.Origin;
            if (InReach(from.Clamp(origin, origin + Vector2.One * building.Definition.Size)))
                DamageBuilding(attacker, building, weapon.Damage);
        }
    }

    private const float DefenderAttractionRange = 3f;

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
            _index.Query(from, Math.Min(radius, DefenderAttractionRange), _combatNearby, soldiersOnly: true);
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

    private bool CanFireThrough(Vector2 from, Vector2 to, int sourceId, bool blocksOnWalls)
    {
        // Water passes sight. Most guns can shoot over low walls. Sample the short
        // combat ray, including its endpoints.
        int steps = Math.Max(1, Mathf.CeilToInt(from.DistanceTo(to) * 4));
        for (int i = 0; i <= steps; i++)
        {
            var cell = (Vector2I)from.Lerp(to, (float)i / steps);
            if (_map[cell] == Terrain.Rock) return false;
            int id = _map.BuildingAt(cell);
            if (id == 0 || id == sourceId) continue;
            if (!blocksOnWalls && _buildings.TryGetValue(id, out var wall) && wall.Definition.Kind == BuildingKind.Wall)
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
