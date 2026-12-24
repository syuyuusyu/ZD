using Godot;
using System;
using System.Collections.Generic;

public enum DefensePhase { Sandbox, Preparing, Fighting, Victory, Defeat }
public readonly record struct ReadyCommand(int PlayerId, int Sequence, int Wave) : IWorldCommand;

public sealed partial class UnitWorld
{
    private static readonly int[] WaveSizes = [50, 100, 200, 500, 1000];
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
    public int WaveSize => Wave == 0 ? 0 : WaveSizes[Wave - 1];
    public int SecondsLeft => Phase == DefensePhase.Preparing ? (_waveTick - Tick + TicksPerSecond - 1) / TicksPerSecond : 0;
    public int TotalSpawned { get; private set; }

    // Scenario setup is separate from the empty world used for tools and simulation tests.
    public void StartDefense(bool cooperative = false)
    {
        var origin = new Vector2I(68, 60);
        var second = new Vector2I(60, 60);
        bool Empty(Vector2I cell) =>
            CheckPlacement(1, BuildingKind.Headquarters, cell, out var occupants, out _) == CommandResult.Success && occupants == null;
        if (Tick != 0 || BaseId != 0 || !Empty(origin) || (cooperative && !Empty(second)))
            throw new InvalidOperationException("Defense requires a fresh world with an empty base site.");
        BaseId = AddBase(1, origin);
        if (cooperative) SecondBaseId = AddBase(2, second);
        _points[1] = _points[2] = 800;
        PrepareWave(40);
    }

    private int AddBase(int playerId, Vector2I origin)
    {
        int id = checked(++_lastEntityId);
        var hq = BuildingDefinition.Headquarters;
        _buildings.Add(id, new Building(id, playerId, hq, origin) { ProgressTicks = hq.BuildTicks });
        _map.SetBuilding(origin, hq.Size, id, Tick);
        return id;
    }

    internal void SpawnRoamers()
    {
        Vector2I[] packs = [new(48, 53), new(64, 48), new(81, 70), new(61, 80), new(35, 67), new(97, 45)];
        foreach (var origin in packs)
        for (int i = 0; i < 4; i++)
            SpawnZombie((Vector2)origin + new Vector2(i % 2 + 0.5f, i / 2 + 0.5f));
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
        if (Phase == DefensePhase.Preparing && (Tick >= _waveTick || _startRequested))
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
        var center = new Vector2I(64, 64);
        var across = new Vector2I(-front.Y, front.X);
        // Spread arrivals over several rows. Skip blocked cells and sealed pockets of rock.
        for (int depth = 0; depth < 32; depth++)
        for (int offset = -10; offset < 10; offset++)
        {
            var cell = center + front * (26 + depth) + across * offset;
            if (!_map.IsWalkable(cell) || NearestBase(cell) == 0 || _index.Occupied(cell)) continue;
            SpawnZombie((Vector2)cell + Vector2.One / 2, true);
            TotalSpawned++;
            PendingSpawns--;
            if (--count == 0) return;
        }
    }

    private void ResolveDefense()
    {
        if (BaseId == 0) return;
        if (BaseHealth <= 0 && SecondBaseHealth <= 0) Phase = DefensePhase.Defeat;
        else if (Phase == DefensePhase.Fighting && PendingSpawns == 0 && AssaultCount == 0)
        {
            if (Wave == WaveSizes.Length) Phase = DefensePhase.Victory;
            else PrepareWave(15);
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
}
