using Godot;
using System;
using System.Collections.Generic;

public enum DefensePhase { Sandbox, Preparing, Fighting, Victory, Defeat }
public readonly record struct ReadyCommand(int PlayerId, int Sequence, int Wave) : IWorldCommand;

public sealed partial class UnitWorld
{
    private static readonly Vector2I[][] Fronts =
    [
        [Vector2I.Up], [Vector2I.Right], [Vector2I.Down], [Vector2I.Left],
        [Vector2I.Up, Vector2I.Down],
        [Vector2I.Up, Vector2I.Right, Vector2I.Down, Vector2I.Left],
        [Vector2I.Right, Vector2I.Left]
    ];
    private readonly Dictionary<int, FlowField> _assaultFields = new();
    private int _assaultVersion = -1;
    private int _waveTick;
    private bool _startRequested;
    private readonly int[] _pendingFronts = new int[4];
    public int PendingSpawns { get; private set; }
    public bool AssaultBlocked { get; private set; }

    public DefensePhase Phase { get; private set; }
    public bool MatchFinished => Phase is DefensePhase.Victory or DefensePhase.Defeat;
    public int BaseId { get; private set; }
    public int BaseHealth => _buildings.TryGetValue(BaseId, out var b) ? b.Health : 0;
    public int SecondBaseId { get; private set; }
    public int SecondBaseHealth => _buildings.TryGetValue(SecondBaseId, out var b) ? b.Health : 0;
    public int ReadyMask { get; private set; }
    public int Wave { get; private set; }
    public int WaveTicksLeft => Phase == DefensePhase.Preparing && _waveTick > 0 ? _waveTick - Tick : 0;
    public int SecondsLeft => (WaveTicksLeft + TicksPerSecond - 1) / TicksPerSecond;
    public int TotalSpawned { get; private set; }
    internal int MobilizedCount { get; private set; }

    // Scenario setup is separate from the empty world used for tools and simulation tests.
    public void StartDefense(bool cooperative = false)
    {
        var camps = _map.BattleLayout;
        bool planned = camps?.Layout != null;
        var origin = planned ? camps.FirstCenter - Vector2I.One * 2 :
            _map.RandomEconomy ? Vector2I.One * (_map.Extent / 2 - 2) : new Vector2I(68, 60);
        if (Tick != 0 || BaseId != 0 || !EmptyBaseSite(origin))
            throw new InvalidOperationException("Defense requires a fresh world with an empty base site.");
        var second = new Vector2I(60, 60);
        if (cooperative)
        {
            if (planned)
                second = camps.SecondCenter - Vector2I.One * 2;
            else if (_map.RandomEconomy)
                second = FindCooperativeBase(origin) ??
                    throw new InvalidOperationException("Random economy requires an empty second base site.");
            if (!EmptyBaseSite(second))
                throw new InvalidOperationException("Defense requires an empty second base site.");
        }
        BaseId = AddBase(1, origin);
        if (cooperative) SecondBaseId = AddBase(2, second);
        _points[1] = _points[2] = 800;
        PrepareWave(40);
        if (EconomyEnabled && !Survival) _waveTick = 0;
    }

    private bool EmptyBaseSite(Vector2I origin) =>
        CheckPlacement(1, BuildingKind.Headquarters, origin, out var occupants, out _, out _) == CommandResult.Success &&
        occupants == null;

