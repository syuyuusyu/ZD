using Godot;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Diagnostics;

public enum UnitOrderKind { Move, ForceMove, AttackMove, Patrol, AttackUnit }

// Members can start a leg on different ticks. Share its landing slots and flow until the map changes.
internal sealed class UnitOrder(UnitOrderKind kind, Vector2 target, int[] members)
{
    internal DoomBuilding Focus { get; init; }
    internal bool PatrolOrigin { get; init; }
    internal int TargetUnitId { get; init; }
    public UnitOrderKind Kind { get; } = kind;
    public Vector2 Target { get; } = target;
    public int[] Members { get; } = members;
    public int Version = -1;
    public readonly Dictionary<int, (Vector2 Center, Vector2 Slot, FlowField Field)> Formation = new();
}

public sealed class Unit
{
    internal Unit(int id, int ownerId, Vector2 position, UnitDefinition definition, bool assault)
    {
        Id = id;
        OwnerId = ownerId;
        Definition = definition;
        Health = definition.MaxHealth;
        Assailant = assault;
        State = ZombieState.Idle;
        Position = PreviousPosition = position;
    }

    public int Id { get; }
    public int OwnerId { get; }
    public UnitDefinition Definition { get; }
    public bool IsZombie => Definition.IsZombie;
    public int Experience { get; internal set; }
    public bool Veteran => Definition.VeteranThreshold > 0 && Experience >= Definition.VeteranThreshold;
    public bool MeleeMode { get; internal set; }
    public WeaponDefinition PrimaryWeapon => Veteran ? Definition.VeteranWeapon : Definition.Weapon;
    public WeaponDefinition Weapon => MeleeMode ? Definition.SecondaryWeapon : PrimaryWeapon;
    public int RegenAtTick { get; internal set; }
    public int BurnUntilTick { get; internal set; }
    public int NextBurnTick { get; internal set; }
    public int BurnSourceId { get; internal set; }
    public bool Burning => BurnUntilTick > 0;
    internal int HealthHundredths { get; set; }
    public int Health
    {
        get => (HealthHundredths + 99) / 100;
        internal set => HealthHundredths = checked(value * 100);
    }
    public bool Holding { get; internal set; }
    public int TargetId { get; internal set; }
    public ZombieState State { get; internal set; }
    public Vector2? Investigation { get; internal set; }
    public Vector2 Position { get; private set; }
    public Vector2 PreviousPosition { get; private set; }
    public Vector2? Destination => Orders.TryPeek(out var order) ? order.Target : null;
    public UnitOrderKind? CurrentOrder => Orders.TryPeek(out var order) ? order.Kind : null;
    public int GarrisonId { get; internal set; }
    public bool Garrisoned { get; internal set; }

    public bool CanControl(int playerId) => !IsZombie && playerId > 0 && OwnerId == playerId;

    public bool Assailant { get; internal set; }
    public int AssaultBaseId { get; internal set; }
    internal int NextAttackTick;
    internal int AggroSourceId;
    internal int AggroUntilTick;
    internal int VaultEndTick;
    internal Vector2I VaultDirection;
    internal Vector2I VaultLanding;
    internal Vector2 Approach;
    internal int NextWanderTick;
    internal bool InvestigationEnded;
    internal Vector2? InvestigatedPoint;
    internal Vector2 InvestigationStop;
    internal int InvestigationVersion;

    internal readonly Queue<Vector2> Route = new();
    internal readonly Queue<UnitOrder> Orders = new();
    internal int RouteVersion = -1;
    internal Vector2 Slot;
    internal Vector2 FormationCenter;
    internal bool HasTemporarySlot => Destination.HasValue && FormationCenter != Destination.Value;
    public bool Waiting => CurrentOrder is not (null or UnitOrderKind.AttackUnit) && RouteVersion >= 0 && Route.Count == 0;

