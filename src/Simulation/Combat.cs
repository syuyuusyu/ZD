using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;

public enum ZombieState { Idle, Wander, Investigate, Chase, Attack, Assault, Windup, Vaulting = 7 }
public enum CombatEventKind { Shot, Noise, Damage, Death, AcidLaunch, AcidImpact, Sweep }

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
    public const int VaultTicks = 5;
    private const int BurnInterval = 5;
    private const int BurnDuration = BurnInterval * 4;
    private const int RegenDelay = TicksPerSecond * 2;

    private readonly Func<ZombieTarget, ZombieTarget, bool> _preferTarget;
    private readonly List<CombatEvent> _combatEvents = new();
    private List<CombatEvent> _pendingNoise = new();
    private List<CombatEvent> _audibleNoise = new();
    private readonly Dictionary<int, (Vector2 Point, float Score)> _heard = new();
    private readonly List<Unit> _combatNearby = new();
    private readonly List<Unit> _combatUnits = new();
    private readonly List<Building> _firingTowers = new();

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
        ResolveAcidShots();
        if (ZombieCount == 0 && _doomBuildings.Count == 0)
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
            if (noise.Amount <= 0) continue;
            _index.QueryHearing(noise.From, noise.Amount, _combatNearby);
            float radiusSquared = (float)noise.Amount * noise.Amount;
            foreach (var unit in _combatNearby)
            {
                float score = unit.Position.DistanceSquaredTo(noise.From) / radiusSquared;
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
        bool triggerTraps = _map.HasTraps && Tick % BuildingDefinition.TrapInterval == 0;
        foreach (var unit in _combatUnits)
        {
            if (unit.HealthHundredths == 0) continue;
            if (unit.BurnUntilTick != 0 || unit.RegenAtTick != 0)
            {
                AdvanceCombatStatus(unit);
                if (unit.HealthHundredths == 0) continue;
            }
            if (unit.IsZombie)
            {
                if (triggerTraps && ActiveTrapUnder(unit) is { } trap)
                {
                    DamageUnit(trap.Id, trap.Center, unit, trap.Definition.TrapDamage, DamageType.Physical);
                    DamageBuilding(trap.Id, trap.Center, trap, 1, allowInfection: false);
                    if (unit.HealthHundredths == 0) continue;
                }
                ResolveZombie(unit);
            }
            else ResolveDefender(unit);
        }
        foreach (var building in _buildings.Values)
        {
            if (!building.Complete || building.Infected || !building.Powered || building.Definition.Weapon == null ||
                Tick < building.NextAttackTick) continue;
            _firingTowers.Add(building);
        }
        if (EconomyEnabled && _firingTowers.Count > 1)
            _firingTowers.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        foreach (var building in _firingTowers)
        {
            var weapon = building.Definition.Weapon;
            var target = FindVisibleZombie(building.Center, building.Id, building.OwnerId, weapon);
            if (target == null && _doomBuildings.Count > 0 &&
                FindDoomTarget(building.Center, building.Id, building.OwnerId, weapon) is { } site)
            {
                building.NextAttackTick = Tick + weapon.AttackTicks;
                ShootDoomBuilding(building.Id, building.Center, site, weapon);
                continue;
            }
            if (target == null) continue;
            building.NextAttackTick = Tick + weapon.AttackTicks;
            Shoot(building.Id, building.OwnerId, building.Center, target, weapon);
        }
        _firingTowers.Clear();

        foreach (var unit in _units.Values)
        {
            if (unit.AggroSourceId != 0 && !TryGetAggroSource(unit, out _, out _))
                unit.AggroSourceId = unit.AggroUntilTick = 0;
            if (unit.TargetId == 0 || _units.ContainsKey(unit.TargetId) || _buildings.ContainsKey(unit.TargetId) ||
                (!unit.IsZombie && DoomById(unit.TargetId) != null)) continue;
            if (unit.State == ZombieState.Vaulting)
            {
                EndVault(unit);
                continue;
            }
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

    private bool AttackMovePaused(Unit unit)
    {
        if (unit.CurrentOrder is not (UnitOrderKind.AttackMove or UnitOrderKind.Patrol) || unit.TargetId == 0) return false;
        if (_units.TryGetValue(unit.TargetId, out var target)) return CanShoot(unit, target, unit.Weapon);
        return DoomById(unit.TargetId) is { } site && CanHitDoom(unit.Position, 0, unit.OwnerId, unit.Weapon, site);
    }

    private bool CanShoot(Unit unit, Unit target, WeaponDefinition weapon, int rangeBonus = 0)
    {
        if (!target.IsZombie || Fog != null && !Fog.IsVisible((Vector2I)target.Position)) return false;
        float range = weapon.AttackRange + rangeBonus;
        float distance = target.Position.DistanceSquaredTo(unit.Position);
        return distance >= weapon.MinRange * weapon.MinRange && distance <= range * range &&
            CanFireThrough(unit.Position, target.Position, 0, weapon.BlocksOnWalls, unit.OwnerId);
    }

    private void ResolveDefender(Unit unit)
    {
        if (unit.Orders.TryPeek(out var order) && order.Kind == UnitOrderKind.AttackUnit)
        {
            ResolveFocusedAttack(unit, order);
            return;
        }
        if (unit.CurrentOrder is UnitOrderKind.Move or UnitOrderKind.ForceMove)
        {
            unit.TargetId = 0;
            unit.MeleeMode = false;
            return;
        }
        // Attack-move interrupts its existing route without mutating the command queue.
        // Idle units and hold orders fire from their current position.
        bool marching = unit.CurrentOrder is UnitOrderKind.AttackMove or UnitOrderKind.Patrol;
        bool ready = Tick >= unit.NextAttackTick;
        if (marching && unit.Orders.Peek().Focus is { } focus)
        {
            unit.MeleeMode = unit.Definition.SecondaryWeapon is { } secondary &&
                CanHitDoom(unit.Position, 0, unit.OwnerId, secondary, focus);
            unit.TargetId = CanHitDoom(unit.Position, 0, unit.OwnerId, unit.Weapon, focus) ? focus.Id : 0;
            if (unit.TargetId != 0 && ready)
            {
                unit.NextAttackTick = Tick + unit.Weapon.AttackTicks;
                ShootDoomBuilding(unit.Id, unit.Position, focus, unit.Weapon);
            }
            return;
        }
        int rangeBonus = GarrisonBonus(unit);
        Unit target = null;
        if (unit.Definition.SecondaryWeapon is { } melee)
        {
            if (!unit.Garrisoned) target = FindVisibleZombie(unit.Position, 0, unit.OwnerId, melee);
            unit.MeleeMode = target != null;
        }
        var weapon = unit.Weapon;
        if (target == null)
        {
            bool preferThreat = ready && unit.Definition.Type == UnitType.Sniper;
            if (!preferThreat)
            {
                target = _units.GetValueOrDefault(unit.TargetId);
                if (target != null && !CanShoot(unit, target, weapon, rangeBonus)) target = null;
            }
            if (target == null && (marching || ready))
                target = FindVisibleZombie(unit.Position, 0, unit.OwnerId, weapon, preferThreat, rangeBonus);
        }
        unit.TargetId = target?.Id ?? 0;
        if (target == null && _doomBuildings.Count > 0 && (marching || ready) &&
            FindDoomTarget(unit.Position, 0, unit.OwnerId, weapon, rangeBonus) is { } site)
        {
            unit.TargetId = site.Id;
            if (!ready) return;
            unit.NextAttackTick = Tick + weapon.AttackTicks;
            ShootDoomBuilding(unit.Id, unit.Position, site, weapon);
            return;
        }
        if (target == null || !ready) return;
        unit.NextAttackTick = Tick + weapon.AttackTicks;
        Shoot(unit.Id, unit.OwnerId, unit.Position, target, weapon);
    }

    private Unit FindVisibleZombie(Vector2 from, int sourceId, int ownerId, WeaponDefinition weapon,
        bool preferThreat = false, int rangeBonus = 0)
    {
        float range = weapon.AttackRange + rangeBonus;
        _index.Query(from, range, _combatNearby);
        Unit best = null;
        float minDistance = weapon.MinRange * weapon.MinRange;
        float bestDistance = range * range;
        int bestThreat = int.MinValue;
        foreach (var unit in _combatNearby)
        {
            if (!unit.IsZombie || Fog != null && !Fog.IsVisible((Vector2I)unit.Position)) continue;
            float distance = unit.Position.DistanceSquaredTo(from);
            int threat = preferThreat ? unit.Definition.Threat : 0;
            if (distance < minDistance || threat < bestThreat) continue;
            if (best != null && threat == bestThreat && (distance > bestDistance ||
                (distance == bestDistance && unit.Id >= best.Id))) continue;
            if (!CanFireThrough(from, unit.Position, sourceId, weapon.BlocksOnWalls, ownerId)) continue;
            best = unit;
            bestDistance = distance;
            bestThreat = threat;
        }
        return best;
    }

    private void Shoot(int sourceId, int ownerId, Vector2 from, Unit target, WeaponDefinition weapon)
    {
        int directDamage = weapon.DirectDamage > 0 ? weapon.DirectDamage : weapon.Damage;
        EmitCombat(CombatEventKind.Shot, sourceId, target.Id, from, target.Position, directDamage);
        if (weapon.NoiseRadius > 0) EmitNoise(sourceId, from, weapon.NoiseRadius);
        if (weapon.Shape == AttackShape.Single)
        {
            DamageUnit(sourceId, from, target, directDamage, weapon.DamageType, weapon.Ignites, refreshAggro: true);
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
                if (!CanFireThrough(center, victim.Position, sourceId, weapon.BlocksOnWalls, ownerId)) continue;
            }
            int damage = victim == target ? directDamage : weapon.Damage;
            DamageUnit(sourceId, from, victim, damage, weapon.DamageType, weapon.Ignites, refreshAggro: true);
        }
    }

    private void DamageUnit(int source, Vector2 from, Unit target, int amount, DamageType type,
        bool ignites = false, bool refreshAggro = false)
    {
        int damage = Math.Min(target.HealthHundredths,
            target.Definition.Defense.DamageHundredths(amount, type));
        if (damage <= 0) return;
        int previousHealth = target.Health;
        target.HealthHundredths -= damage;
        // Preserve the integer presentation event. Fractional health stays in the simulation.
        EmitCombat(CombatEventKind.Damage, source, target.Id, from, target.Position, previousHealth - target.Health);
        if (target.HealthHundredths != 0)
        {
            if (target.Definition.RegenFactor > 0) target.RegenAtTick = Tick + RegenDelay;
            if (refreshAggro && target.IsZombie)
            {
                target.AggroSourceId = source;
                target.AggroUntilTick = Tick + AggroTicks;
            }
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
        int healing = (int)Math.Round(maximum * unit.Definition.RegenFactor, MidpointRounding.AwayFromZero);
        unit.HealthHundredths += Math.Min(maximum - unit.HealthHundredths, healing);
        unit.RegenAtTick = unit.HealthHundredths == maximum ? 0 : Tick + TicksPerSecond;
    }

    private void DamageBuilding(int source, Vector2 from, Building target, int amount, bool allowInfection = true)
    {
        int damage = Math.Min(target.Health, amount);
        if (damage <= 0) return;
        int previous = target.Health;
        target.Health -= damage;
        target.RepairAllowedTick = Tick + 5 * TicksPerSecond;
        if (allowInfection && EconomyEnabled) TryInfect(target);
        EmitCombat(CombatEventKind.Damage, source, target.Id, from, target.Center, previous - target.Health);
        if (target.Health != 0) return;
        EmitCombat(CombatEventKind.Death, source, target.Id, target.Center, target.Center, 0);
        RemoveBuilding(target);
    }

    private Building ActiveTrapUnder(Unit unit)
    {
        if (unit.State == ZombieState.Vaulting) return null;
        int id = _map.TrapAt((Vector2I)unit.Position);
        return id != 0 && _buildings.TryGetValue(id, out var trap) && Operating(trap) ? trap : null;
    }

    private float TrapSpeedMultiplier(Unit unit) => ActiveTrapUnder(unit) is { } trap
        ? (100 - trap.Definition.TrapSlowPercent) / 100f : 1f;

    private void ResolveZombie(Unit unit)
    {
        if (unit.State == ZombieState.Vaulting) return;
        var weapon = unit.Definition.Weapon;
        if (unit.State == ZombieState.Windup)
        {
            // The cooldown starts with the swing. Its deadline also identifies the
            // impact tick, so the existing snapshot fields suffice during windup.
            int start = unit.NextAttackTick - weapon.AttackTicks;
            if (Tick < start + weapon.WindupTicks) return;
            Strike(unit, weapon);
        }

        if (unit.Definition.Type == UnitType.Vaulter && unit.VaultDirection != Vector2I.Zero)
            ForgetDistantVault(unit);
        // Re-rank even during cooldown. Changing targets never resets the attack timer.
        bool spitter = unit.Definition.Type == UnitType.Spitter;
        ZombieTarget target;
        if (spitter) target = FindAcidTarget(unit, weapon);
        else
        {
            target = unit.AggroSourceId != 0 ? FindAggroTarget(unit) : default;
            if (target.Id == 0) target = FindLocalTarget(unit);
        }
        if (unit.Definition.NeedsWidePath) target = ResolveWideTarget(unit, target);
        unit.TargetId = target.Id;
        if (target.Id != 0)
        {
            unit.Investigation = null;
            unit.NextWanderTick = 0;
            if (unit.Definition.Type == UnitType.Vaulter && _buildings.TryGetValue(target.Id, out var wall) &&
                wall.Definition.IsWall && PrepareVault(unit, wall.Origin)) return;
            unit.Approach = unit.Definition.NeedsWidePath ? target.Point : target.Point.MoveToward(unit.Position, 0.01f);
            float reach = weapon.AttackRange;
            if (target.DistanceSquared > reach * reach ||
                (unit.Definition.NeedsWidePath && !_planner.Grid.Clear(unit.Position, target.Point.MoveToward(unit.Position, 0.01f))))
            {
                unit.State = ZombieState.Chase;
                return;
            }
            if (spitter) LaunchAcid(unit, target, weapon);
            else BeginZombieAttack(unit, weapon);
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

    private void BeginZombieAttack(Unit unit, WeaponDefinition weapon)
    {
        unit.State = ZombieState.Attack;
        if (Tick < unit.NextAttackTick) return;
        unit.NextAttackTick = Tick + weapon.AttackTicks;
        if (weapon.WindupTicks > 0) unit.State = ZombieState.Windup;
        else Strike(unit, weapon);
    }

    private static readonly Vector2I[] VaultDirections =
        { Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down };

    private bool PrepareVault(Unit unit, Vector2I wall)
    {
        var from = unit.Position;
        var offset = wall - (Vector2I)from;
        Vector2I direction = Vector2I.Zero;
        Vector2 approach = default;
        float bestDistance = float.PositiveInfinity;

        foreach (var candidate in VaultDirections)
        {
            // Approach from the side the actor is already on. Centering first
            // makes the later jump cardinal even when approaching a corner.
            if (Along(offset, candidate) <= 0) continue;
            var point = (Vector2)(wall - candidate) + Vector2.One * 0.5f;
            float distance = from.DistanceSquaredTo(point);
            if (distance >= bestDistance || !_planner.Grid.Clear(from, point) ||
                !TryVaultLanding(wall, candidate, out _)) continue;
            (direction, approach, bestDistance) = (candidate, point, distance);
        }

        if (direction == Vector2I.Zero) return false;
        if (from != approach)
        {
            unit.Approach = approach;
            unit.State = ZombieState.Chase;
            return true;
        }
        unit.State = ZombieState.Vaulting;
        unit.Approach = (Vector2)wall + Vector2.One * 0.5f;
        unit.VaultEndTick = Tick + VaultTicks;
        unit.VaultDirection = direction;
        unit.VaultLanding = Vector2I.Zero;
        return true;
    }

    // Fixed order keeps placement independent of spatial bucket insertion order.
    private static readonly Vector2[] LandingOffsets =
    [
        Vector2.Zero,
        new(-1, 1), new(-1, -1), new(1, 1), new(1, -1),
        Vector2.Left, Vector2.Right, Vector2.Up, Vector2.Down
    ];

    internal Vector2I VaultLandingCell(Vector2I wall, Vector2I direction)
    {
        var cell = wall + direction;
        if (_buildings.TryGetValue(_map.BuildingAt(cell), out var next) &&
            next.Definition.IsWall) cell += direction;
        return cell;
    }

    private bool TryVaultLanding(Vector2I wall, Vector2I direction, out Vector2 landing)
    {
        var cell = VaultLandingCell(wall, direction);
        var center = (Vector2)cell + Vector2.One * 0.5f;
        landing = center;
        if (!_map.IsWalkable(cell) || IsExit(cell)) return false;
        // A unit in a neighboring cell cannot reach the center, but can overlap
        // an off-center position. Collect nearby bodies once for all candidates.
        if (!_index.Occupied(cell)) return true;
        const float separation = UnitRadius * 2;
        _index.Query(center, 1f, _combatNearby);
        foreach (var offset in LandingOffsets)
        {
            var point = center + offset * (0.5f - UnitRadius);
            bool clear = true;
            foreach (var other in _combatNearby)
            {
                if (point.DistanceSquaredTo(other.Position) >= separation * separation) continue;
                clear = false;
                break;
            }
            if (!clear) continue;
            landing = point;
            return true;
        }
        return false;
    }

    private bool VaultWallPresent(Unit unit) => unit.TargetId != 0 &&
        _map.BuildingAt((Vector2I)unit.Position + unit.VaultDirection) == unit.TargetId;

    private Vector2 LandVault(Unit unit)
    {
        if (!VaultWallPresent(unit))
        {
            EndVault(unit);
            return unit.Position;
        }

        var direction = unit.VaultDirection;
        var wall = (Vector2I)unit.Position + direction;
        if (!TryVaultLanding(wall, direction, out var landing))
        {
            unit.VaultEndTick = 0;
            unit.VaultDirection = Vector2I.Zero;
            BeginZombieAttack(unit, unit.Definition.Weapon);
            return unit.Position;
        }

        EndVault(unit);
        unit.VaultDirection = direction;
        unit.VaultLanding = (Vector2I)landing;
        return landing;
    }

    private static void EndVault(Unit unit)
    {
        unit.VaultEndTick = 0;
        unit.VaultDirection = Vector2I.Zero;
        unit.VaultLanding = Vector2I.Zero;
        unit.TargetId = 0;
        unit.State = unit.Assailant ? ZombieState.Assault : ZombieState.Wander;
        unit.NextWanderTick = 0;
    }

    private static int Along(Vector2I offset, Vector2I direction) => offset.X * direction.X + offset.Y * direction.Y;

    private static void ForgetDistantVault(Unit unit)
    {
        var offset = unit.Position - ((Vector2)unit.VaultLanding + Vector2.One * 0.5f);
        float range = unit.Definition.SightRange;
        if (offset.Dot((Vector2)unit.VaultDirection) >= -0.5f && offset.LengthSquared() <= range * range) return;
        unit.VaultDirection = Vector2I.Zero;
        unit.VaultLanding = Vector2I.Zero;
    }

    private static bool IsCrossedWall(Unit unit, Building building)
    {
        if (!building.Definition.IsWall) return false;
        var offset = unit.VaultLanding - building.Origin;
        var direction = unit.VaultDirection;
        int depth = Along(offset, direction);
        return depth is 1 or 2 && Math.Abs(offset.X * direction.Y - offset.Y * direction.X) <= unit.Definition.SightRange;
    }

    private void Strike(Unit attacker, WeaponDefinition weapon)
    {
        var from = attacker.Position;
        bool InReach(Vector2 point) => from.DistanceSquaredTo(point) <= weapon.AttackRange * weapon.AttackRange &&
            _planner.Grid.Clear(from, point.MoveToward(from, 0.01f));

        if (_units.TryGetValue(attacker.TargetId, out var defender))
        {
            if (defender.Garrisoned || !InReach(defender.Position)) return;
            if (weapon.Shape == AttackShape.Cone) Sweep(attacker, defender.Position, weapon);
            else DamageUnit(attacker.Id, from, defender, weapon.Damage, weapon.DamageType);
        }
        else if (_buildings.TryGetValue(attacker.TargetId, out var building) && !building.Definition.IsTrap)
        {
            var point = BuildingEdge(from, building);
            if (!InReach(point)) return;
            if (weapon.Shape == AttackShape.Cone) Sweep(attacker, point, weapon);
            else DamageBuilding(attacker.Id, from, building, weapon.Damage);
        }
    }

    private static Vector2 BuildingEdge(Vector2 from, Building building)
    {
        Vector2 origin = building.Origin;
        if (building.Definition.IsGate) return GateEdge(from, origin, building.Definition.GateAxis);
        return from.Clamp(origin, origin + Vector2.One * building.Definition.Size);
    }

    private static Vector2 GateEdge(Vector2 from, Vector2 origin, Vector2I axis)
    {
        var best = from.Clamp(origin, origin + Vector2.One);
        float distance = from.DistanceSquaredTo(best);
        for (int side = -1; side <= 1; side += 2)
        {
            Vector2 cell = origin + (Vector2)(axis * side);
            var point = from.Clamp(cell, cell + Vector2.One);
            float candidate = from.DistanceSquaredTo(point);
            if (candidate < distance) (best, distance) = (point, candidate);
        }
        return best;
    }

    private bool TryGetAggroSource(Unit zombie, out Unit defender, out Building tower)
    {
        defender = null;
        tower = null;
        int source = zombie.AggroSourceId;
        if (source == 0 || Tick >= zombie.AggroUntilTick) return false;
        if (_units.TryGetValue(source, out defender))
        {
            if (defender.IsZombie || defender.HealthHundredths == 0) return false;
            if (!defender.Garrisoned) return true;
            tower = _buildings[defender.GarrisonId];
            defender = null;
            return true;
        }
        return _buildings.TryGetValue(source, out tower) && tower.Health > 0 && tower.Complete &&
            !tower.Infected && tower.Definition.Kind == BuildingKind.Tower;
    }

    private ZombieTarget FindAggroTarget(Unit zombie)
    {
        if (!TryGetAggroSource(zombie, out var defender, out var tower)) return default;
        return FindAggroTarget(zombie, defender, tower);
    }

    private ZombieTarget FindAggroTarget(Unit zombie, Unit defender, Building tower)
    {
        var from = zombie.Position;
        var point = defender != null ? defender.Position : BuildingEdge(from, tower);
        var grid = _planner.Grid;
        if (grid.Clear(from, point.MoveToward(from, 0.01f), out var blocked))
            return new ZombieTarget(defender?.Id ?? tower.Id, point, from.DistanceSquaredTo(point),
                defender != null ? defender.Definition.Attraction : tower.Definition.Attraction);

        if (!_buildings.TryGetValue(_map.BuildingAt(blocked), out var wall) ||
            !wall.Definition.IsWall ||
            (zombie.VaultDirection != Vector2I.Zero && IsCrossedWall(zombie, wall))) return default;

        point = BuildingEdge(from, wall);
        return grid.Clear(from, point.MoveToward(from, 0.01f))
            ? new ZombieTarget(wall.Id, point, from.DistanceSquaredTo(point), wall.Definition.Attraction)
            : default;
    }

    private const float DefenderAttractionRange = 3f;

    private ZombieTarget FindLocalTarget(Unit zombie, float defenderRange = DefenderAttractionRange,
        float minimumDistanceSquared = -1)
    {
        var from = zombie.Position;
        float radius = zombie.Definition.SightRange;
        ZombieTarget best = default;
        void Consider(int id, Vector2 point, int attraction)
        {
            float distance = from.DistanceSquaredTo(point);
            if (distance <= minimumDistanceSquared || distance > radius * radius) return;
            var candidate = new ZombieTarget(id, point, distance, attraction);
            if (best.Id != 0 && !_preferTarget(candidate, best)) return;
            // Stop just outside a footprint. A wall on this segment is itself a candidate,
            // so a tower behind it cannot be selected through the wall.
            if (_planner.Grid.Clear(from, point.MoveToward(from, 0.01f))) best = candidate;
        }

        if (_units.Count > ZombieCount)
        {
            _index.Query(from, Math.Min(radius, defenderRange), _combatNearby, soldiersOnly: true);
            foreach (var other in _combatNearby)
                if (!other.Garrisoned) Consider(other.Id, other.Position, other.Definition.Attraction);
        }
        if (_buildings.Count == 0) return best;
        bool nearbyRuin = false;
        foreach (var building in NearbyBuildings((Vector2I)from))
        {
            if (building.Infected)
            {
                nearbyRuin = true;
                continue;
            }
            if (zombie.VaultDirection != Vector2I.Zero && IsCrossedWall(zombie, building)) continue;
            Consider(building.Id, BuildingEdge(from, building), building.Definition.Attraction);
        }
        // Infected facilities stop attracting attacks, but must not become indestructible
        // barricades. An assault can clear a ruin that physically blocks its next step.
        if (nearbyRuin && EconomyEnabled && best.Id == 0 && zombie.Assailant &&
            _buildings.TryGetValue(zombie.AssaultBaseId, out var hq) &&
            AssaultField(hq).Next((Vector2I)from) is Vector2I step &&
            !_planner.Grid.Clear(from, (Vector2)step + Vector2.One / 2, out var blocked) &&
            _buildings.TryGetValue(_map.BuildingAt(blocked), out var ruin) && ruin.Infected)
            Consider(ruin.Id, BuildingEdge(from, ruin), 0);
        return best;
    }

    // A bucket contains every footprint intersecting its expanded sight rectangle, in
    // the same order as _buildings. The exact distance and line tests still run per zombie.
    private const int Block = 8;
    private readonly List<Building>[,] _sight;
    private int _sightVersion = -1;

    private List<Building> NearbyBuildings(Vector2I cell)
    {
        if (_sightVersion != _map.Version)
        {
            foreach (var list in _sight) list?.Clear();
            int range = Mathf.CeilToInt(Rules.MaxZombieSightRange);
            foreach (var building in _buildings.Values)
            {
                if (building.Definition.IsTrap) continue;
                var gateExtent = building.Definition.IsGate ? building.Definition.GateAxis.Abs() : Vector2I.Zero;
                var min = (building.Origin - gateExtent - Vector2I.One * range).Max(Vector2I.Zero) / Block;
                var max = (building.Origin + gateExtent + Vector2I.One * (building.Definition.Size + range))
                    .Min(Vector2I.One * (_map.Extent - 1)) / Block;
                for (int y = min.Y; y <= max.Y; y++)
                for (int x = min.X; x <= max.X; x++)
                    (_sight[x, y] ??= new()).Add(building);
            }
            _sightVersion = _map.Version;
        }
        return _sight[cell.X / Block, cell.Y / Block] ??= new();
    }

    private bool CanFireThrough(Vector2 from, Vector2 to, int sourceId, bool blocksOnWalls,
        int ownerId = 0, int targetId = 0)
    {
        // Water passes sight. Defender projectiles can cross allied defenses.
        // Infected sweeps still reach through low walls. Include both ray endpoints.
        int steps = Math.Max(1, Mathf.CeilToInt(from.DistanceTo(to) * 4));
        for (int i = 0; i <= steps; i++)
        {
            var cell = (Vector2I)from.Lerp(to, (float)i / steps);
            if (_map[cell] == Terrain.Rock) return false;
            int id = _map.BuildingAt(cell, includeTraps: false);
            if (id == 0 || id == sourceId || id == targetId) continue;
            if (!blocksOnWalls && _buildings.TryGetValue(id, out var building))
            {
                var definition = building.Definition;
                if (ownerId == 0 && definition.IsWall) continue;
                if (ownerId > 0 && building.OwnerId > 0 && !building.Infected &&
                    (definition.IsWall || definition.IsGate || definition.IsWatchtower ||
                        definition.Kind == BuildingKind.Tower)) continue;
            }
            return false;
        }
        return true;
    }

    private Vector2 MoveZombie(Unit unit)
    {
        unit.InvestigationEnded = false;
        if (unit.Definition.NeedsWidePath) return MoveWideZombie(unit);
        switch (unit.State)
        {
            case ZombieState.Vaulting:
                if (!VaultWallPresent(unit)) EndVault(unit);
                return unit.Position;
            case ZombieState.Chase:
                if (unit.AggroSourceId != 0 && unit.TargetId == unit.AggroSourceId && Tick >= unit.AggroUntilTick)
                    return unit.Position;
                if (!_units.ContainsKey(unit.TargetId) &&
                    (!_buildings.TryGetValue(unit.TargetId, out var building) ||
                    (unit.AggroSourceId != 0 && building.Definition.IsWall &&
                    !TryGetAggroSource(unit, out _, out _))))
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
                float step = unit.Definition.WalkSpeed / TicksPerSecond * TrapSpeedMultiplier(unit);
                return unit.Position.MoveToward(unit.Approach, step);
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
        {
            // A wall placed behind the horde can block the route back to the HQ.
            // In that case the crossed wall must be eligible for targeting again.
            if (unit.State == ZombieState.Assault && unit.VaultDirection != Vector2I.Zero)
            {
                unit.VaultDirection = Vector2I.Zero;
                unit.VaultLanding = Vector2I.Zero;
            }
            goal = (Vector2)(Vector2I)unit.Position + Vector2.One * 0.5f;
        }
        return Steer(unit, goal);
    }
}