    private Vector2I? FindCooperativeBase(Vector2I first)
    {
        int size = DefinitionFor(BuildingKind.Headquarters).Size;
        var firstCamp = new Rect2I(first, new Vector2I(size, size + 2));
        var center = first + Vector2I.One * (size / 2);
        const int safeRadius = 26;
        int region = _planner.Grid.Region(first);
        int bestDistance = int.MaxValue;
        Vector2I? best = null;
        // Search the existing opening before either base is stamped. The two
        // southern rows match the normal economy starting formation.
        for (int y = -safeRadius; y <= safeRadius; y++)
        for (int x = -safeRadius; x <= safeRadius; x++)
        {
            var offset = new Vector2I(x, y);
            int distance = offset.LengthSquared();
            if (distance >= bestDistance) continue;
            var origin = first + offset;
            var camp = new Rect2I(origin - Vector2I.One, new Vector2I(size + 2, size + 3));
            if (camp.Intersects(firstCamp) || !HasClearGround(camp) || !EmptyBaseSite(origin) ||
                _planner.Grid.Region(origin) != region) continue;
            best = origin;
            bestDistance = distance;
        }
        return best;

        bool HasClearGround(Rect2I camp)
        {
            if (!_map.BuildArea.Encloses(camp)) return false;
            for (int y = camp.Position.Y; y < camp.End.Y; y++)
            for (int x = camp.Position.X; x < camp.End.X; x++)
            {
                var cell = new Vector2I(x, y);
                if (((cell - center) * 2 + Vector2I.One).LengthSquared() >= 4 * safeRadius * safeRadius ||
                    !TestMap.IsBuildable(_map[cell])) return false;
            }
            return true;
        }
    }

    // Ten rows allow the same 2:6:2 formation for either army size.
    internal static UnitType DefenderInRow(int row) =>
        row < 2 ? UnitType.Ranger : row < 8 ? UnitType.Soldier : UnitType.Sniper;

    internal void SpawnSingleDefenders(bool heavyTrial)
    {
        System.ReadOnlySpan<UnitType> heavy = [UnitType.Flamer, UnitType.Mutant, UnitType.RocketTrooper, UnitType.Mech];
        for (int y = 0; y < 10; y++)
        for (int x = 0; x < 10; x++)
        {
            // Replace eight soldiers and give each pair its own space ahead of the main line.
            if (heavyTrial && y == 2 && x < 8)
                Spawn(1, new Vector2(60.5f + x, 57.5f), heavy[x / 2]);
            else
                Spawn(1, new Vector2(60.1f + 0.76f * x + x / 5, 60.1f + 0.76f * y + y / 5),
                    DefenderInRow(y));
        }
    }

    internal void StartCooperativeDefense()
    {
        StartDefense(true);
        for (int owner = 1; owner <= 2; owner++)
        for (int i = 0; i < 50; i++)
            Spawn(owner, new Vector2((owner == 1 ? 68.25f : 60.25f) + i % 5 * 0.7f, 64.25f + i / 5 * 0.7f),
                DefenderInRow(i / 5));
        SpawnRoamers();
    }

    private int AddBase(int playerId, Vector2I origin)
    {
        int id = checked(++_lastEntityId);
        var hq = DefinitionFor(BuildingKind.Headquarters);
        _buildings.Add(id, new Building(id, playerId, hq, origin) { ProgressTicks = hq.BuildTicks });
        _map.SetBuilding(origin, hq, id, Tick);
        return id;
    }

    internal void SpawnRoamers()
    {
        Vector2I[] packs = [new(48, 53), new(64, 48), new(81, 70), new(61, 80), new(35, 67), new(97, 45)];
        for (int pack = 0; pack < packs.Length; pack++)
        for (int i = 0; i < 4; i++)
        {
            var type = i switch
            {
                3 when pack == 5 => UnitType.Chubby,
                3 when pack >= 3 => UnitType.Executive,
                2 or 3 => UnitType.Runner,
                _ => UnitType.Walker
            };
            SpawnZombie((Vector2)packs[pack] + new Vector2(i % 2 + 0.5f, i / 2 + 0.5f), type: type);
        }
    }

    private bool CanPlaceInDefense(BuildingKind kind) => BaseId == 0 || kind != BuildingKind.Headquarters;

    private void PrepareWave(int seconds)
    {
        Wave++;
        ReadyMask = 0;
        Phase = DefensePhase.Preparing;
        _waveTick = Survival ? ArrivalTick(Wave) : Tick + seconds * TicksPerSecond;
    }

    public void RequestWave()
    {
        if (SecondBaseId == 0 && Phase == DefensePhase.Preparing) _startRequested = true;
    }

    private CommandResult ApplyReady(ReadyCommand command)
    {
        if (SecondBaseId == 0 || command.PlayerId is not (1 or 2) ||
            Phase != DefensePhase.Preparing || Wave != command.Wave) return CommandResult.Invalid;
        ReadyMask |= 1 << (command.PlayerId - 1);
        _startRequested = ReadyMask == 3;
        return CommandResult.Success;
    }