    internal void MoveTo(UnitOrder order, bool append)
    {
        // A unit already waiting at a temporary stop has finished that leg.
        if (!append || Waiting)
            Stop();
        else if (Orders.Count > 1 && Orders.Last().Kind == UnitOrderKind.Patrol)
        {
            // Keep earlier one-way moves, or the current leg if already on patrol.
            var queued = Orders.ToArray();
            int keep = queued.Length;
            while (keep > 1 && queued[keep - 1].Kind == UnitOrderKind.Patrol) keep--;
            Orders.Clear();
            for (int i = 0; i < keep; i++) Orders.Enqueue(queued[i]);
        }
        Holding = false;
        Orders.Enqueue(order);
    }

    internal void PatrolTo(UnitOrder order, bool append)
    {
        if (append && Orders.Count > 0)
        {
            var queued = Orders.ToArray();
            // A patrol is the final part of the queue, after any one-way moves.
            for (int i = queued.Length - 1; i >= 0 && queued[i].Kind == UnitOrderKind.Patrol; i--)
            {
                if (!queued[i].PatrolOrigin) continue;
                // An in-progress return remains in progress. Insert before the next return.
                int insertAt = i == 0 ? queued.Length : i;
                Orders.Clear();
                for (int j = 0; j < queued.Length; j++)
                {
                    if (j == insertAt) Orders.Enqueue(order);
                    Orders.Enqueue(queued[j]);
                }
                if (insertAt == queued.Length) Orders.Enqueue(order);
                if (Waiting) RouteVersion = -1;
                return;
            }
        }

        Vector2 origin = Position;
        if (!append || Waiting)
            Stop();
        else if (Orders.Count > 0)
            origin = Orders.Last().Target;
        Holding = false;
        Orders.Enqueue(order);
        Orders.Enqueue(new UnitOrder(UnitOrderKind.Patrol, origin, [Id]) { PatrolOrigin = true });
    }

    internal void Stop()
    {
        Orders.Clear();
        Route.Clear();
        RouteVersion = -1;
        Holding = false;
        TargetId = 0;
    }

    internal void Advance(Vector2 next)
    {
        PreviousPosition = Position;
        Position = next;
        while (Route.TryPeek(out var point) && point == Position)
        {
            Route.Dequeue();
            if (Route.Count == 0 && CurrentOrder != UnitOrderKind.AttackUnit && (!HasTemporarySlot || Orders.Count > 1))
                FinishLeg();
        }
    }

    internal void FinishLeg()
    {
        var finished = Orders.Dequeue();
        if (finished.Kind == UnitOrderKind.Patrol && Orders.TryPeek(out var next) && next.Kind == UnitOrderKind.Patrol)
            Orders.Enqueue(finished);
        RouteVersion = -1;
    }

    internal void FinishFocus()
    {
        Orders.Dequeue();
        Route.Clear();
        RouteVersion = -1;
        TargetId = 0;
    }

    internal void RestorePosition(Vector2 position, Vector2 previousPosition)
    {
        Position = position;
        PreviousPosition = previousPosition;
    }
}

public interface IWorldCommand
{
    int PlayerId { get; }
    int Sequence { get; }
}

public readonly record struct MoveCommand(int PlayerId, int Sequence, int[] UnitIds, Vector2 Target,
    bool Append = false, UnitOrderKind Kind = UnitOrderKind.Move, int TargetUnitId = 0) : IWorldCommand;

public readonly record struct StopCommand(int PlayerId, int Sequence, int[] UnitIds) : IWorldCommand;
public readonly record struct HoldCommand(int PlayerId, int Sequence, int[] UnitIds) : IWorldCommand;

public readonly record struct AcidShot(int SourceId, Vector2 From, Vector2 To, int ImpactTick);

public sealed partial class UnitWorld
{
    public const int TicksPerSecond = 20;
    public const int AcidFlightTicks = TicksPerSecond / 2;
    internal const int AggroTicks = 3 * TicksPerSecond;
    private const float FormationSpacing = 0.7f;
    internal const float UnitRadius = 0.2f;

