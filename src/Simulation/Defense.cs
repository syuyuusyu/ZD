using Godot;
using System;
using System.Collections.Generic;

public enum DefensePhase { Sandbox, Preparing, Fighting, Victory, Defeat }
public readonly record struct ReadyCommand(int PlayerId, int Sequence, int Wave) : IWorldCommand;

public sealed partial class UnitWorld
{
    // Each front is made of complete 50-unit groups. Interleave the types across
    // rows so every front gets the same mix, even when a blocked front resumes.
    private readonly record struct WavePlan(int Size, int Executives, int Chubbies)
    {
        public UnitType TypeAt(int index)
        {
            // 17 and 50 are coprime, so every slot occurs exactly once per group.
            int slot = index * 17 % 50;
            if (slot < Executives) return UnitType.Executive;
            if (slot < Executives + Chubbies) return UnitType.Chubby;
            return UnitType.Runner;
        }
    }

    private static readonly WavePlan[] Waves =
    [
        new(50, 0, 0), new(100, 5, 0), new(200, 5, 1),
        new(500, 6, 1), new(1000, 8, 1)
    ];
    private static readonly Vector2I[][] Fronts =
    [
        [Vector2I.Up], [Vector2I.Right], [Vector2I.Down],
        [Vector2I.Up, Vector2I.Down],
        [Vector2I.Up, Vector2I.Right, Vector2I.Down, Vector2I.Left]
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
    public int WaveSize => Wave == 0 ? 0 : Waves[Wave - 1].Size;
    public int SecondsLeft => Phase == DefensePhase.Preparing && _waveTick > 0
        ? (_waveTick - Tick + TicksPerSecond - 1) / TicksPerSecond : 0;
    public int TotalSpawned { get; private set; }

    // Scenario setup is separate from the empty world used for tools and simulation tests.
    public void StartDefense(bool cooperative = false)
    {
        var origin = new Vector2I(68, 60);
        var second = new Vector2I(60, 60);
        bool Empty(Vector2I cell) =>
            CheckPlacement(1, BuildingKind.Headquarters, cell, out var occupants, out _, out _) == CommandResult.Success && occupants == null;
        if (Tick != 0 || BaseId != 0 || !Empty(origin) || (cooperative && !Empty(second)))
            throw new InvalidOperationException("Defense requires a fresh world with an empty base site.");
        BaseId = AddBase(1, origin);
        if (cooperative) SecondBaseId = AddBase(2, second);
        _points[1] = _points[2] = 800;
        PrepareWave(40);
        if (EconomyEnabled) _waveTick = 0; // Both players can finish their opening before wave one.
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
        _waveTick = Tick + seconds * TicksPerSecond;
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
        if (Phase == DefensePhase.Preparing && ((_waveTick > 0 && Tick >= _waveTick) || _startRequested))
        {
            _startRequested = false;
            ReadyMask = 0;
            Phase = DefensePhase.Fighting;
            PendingSpawns = WaveSize;
            Array.Fill(_pendingFronts, WaveSize / Fronts[Wave - 1].Length);
        }
        if (PendingSpawns == 0) return;
        var fronts = Fronts[Wave - 1];
        for (int i = 0; i < fronts.Length; i++)
            if (_pendingFronts[i] > 0) SpawnFront(fronts[i], ref _pendingFronts[i]);
        AssaultBlocked = PendingSpawns > 0;
    }

    private void SpawnFront(Vector2I front, ref int count)
    {
        var start = new Vector2I(64, 64) + front * 26;
        if (_map.BuildingTrial && front == Vector2I.Up)
        {
            // The normal north front starts inside the trial's rear passage.
            var area = BuildingTestMap.DefenseArea;
            start = new Vector2I(area.GetCenter().X, area.Position.Y - 1);
        }
        var across = new Vector2I(-front.Y, front.X);
        // Spread arrivals over several rows. Skip blocked cells and sealed pockets of rock.
        for (int depth = 0; depth < 32; depth++)
        for (int offset = -10; offset < 10; offset++)
        {
            var cell = start + front * depth + across * offset;
            if (!_map.IsWalkable(cell) || NearestBase(cell) == 0 || _index.Occupied(cell)) continue;
            int index = WaveSize / Fronts[Wave - 1].Length - count;
            SpawnZombie((Vector2)cell + Vector2.One / 2, true, Waves[Wave - 1].TypeAt(index));
            TotalSpawned++;
            PendingSpawns--;
            if (--count == 0) return;
        }
    }

    private void ResolveDefense()
    {
        if (BaseId == 0) return;
        if (BaseHealth <= 0 && SecondBaseHealth <= 0) Phase = DefensePhase.Defeat;
        else if (Phase == DefensePhase.Fighting && PendingSpawns == 0 && AssaultCount == 0 && _acidShots.Count == 0)
        {
            if (Wave == Waves.Length) Phase = DefensePhase.Victory;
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
        if (!_buildings.TryGetValue(unit.AssaultBaseId, out var hq) || !AssaultField(hq).Reachable(cell))
        {
            unit.AssaultBaseId = NearestBase(cell);
            if (!_buildings.TryGetValue(unit.AssaultBaseId, out hq))
            {
                AssaultBlocked = true;
                return unit.Position;
            }
        }
        var next = AssaultField(hq).Next(cell).Value;
        return (Vector2)next + Vector2.One / 2;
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