    private void AdvanceWaves()
    {
        AssaultBlocked = false;
        // Survivors keep attacking when the next scheduled wave arrives. Never
        // overwrite a front whose previous quota is still waiting for free cells.
        if (Survival && Phase == DefensePhase.Fighting && PendingSpawns == 0 &&
            Wave < WaveCount && Tick >= ArrivalTick(Wave + 1)) PrepareWave(0);
        if (Phase == DefensePhase.Preparing && ((_waveTick > 0 && Tick >= _waveTick) || _startRequested))
        {
            _startRequested = false;
            ReadyMask = 0;
            Phase = DefensePhase.Fighting;
            if (Survival && Wave == WaveCount) MobilizeSurvivors();
            if (DoomAssault)
                foreach (var site in _doomBuildings) site.NextRelease = site.Pending = 0;
            PendingSpawns = WaveSize;
            int frontCount = Fronts[WaveDirection].Length;
            Array.Fill(_pendingFronts, PendingSpawns / frontCount);
            for (int i = 0; i < PendingSpawns % frontCount; i++) _pendingFronts[i]++;
        }
        if (PendingSpawns == 0) return;
        var fronts = Fronts[WaveDirection];
        var plan = CurrentPlan;
        int share = plan.Size / fronts.Length;
        int extra = plan.Size % fronts.Length;
        for (int i = 0; i < fronts.Length; i++)
        {
            if (_pendingFronts[i] == 0) continue;
            int before = _pendingFronts[i];
            int batch = Survival ? Math.Min(50, before) : before;
            // Give each front a consecutive slice of the wave's roster.
            int quota = share + (i < extra ? 1 : 0);
            int rosterStart = share * i + Math.Min(i, extra);
            SpawnFront(fronts[i], plan, quota, rosterStart, batch, ref _pendingFronts[i]);
            if (before == _pendingFronts[i] || (!Survival && _pendingFronts[i] > 0)) AssaultBlocked = true;
        }
    }

    private void MobilizeSurvivors()
    {
        if (AssaultCount == ZombieCount) return;
        _index.ClearEnhancedListeners();
        foreach (var unit in _units.Values)
        {
            if (!unit.IsZombie || unit.Assailant) continue;
            unit.Assailant = true;
            // Single-player maps only need one destination for all survivors.
            unit.AssaultBaseId = SecondBaseId == 0 ? BaseId : unit.Definition.NeedsWidePath
                ? NearestWideBase(unit.Position) : NearestBase((Vector2I)unit.Position);
            unit.Investigation = unit.InvestigatedPoint = null;
            unit.NextWanderTick = 0;
            // Keep active attacks, vaults and retaliation intact. They resume the march on disengagement.
            if (unit.State is ZombieState.Idle or ZombieState.Wander or ZombieState.Investigate)
                unit.State = ZombieState.Assault;
            MobilizedCount++;
            AssaultCount++;
        }
    }

    private void SpawnFront(Vector2I front, WavePlan plan, int quota, int rosterStart, int batch, ref int count)
    {
        var start = new Vector2I(64, 64) + front * 26;
        int rows = 32, width = 20;
        if (_map.RandomEconomy || Survival)
        {
            var area = _map.RandomEconomy ? _map.BuildArea : _map.BuildArea.Grow(-RandomMapGenerator.Margin);
            var center = area.GetCenter();
            bool horizontal = front.X != 0;
            bool positive = front.X + front.Y > 0;
            int edge = horizontal
                ? (positive ? area.End.X : area.Position.X - 1)
                : (positive ? area.End.Y : area.Position.Y - 1);
            start = horizontal ? new Vector2I(edge, center.Y) : new Vector2I(center.X, edge);
            rows = positive ? _map.Extent - edge : edge + 1;
            width = Survival ? Math.Min(area.Size.X * 3 / 4, Math.Max(40, quota / 8)) : 40;
        }
        else if (_map.BuildingTrial && front == Vector2I.Up)
        {
            // The normal north front starts inside the trial's rear passage.
            var area = BuildingTestMap.DefenseArea;
            start = new Vector2I(area.GetCenter().X, area.Position.Y - 1);
        }
        var across = new Vector2I(-front.Y, front.X);
        // Spread arrivals over several rows. Skip blocked cells and sealed pockets of rock.
        for (int depth = 0; depth < rows; depth++)
        for (int column = 0; column < width; column++)
        {
            int offset = _map.RandomEconomy || Survival ? (column % 2 == 0 ? column / 2 : -(column + 1) / 2) : column - width / 2;
            var cell = start + front * depth + across * offset;
            if (!_map.IsWalkable(cell) || _index.Occupied(cell) || NearestBase(cell) == 0) continue;
            int index = rosterStart + quota - count;
            SpawnZombie((Vector2)cell + Vector2.One / 2, true, plan.TypeAt(index));
            TotalSpawned++;
            PendingSpawns--;
            count--;
            if (--batch == 0) return;
        }
    }