    private readonly TestMap _map;
    internal int MapExtent => _map.Extent;
    private readonly SpatialGrid _index;
    private readonly List<Unit> _nearby = new();
    private readonly List<Unit> _landingVaulters = new();
    private readonly List<AcidShot> _acidShots = new();
    public IReadOnlyList<AcidShot> AcidShots => _acidShots;
    private readonly RoutePlanner _planner;
    private readonly Queue<(Vector2I Cell, TerrainEdit Edit)> _edits = new();
    private readonly Dictionary<int, Unit> _units = new();
    private readonly Queue<IWorldCommand> _commands = new();
    // These orders have passed the sequence check, but have not touched a unit yet.
    private readonly Queue<IWorldCommand> _pausedUnitOrders = new();
    private readonly Dictionary<int, int> _lastSequence = new();
    private int _lastEntityId;

    public UnitRules Rules { get; }
    public IReadOnlyDictionary<int, Unit> Units { get; }
    public int Tick { get; private set; }
    public event Action<MoveCommand, bool> CommandResolved;
    public event Action<StopCommand, bool> StopResolved;
    public event Action<HoldCommand, bool> HoldResolved;
    public event Action<Vector2I, bool> EditResolved;
    internal event Action<IWorldCommand, CommandResult> Resolved;
    public int SearchCount => _planner.Searches;
    public int FlowBuilds => _planner.FlowBuilds;
    public double PlanningMs => _planner.PlanningMs;
    internal long Candidates => _index.Candidates;
    internal bool HasDefenderAt(Vector2I cell) => _index.HasDefenderAt(cell);
    internal double FormationMs { get; private set; }

    public UnitWorld(TestMap map, Func<ZombieTarget, ZombieTarget, bool> preferTarget = null, UnitRules rules = null)
    {
        Rules = rules ?? UnitRules.Default;
        _preferTarget = preferTarget ?? ZombieTarget.PreferNearest;
        _map = map;
        _index = new SpatialGrid(Rules, map.Extent);
        _planner = new RoutePlanner(map);
        int sightBuckets = (map.Extent + Block - 1) / Block;
        _sight = new List<Building>[sightBuckets, sightBuckets];
        Units = new ReadOnlyDictionary<int, Unit>(_units);
        Buildings = new ReadOnlyDictionary<int, Building>(_buildings);
    }

    public Unit Spawn(int ownerId, Vector2 position, UnitType type = UnitType.Soldier)
    {
        if (ownerId <= 0) throw new ArgumentOutOfRangeException(nameof(ownerId));
        return SpawnUnit(ownerId, position, type, false);
    }

    public Unit SpawnZombie(Vector2 position, bool assault = false, UnitType type = UnitType.Runner) =>
        SpawnUnit(0, position, type, assault);

    private Unit SpawnUnit(int ownerId, Vector2 position, UnitType type, bool assault, bool developerSpawn = false)
    {
        var definition = Rules.For(type);
        if (definition == null || definition.IsZombie != (ownerId == 0) ||
            (definition.InitialMapOnly && (assault || Tick != 0 && !developerSpawn)))
            throw new ArgumentOutOfRangeException(nameof(type));
        if (!(definition.NeedsWidePath ? CanStandWide(position) : IsWalkable(position, !definition.IsZombie)))
            throw new ArgumentOutOfRangeException(nameof(position));

        var unit = new Unit(checked(++_lastEntityId), ownerId, position, definition, assault);
        _units.Add(unit.Id, unit);
        _index.Add(unit);
        Fog?.Add(unit);
        if (unit.IsZombie) ZombieCount++;
        else if (EconomyEnabled) ChangeEconomyUnits(unit, 1);
        if (assault)
        {
            AssaultCount++;
            unit.AssaultBaseId = definition.NeedsWidePath ? NearestWideBase(position) : NearestBase((Vector2I)position);
        }
        return unit;
    }

    public void Destroy(int id)
    {
        if (_units.Remove(id, out var unit))
        {
            _index.Remove(unit, unit.Position);
            Fog?.Remove(unit);
            _exits.Remove(id);
            unit.Health = 0;
            if (unit.GarrisonId != 0) LeaveGarrison(unit);
            if (unit.IsZombie) ZombieCount--;
            else if (EconomyEnabled) ChangeEconomyUnits(unit, -1);
            if (unit.Assailant) AssaultCount--;
        }
    }

    public List<Unit> QueryRadius(Vector2 point, float radius)
    {
        var result = new List<Unit>();
        _index.Query(point, radius, result);
        return result;
    }

    public void EnqueueEdit(Vector2I cell, TerrainEdit edit) => _edits.Enqueue((cell, edit));

    public void Enqueue(MoveCommand command) => _commands.Enqueue(command with { UnitIds = CopyUnitIds(command.UnitIds) });

    public void Enqueue(StopCommand command) => _commands.Enqueue(command with { UnitIds = CopyUnitIds(command.UnitIds) });

    public void Enqueue(HoldCommand command) => _commands.Enqueue(command with { UnitIds = CopyUnitIds(command.UnitIds) });

    public void Enqueue(RallyCommand command) => _commands.Enqueue(command);

    internal void Submit(IWorldCommand command)
    {
        switch (command)
        {
            case MoveCommand move: Enqueue(move); break;
            case StopCommand stop: Enqueue(stop); break;
            case HoldCommand hold: Enqueue(hold); break;
            case GarrisonCommand garrison: Enqueue(garrison); break;
            case BuildCommand build: Enqueue(build); break;
            case ProductionCommand production: Enqueue(production); break;
            case RallyCommand rally: Enqueue(rally); break;
            case ReadyCommand ready: _commands.Enqueue(ready); break;
            default: throw new ArgumentException("Unknown world command");
        }
    }

    // The queued selection must remain stable even if the caller changes its array.
    private static int[] CopyUnitIds(int[] ids) => ids == null ? Array.Empty<int>() : (int[])ids.Clone();

    // Local only. IDs increase monotonically, even for several placements at the same tick.
    private (int LastId, Price Stock)? _pauseStart;

    internal bool IsNewPausedSite(Building site) => _pauseStart is { } start &&
        site is { OwnerId: 1, Complete: false } && site.Id > start.LastId;

    internal void EndConstructionPause() => _pauseStart = null;

    internal static bool IsPausedConstruction(IWorldCommand command) =>
        command is BuildCommand { Action: BuildAction.Place or BuildAction.Cancel or BuildAction.Demolish } or RallyCommand;

    // A local pause can start between a click and its physics frame, or on loading a save.
    // Consume sequence numbers through the last construction edit or rally change, deferring intervening unit orders.
    internal void ResolvePausedConstruction()
    {
        if (MatchFinished || SecondBaseId != 0) return;
        _pauseStart ??= (_lastEntityId, _stock[1]);
        int count = 0, through = 0;
        foreach (var command in _commands)
        {
            count++;
            if (IsPausedConstruction(command)) through = count;
        }
        if (through == 0) return;
        var results = ApplyQueuedCommands(through);
        Fog?.Update();
        foreach (var (command, result) in results) Report(command, result);
    }

    private static bool IsUnitOrder(IWorldCommand command) =>
        command is MoveCommand or StopCommand or HoldCommand or GarrisonCommand;

    private CommandResult ApplyCommand(IWorldCommand command) => command switch
    {
        BuildCommand build => ApplyBuild(build),
        ProductionCommand production when EconomyEnabled => ApplyProduction(production),
        RallyCommand rally => ApplyRally(rally),
        ReadyCommand ready => ApplyReady(ready),
        MoveCommand move when ApplyMove(move) => CommandResult.Success,
        StopCommand stop when ApplyStop(stop) => CommandResult.Success,
        HoldCommand hold when ApplyHold(hold) => CommandResult.Success,
        GarrisonCommand garrison => ApplyGarrison(garrison),
        _ => CommandResult.Invalid
    };