    private void ResolveDefense()
    {
        if (BaseId == 0) return;
        if (BaseHealth <= 0 && SecondBaseHealth <= 0) Phase = DefensePhase.Defeat;
        else if (Survival && Tick >= SurvivalDays * DayTicks) Phase = DefensePhase.Victory;
        else if (Phase == DefensePhase.Fighting && PendingSpawns == 0 && AssaultCount == 0 &&
            _acidShots.Count == 0 && PendingDoomSpawns == 0)
        {
            if (Wave == WaveCount) Phase = DefensePhase.Victory;
            else PrepareWave(EconomyEnabled ? 60 : 15);
        }
    }

    // Siege routes depend only on terrain and the destination. A wall is a combat target,
    // never a reason to rebuild or divert the marching field.
    private FlowField AssaultField(Building hq)
    {
        if (_assaultVersion != _map.TerrainVersion)
        {
            _assaultFields.Clear();
            _assaultVersion = _map.TerrainVersion;
        }
        if (!_assaultFields.TryGetValue(hq.Id, out var field))
        {
            field = _planner.Field((Vector2I)hq.Center, assault: true);
            _assaultFields.Add(hq.Id, field);
        }
        return field;
    }

    private int NearestBase(Vector2I cell)
    {
        int best = 0, cost = int.MaxValue;
        foreach (var hq in _buildings.Values)
        {
            if (!hq.Complete || hq.Definition.Kind != BuildingKind.Headquarters) continue;
            int candidate = AssaultField(hq).CostToGoal(cell);
            if (candidate < cost || (candidate == cost && hq.Id < best))
                (best, cost) = (hq.Id, candidate);
        }
        return best;
    }

    private Vector2 AssaultStep(Unit unit)
    {
        var cell = (Vector2I)unit.Position;
        if (_buildings.TryGetValue(unit.AssaultBaseId, out var hq) && AssaultField(hq).Next(cell) is Vector2I next)
            return (Vector2)next + Vector2.One / 2;

        unit.AssaultBaseId = NearestBase(cell);
        if (!_buildings.TryGetValue(unit.AssaultBaseId, out hq))
        {
            AssaultBlocked = true;
            return unit.Position;
        }
        return (Vector2)AssaultField(hq).Next(cell).Value + Vector2.One / 2;
    }

    private int NearestWideBase(Vector2 from)
    {
        int best = 0, cost = int.MaxValue;
        foreach (var hq in _buildings.Values)
        {
            if (!hq.Complete || hq.Definition.Kind != BuildingKind.Headquarters ||
                !WideTerrain.TryNext(from, new(hq.Center, 0, 0), out _, out int candidate)) continue;
            if (candidate < cost || (candidate == cost && hq.Id < best))
                (best, cost) = (hq.Id, candidate);
        }
        return best;
    }

    private bool TryWideAssault(Unit unit, out Vector2 next)
    {
        var from = unit.Position;
        if (_buildings.TryGetValue(unit.AssaultBaseId, out var hq) &&
            WideTerrain.TryNext(from, new(hq.Center, 0, 0), out next, out _)) return true;

        unit.AssaultBaseId = NearestWideBase(from);
        if (_buildings.TryGetValue(unit.AssaultBaseId, out hq))
            return WideTerrain.TryNext(from, new(hq.Center, 0, 0), out next, out _);
        next = from;
        return false;
    }
}