    private List<(IWorldCommand Command, CommandResult Result)> ApplyQueuedCommands(int? pausedPrefix = null)
    {
        if (_commands.Count == 0 && _pausedUnitOrders.Count == 0) return null;
        Fog?.Update(publish: false);
        int sightMapVersion = _map.Version;
        var results = new List<(IWorldCommand, CommandResult)>();
        if (!pausedPrefix.HasValue)
            while (_pausedUnitOrders.TryDequeue(out var order))
                results.Add((order, ApplyCommand(order)));

        int limit = pausedPrefix ?? int.MaxValue;
        while (limit-- > 0 && _commands.TryDequeue(out var command))
        {
            var result = CommandResult.Duplicate;
            if (command.Sequence > _lastSequence.GetValueOrDefault(command.PlayerId))
            {
                // Failed commands also consume a sequence, across all command types.
                _lastSequence[command.PlayerId] = command.Sequence;
                if (pausedPrefix.HasValue && IsUnitOrder(command))
                {
                    _pausedUnitOrders.Enqueue(command);
                    continue;
                }
                if (Fog != null && sightMapVersion != _map.Version &&
                    command is MoveCommand { Kind: UnitOrderKind.AttackUnit })
                {
                    Fog.Update(publish: false);
                    sightMapVersion = _map.Version;
                }
                result = ApplyCommand(command);
            }
            results.Add((command, result));
        }
        return results;
    }

    public void Step() => AdvanceStep(reportResults: true);

    // Guest-facing order feedback comes from the host's Result packet, exactly once.
    internal void ReplayHostStep() => AdvanceStep(reportResults: false);

    private void AdvanceStep(bool reportResults)
    {
        if (MatchFinished) return;
        EndConstructionPause();
        Tick++;
        BeginCombatStep();
        var results = ApplyQueuedCommands();
        AdvanceConstruction();
        if (EconomyEnabled) AdvanceEconomy();
        while (_edits.TryDequeue(out var edit))
        {
            bool occupied = _index.Occupied(edit.Cell) || IsExit(edit.Cell);
            if (!occupied && edit.Edit is TerrainEdit.PlaceRock or TerrainEdit.RemoveBridge)
                occupied = WideUnitOverlaps(edit.Cell);
            bool ok = !EconomyEnabled && _map.TryEdit(edit.Cell, edit.Edit, Tick, occupied);
            EditResolved?.Invoke(edit.Cell, ok);
        }

        AdvanceWaves();
        foreach (var unit in _units.Values)
        {
            Vector2 next = unit.Position;
            if (unit.State == ZombieState.Vaulting && Tick >= unit.VaultEndTick)
            {
                _landingVaulters.Add(unit);
                continue;
            }
            if (unit.IsZombie)
                next = MoveZombie(unit);
            else if (_exits.TryGetValue(unit.Id, out var exit))
                next = MoveOffSite(unit, exit);
            else if (!AttackMovePaused(unit))
            {
                while (unit.Orders.TryPeek(out var order) && order.Focus is { Health: 0 })
                    unit.FinishFocus();
                if (unit.Orders.TryPeek(out var walkingOrder))
                {
                    if (walkingOrder.Kind == UnitOrderKind.AttackUnit)
                    {
                        _focusedAttackers.Add((unit, walkingOrder));
                        continue;
                    }
                    if (unit.RouteVersion != _map.Version)
                    {
                        if (walkingOrder.Kind == UnitOrderKind.Patrol) PlanPatrol(unit);
                        else PlanOrder(unit);
                    }
                    if (unit.Route.TryPeek(out var waypoint)) next = Steer(unit, waypoint);
                }
            }
            AdvanceUnit(unit, next);
            if (!unit.IsZombie && unit.CurrentOrder == UnitOrderKind.AttackUnit) _focusedAttackers.Add((unit, null));
            if (unit.GarrisonId != 0 && !unit.Garrisoned && !unit.Destination.HasValue)
                FinishGarrisonOrder(unit);
        }

        // Ordinary movement may open or occupy landing cells. Resolve competing
        // jumps against the updated index in ID order, independent of dictionary slots.
        if (_landingVaulters.Count > 0)
        {
            _landingVaulters.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var unit in _landingVaulters) AdvanceUnit(unit, LandVault(unit));
            _landingVaulters.Clear();
        }
        // Combat uses the moved units' sight. Only the completed step records
        // exploration so a snapshot can reconstruct the same history.
        Fog?.Update(publish: false);
        if (AdvanceFocusedAttacks()) Fog?.Update(publish: false);
        _nearby.Clear();
        ResolveCombat();
        if (_doomBuildings.Count > 0 || _collapsedDoomBuildings.Count > 0) AdvanceDoomTown();
        ResolveDefense();
        Fog?.Update();
        FinishLostFocusedAttacks();

        if (reportResults && results != null)
            foreach (var (command, result) in results)
                Report(command, result);
    }

    private void AdvanceUnit(Unit unit, Vector2 next)
    {
        unit.Advance(next);
        if ((Vector2I)unit.Position == (Vector2I)unit.PreviousPosition) return;
        _index.Remove(unit, unit.PreviousPosition);
        _index.Add(unit);
    }

    internal void Report(IWorldCommand command, CommandResult result)
    {
        Resolved?.Invoke(command, result);
        if (command is MoveCommand move) CommandResolved?.Invoke(move, result == CommandResult.Success);
        if (command is StopCommand stop) StopResolved?.Invoke(stop, result == CommandResult.Success);
        if (command is HoldCommand hold) HoldResolved?.Invoke(hold, result == CommandResult.Success);
        if (command is BuildCommand build) BuildResolved?.Invoke(build, result);
    }

    private Vector2 Steer(Unit unit, Vector2 waypoint)
    {
        var from = unit.Position;
        bool friendly = !unit.IsZombie;
        var grid = friendly ? _planner.FriendlyGrid : _planner.Grid;
        float step = unit.Definition.MoveSpeed / TicksPerSecond * 10 / _map.Cost((Vector2I)from, friendly);
        if (!friendly) step *= TrapSpeedMultiplier(unit);
        var straight = from.MoveToward(waypoint, step);
        if (straight != waypoint)
        {
            // Soft separation: bias toward free space but always make forward progress.
            const float spacing = 0.62f;
            var forward = (waypoint - from).Normalized();
            var side = forward.Orthogonal();
            float lateral = 0, brake = 0;
            _index.Query(from, spacing, _nearby);
            foreach (var other in _nearby)
            {
                if (other == unit || other.Garrisoned) continue;
                var offset = other.Position - from;
                if (offset.Dot(forward) <= 0) continue;
                float pressure = 1 - offset.Length() / spacing;
                float cross = offset.Dot(side);
                lateral += (Mathf.Abs(cross) < 0.001f ? 1 : -Mathf.Sign(cross)) * pressure;
                brake = Mathf.Max(brake, pressure);
            }
            if (brake > 0)
            {
                var direction = (forward + side * Mathf.Clamp(lateral * 2, -1, 1)).Normalized();
                var adjusted = from + direction * step * (1 - brake * 0.75f);
                if (grid.Clear(from, adjusted) && grid.Clear(adjusted, waypoint))
                    return adjusted;
            }
        }
        return grid.Clear(from, straight) ? straight : from;
    }

    private bool ApplyMove(MoveCommand command)
    {
        if (command.Kind is not (UnitOrderKind.Move or UnitOrderKind.ForceMove or UnitOrderKind.AttackMove or UnitOrderKind.Patrol or UnitOrderKind.AttackUnit) ||
            !InBounds(command.Target, _map.Extent))
            return false;
        bool focusValid = command.Kind == UnitOrderKind.AttackUnit
            ? FocusedTarget(command.TargetUnitId) != null : command.TargetUnitId == 0;
        if (!focusValid) return false;

        var units = ControlledUnits(command.PlayerId, command.UnitIds);
        if (units.Count == 0)
            return false;
        var order = CreateMoveOrder(command.Kind, command.Target, units.Select(u => u.Id).ToArray(), command.TargetUnitId);
        foreach (var unit in units)
        {
            bool stayInTower = unit.Garrisoned && (command.Kind == UnitOrderKind.AttackUnit ||
                command.Append && unit.CurrentOrder == UnitOrderKind.AttackUnit);
            if (unit.GarrisonId != 0 && !stayInTower) LeaveGarrison(unit);
            if (command.Kind == UnitOrderKind.Patrol) unit.PatrolTo(order, command.Append);
            else unit.MoveTo(order, command.Append);
        }
        return true;
    }

    private UnitOrder CreateMoveOrder(UnitOrderKind kind, Vector2 target, int[] members, int targetUnitId = 0)
    {
        var focus = kind == UnitOrderKind.AttackMove ? _map.DoomAt((Vector2I)target) : null;
        if (focus != null && Fog != null && !Fog.IsVisible(focus)) focus = null;
        return new UnitOrder(kind, target, members) { Focus = focus, TargetUnitId = targetUnitId };
    }

    private bool ApplyStop(StopCommand command)
    {
        var units = ControlledUnits(command.PlayerId, command.UnitIds);
        foreach (var unit in units) StopWithoutLeavingTower(unit);
        return units.Count > 0;
    }

    private bool ApplyHold(HoldCommand command)
    {
        var units = ControlledUnits(command.PlayerId, command.UnitIds);
        foreach (var unit in units)
        {
            StopWithoutLeavingTower(unit);
            unit.Holding = true;
        }
        return units.Count > 0;
    }

    private List<Unit> ControlledUnits(int playerId, int[] ids)
    {
        var units = new List<Unit>();
        var seen = new HashSet<int>();
        foreach (int id in ids)
        {
            if (seen.Add(id) && _units.TryGetValue(id, out var unit) && unit.CanControl(playerId))
                units.Add(unit);
        }
        return units;
    }

    private void PlanPatrol(Unit unit)
    {
        int remaining = unit.Orders.Count;
        do
        {
            PlanOrder(unit);
            if (unit.Route.Count > 1 || unit.Route.TryPeek(out var point) && point != unit.Position ||
                unit.Orders.Count < 2)
                return;
            unit.Route.Clear();
            unit.FinishLeg();
            var next = unit.Orders.Peek().Kind;
            if (next != UnitOrderKind.Patrol)
            {
                if (next != UnitOrderKind.AttackUnit) PlanOrder(unit);
                return;
            }
        } while (--remaining > 0);

        // When every point resolves to the same position, retry after a map or order change.
        unit.RouteVersion = _map.Version;
    }

    private void PlanOrder(Unit unit)
    {
        var order = unit.Orders.Peek();
        var grid = _planner.FriendlyGrid;
        if (order.Members.Length == 1)
        {
            var stop = grid.Clear(unit.Position, order.Target) ? order.Target : grid.ClosestReachable(unit.Position, order.Target);
            if (unit.GarrisonId != 0 && stop != order.Target)
            {
                LeaveGarrison(unit);
                return;
            }
            unit.FormationCenter = unit.Slot = stop;
            _planner.Plan(unit, null);
            return;
        }

        if (order.Version != _map.Version) PlanFormation(order);
        var plan = order.Formation[unit.Id];
        unit.FormationCenter = plan.Center;
        unit.Slot = plan.Slot;
        _planner.Plan(unit, plan.Field);
    }

    private void PlanFormation(UnitOrder order)
    {
        long start = Stopwatch.GetTimestamp();
        double planning = PlanningMs;
        var grid = _planner.FriendlyGrid;
        var members = order.Members.Select(id => _units.GetValueOrDefault(id)).OfType<Unit>().ToList();
        var arrived = members.Where(u => !u.Destination.HasValue).Select(u => u.Position).ToHashSet();
        // A soldier still inside the reservation will rejoin from its assigned side.
        Vector2 Start(Unit u) => _exits.TryGetValue(u.Id, out var exit) ? exit.Destination : u.Position;
        // Reserve slots for queued members too, without changing their current route.
        foreach (var region in members.Where(u => u.Orders.Contains(order)).GroupBy(u => grid.Region((Vector2I)Start(u))))
        {
            var units = region.ToList();
            var center = grid.ClosestReachable(Start(units[0]), order.Target);
            var field = units.Count >= 8 ? _planner.Field((Vector2I)center, friendly: true) : null;
            if (units.Any(u => !order.Formation.TryGetValue(u.Id, out var old) || old.Center != center ||
                grid.Region((Vector2I)old.Slot) != region.Key))
            {
                var slots = FindDestinations(center, units.Count, region.Key, arrived, center != order.Target);
                AssignDestinations(units, slots, center, order, field);
            }
            else
            {
                foreach (var unit in units)
                    order.Formation[unit.Id] = (center, order.Formation[unit.Id].Slot, field);
            }
        }
        order.Version = _map.Version;
        FormationMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds - (PlanningMs - planning);
    }

    private static bool InBounds(Vector2 position, int extent = TestMap.Size) =>
        position.X >= 0 && position.X < extent && position.Y >= 0 && position.Y < extent;

    private bool IsWalkable(Vector2 position, bool friendly) =>
        InBounds(position, _map.Extent) && _map.IsWalkable((Vector2I)position, friendly);

    private List<Vector2> FindDestinations(Vector2 target, int count, int region, HashSet<Vector2> arrived, bool temporary)
    {
        // A waiting formation should stay near the obstacle, even on a narrow shore.
        int maxRadius = temporary ? Mathf.CeilToInt(Mathf.Sqrt(count) * 2) : Mathf.CeilToInt(_map.Extent / FormationSpacing);
        int radius = Math.Min(Mathf.CeilToInt(Mathf.Sqrt(count) / 2), maxRadius);
        float spacing = FormationSpacing;
        var destinations = new List<Vector2>();

        // Expand the same lattice when the initial formation runs into water, rock or a map edge.
        while (true)
        {
            destinations.Clear();
            for (int y = -radius; y <= radius; y++)
            {
                for (int x = -radius; x <= radius; x++)
                {
                    var point = target + new Vector2(x, y) * spacing;
                    if (!InBounds(point, _map.Extent) || _planner.FriendlyGrid.Region((Vector2I)point) != region ||
                        arrived.Contains(point))
                        continue;
                    if (temporary && spacing == FormationSpacing && point != target && !HasRoomToWait(point)) continue;
                    destinations.Add(point);
                }
            }

            if (destinations.Count >= count) break;
            if (radius < maxRadius)
                radius = Math.Min(radius * 2, maxRadius);
            else
            {
                // On a tiny island, tighten the formation instead of stacking units.
                spacing /= 2;
                radius = Mathf.CeilToInt(Mathf.Sqrt(count));
                maxRadius = Math.Max(maxRadius, radius);
            }
        }

        destinations.Sort((a, b) =>
        {
            int distance = a.DistanceSquaredTo(target).CompareTo(b.DistanceSquaredTo(target));
            if (distance != 0)
                return distance;
            int x = a.X.CompareTo(b.X);
            return x != 0 ? x : a.Y.CompareTo(b.Y);
        });
        if (destinations.Count > count)
            destinations.RemoveRange(count, destinations.Count - count);
        return destinations;
    }

    private bool HasRoomToWait(Vector2 point)
    {
        var margin = Vector2.One * UnitRadius;
        return IsWalkable(point - margin, friendly: true) && IsWalkable(point + margin, friendly: true) &&
            IsWalkable(point - margin.Orthogonal(), friendly: true) && IsWalkable(point + margin.Orthogonal(), friendly: true);
    }

    private static void AssignDestinations(List<Unit> units, List<Vector2> destinations, Vector2 target,
        UnitOrder order, FlowField field)
    {
        units.Sort((a, b) => a.Id.CompareTo(b.Id));
        var center = Vector2.Zero;
        foreach (var unit in units)
            center += unit.Position;
        center /= units.Count;

        // Compare translated formation positions, so nearby units tend to keep their relative order.
        units.Sort((a, b) =>
        {
            int distance = b.Position.DistanceSquaredTo(center).CompareTo(a.Position.DistanceSquaredTo(center));
            return distance != 0 ? distance : a.Id.CompareTo(b.Id);
        });
        foreach (var unit in units)
        {
            var preferred = target + (unit.Position - center);
            int best = 0;
            for (int i = 1; i < destinations.Count; i++)
                if (destinations[i].DistanceSquaredTo(preferred) < destinations[best].DistanceSquaredTo(preferred))
                    best = i;

            order.Formation[unit.Id] = (target, destinations[best], field);
            destinations.RemoveAt(best);
        }
    }
}
