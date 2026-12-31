using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;

public partial class HordeTests : Node
{
    private static readonly int[] WaveDays = [13, 23, 33, 43, 50, 57, 64, 71, 78, 91];
    private static readonly int[] MaximumSizes = [50, 100, 200, 400, 600, 900, 1200, 1600, 2000, 10000];

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public override void _Ready() => Callable.From(Run).CallDeferred();

    private void Run()
    {
        try
        {
            TestEarlyStartKeepsDates();
            TestBatchesAndRoster(HordeDifficulty.Maximum);
            TestBatchesAndRoster(HordeDifficulty.Standard);
            TestBatchesAndRoster(HordeDifficulty.Maximum, cooperative: true);
            TestBatchesAndRoster(HordeDifficulty.Standard, cooperative: true);
            TestBlockedFront();
            TestOverlap();
            TestMobilization();
            TestEarlyReinforcements();
            TestSnapshotResume();
            TestVictoryConditions();
            if (OS.GetCmdlineUserArgs().Contains("--benchmark")) MeasureFinalWave();
            if (OS.GetCmdlineUserArgs().Contains("--mobilized"))
            {
                MeasureMobilization(200);
                MeasureMobilization(300);
            }
            GD.Print("ZD_HORDE_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_HORDE_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestEarlyStartKeepsDates()
    {
        var world = new UnitWorld(new TestMap());
        world.StartEconomy();
        Check(world.Difficulty == HordeDifficulty.Maximum && world.WaveCount == 10, "Wrong economy defaults");
        world.RequestWave();
        world.Step();
        Check(world.Phase == DefensePhase.Fighting && world.TotalSpawned > 0,
            "Early start did not open the first wave");
        foreach (var unit in world.Units.Values.Where(unit => unit.Assailant).ToArray()) world.Destroy(unit.Id);
        world.Step();
        int day23 = 22 * Day;
        Check(world.Wave == 2 && world.Phase == DefensePhase.Preparing &&
            world.WaveTicksLeft == day23 - world.Tick, "Early start shifted the next scheduled date");
    }

    private const int Day = UnitWorld.SecondsPerDay * UnitWorld.TicksPerSecond;

    private static void TestBatchesAndRoster(HordeDifficulty difficulty, bool cooperative = false)
    {
        var world = new UnitWorld(new TestMap());
        world.StartEconomy(cooperative, difficulty);
        for (int wave = 1; wave <= WaveDays.Length; wave++)
        {
            int arrival = (WaveDays[wave - 1] - 1) * Day;
            int size = MaximumSizes[wave - 1] / (difficulty == HordeDifficulty.Maximum ? 1 : 2);
            int warning = wave == 10 ? Day : Day / 3;
            Check(world.Wave == wave && world.WaveSize == size && world.Tick + world.WaveTicksLeft == arrival,
                $"Wrong day or size for {difficulty} wave {wave}");
            world.SetHordeTick(arrival - warning - 1);
            Check(!world.WaveWarning, "Premature warning");
            world.Step();
            Check(world.WaveWarning, $"Missing warning for wave {wave}");
            world.SetHordeTick(arrival - 1);
            int before = world.TotalSpawned;
            int fronts = 0, executives = 0, chubbies = 0, vaulters = 0, spitters = 0;
            int[] perFront = new int[4];
            for (int step = 0; step < 100; step++)
            {
                world.Step();
                Check(world.Phase == DefensePhase.Fighting && world.AssaultCount > 0 &&
                    world.AssaultCount <= (wave == 10 ? 200 : cooperative ? 100 : 50),
                    $"Wrong batch at {world.Tick}");
                foreach (var unit in world.Units.Values.Where(u => u.Assailant).ToArray())
                {
                    var cell = (Vector2I)unit.Position;
                    int edge = cell.Y < 8 ? 0 : cell.X >= 120 ? 1 : cell.Y >= 120 ? 2 : cell.X < 8 ? 3 : -1;
                    Check(edge >= 0, "Spawned inside the colony");
                    fronts |= 1 << edge;
                    perFront[edge]++;
                    switch (unit.Definition.Type)
                    {
                        case UnitType.Runner: break;
                        case UnitType.Executive: executives++; break;
                        case UnitType.Chubby: chubbies++; break;
                        case UnitType.Vaulter: vaulters++; break;
                        case UnitType.Spitter: spitters++; break;
                        default: throw new Exception("Unexpected assault unit");
                    }
                    world.Destroy(unit.Id);
                }
                if (world.PendingSpawns == 0) break;
            }
            bool northSouth = wave is 1 or 4 or 5 or 8;
            int expectedFronts = wave == 10 ? 15 : !cooperative ? 1 << world.WaveDirection :
                northSouth ? 0b0101 : 0b1010;
            Check(world.TotalSpawned - before == size && fronts == expectedFronts,
                $"Wrong count or fronts for wave {wave}");
            if (cooperative && wave < 10)
            {
                int first = northSouth ? 0 : 1;
                Check(perFront[first] == (size + 1) / 2 && perFront[first + 2] == size / 2,
                    $"Cooperative wave {wave} did not split its roster evenly");
            }
            if (cooperative && wave == 2 && difficulty == HordeDifficulty.Standard)
                Check(executives == 1, "The standard second wave must preserve its single executive");
            Check((chubbies > 0) == (wave >= 5), $"Wrong heavy infected onset at wave {wave}");
            if (wave == 10)
                Check((executives, chubbies, vaulters, spitters) == (difficulty == HordeDifficulty.Maximum
                    ? (1600, 400, 200, 200) : (400, 100, 100, 100)), "Incorrect final wave composition");
            world.Step();
        }
        Check(world.Phase == DefensePhase.Victory && world.Tick < 100 * Day, "Clearing the final wave did not win");
    }

    private static void TestBlockedFront()
    {
        var world = new UnitWorld(new TestMap());
        world.StartEconomy();
        // Occupy the north strip just before the due tick, leaving one slot.
        for (int y = 0; y < 8; y++)
        for (int x = 44; x < 84; x++)
            if (x != 64 || y != 7) world.Spawn(1, new Vector2(x + 0.5f, y + 0.5f));
        world.RequestWave();
        world.Step();
        Check(world.PendingSpawns == 49 && world.TotalSpawned == 1, "Lost quota on a crowded front");
        foreach (var unit in world.Units.Values.Where(u => u.Position.Y < 9).ToArray()) world.Destroy(unit.Id);
        world.Step();
        Check(world.PendingSpawns == 0 && world.TotalSpawned == 50 && world.AssaultCount == 49,
            "Opening the strip did not resume the remaining quota");
    }

    private static void TestOverlap()
    {
        var world = new UnitWorld(new TestMap());
        world.StartEconomy();
        world.SetHordeTick(12 * Day - 1);
        world.Step();
        world.SetHordeTick(22 * Day - 1);
        world.Step();
        Check(world.Wave == 2 && world.AssaultCount == 100 && world.PendingSpawns == 50,
            "Surviving attackers delayed or replaced the next wave");
    }

    private static void TestMobilization()
    {
        var world = new UnitWorld(new TestMap());
        world.StartEconomy();
        var walker = world.SpawnZombie(new(20.5f, 65.5f), type: UnitType.Walker);
        var runner = world.SpawnZombie(new(21.5f, 66.5f));
        var previous = world.SpawnZombie(new(40.5f, 64.5f), assault: true);
        world.PrepareFinalForTest();
        world.SetHordeTick(90 * Day - 2);
        world.Step();
        Check(!walker.Assailant && !runner.Assailant && world.AssaultCount == 1, "Mobilized during warning");
        walker.State = ZombieState.Investigate;
        walker.Investigation = new Vector2(10.5f, 65.5f);
        walker.NextAttackTick = world.Tick + 50;
        walker.HealthHundredths -= 123;
        int health = walker.HealthHundredths;
        var start = walker.Position;
        world.Step();
        Check(walker.Assailant && runner.Assailant && previous.Assailant && world.AssaultCount == 203 &&
            world.MobilizedCount == 2 && world.TotalSpawned == 200 && walker.HealthHundredths == health,
            "Final wave did not mobilize all survivors exactly once");
        Check(walker.State == ZombieState.Assault && walker.Investigation == null && walker.AssaultBaseId == world.BaseId &&
            walker.NextAttackTick == world.Tick + 49 && walker.Position.X > start.X, "Investigation overrode the march");
        world.EmitNoise(-1, start + Vector2.Left * 2, 6);
        world.Step();
        Check(walker.Investigation == null && world.AssaultCount == 403, "Noise or duplicate mobilization");
    }

    private static void TestEarlyReinforcements()
    {
        var town = new UnitWorld(new TestMap(RandomMapGenerator.GenerateEconomy(731, 128)));
        town.StartEconomy();
        int before = town.ZombieCount;
        town.EmitNoise(-1, town.DoomBuildings[0].Center, 96);
        town.Step();
        var survivors = town.Units.Values.Where(u => u.IsZombie).ToArray();
        Check(survivors.Length > before && survivors.All(u => !u.Assailant), "No early town release");
        town.PrepareFinalForTest();
        town.RequestWave();
        town.Step();
        Check(town.MobilizedCount == survivors.Length && survivors.All(u => u.Assailant &&
            u.AssaultBaseId == town.BaseId), "Town streets or early releases missed mobilization");

        var map = new TestMap();
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy();
        world.Submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tent, new(10, 10)));
        world.Step();
        var tent = world.Buildings[map.BuildingAt(new(10, 10))];
        while (!tent.Complete) world.Step();
        var source = world.SpawnZombie(new(9.75f, 10.5f), type: UnitType.Chubby);
        for (int i = 0; i < 60 && !tent.Infected; i++) world.Step();
        Check(tent.Infected && world.ZombieCount == 2, "No infection before the final wave");
        var infected = world.Units.Values.Single(u => u.IsZombie && u != source);
        world.PrepareFinalForTest();
        world.RequestWave();
        world.Step();
        Check(world.MobilizedCount == 2 && source.Assailant && infected.Assailant &&
            infected.AssaultBaseId == world.BaseId, "Infection spawn missed mobilization");
    }

    private static void TestSnapshotResume()
    {
        var map = new TestMap();
        var source = new UnitWorld(map);
        source.StartEconomy(cooperative: true, difficulty: HordeDifficulty.Maximum);
        source.Submit(new ReadyCommand(1, 1, 1));
        source.Submit(new ReadyCommand(2, 1, 1));
        source.Step();
        foreach (var unit in source.Units.Values.Where(unit => unit.Assailant).ToArray()) source.Destroy(unit.Id);
        source.Step();
        Check(source.Wave == 2 && source.Phase == DefensePhase.Preparing, "Could not enter the second wave preparation");
        // Fill only passable cells on the east strip. The west front must still enter.
        for (int x = 120; x < 128; x++)
        for (int y = 44; y < 84; y++)
            if (map.IsWalkable(new Vector2I(x, y))) source.Spawn(1, new Vector2(x + 0.5f, y + 0.5f));
        source.Submit(new ReadyCommand(1, 2, 2));
        source.Submit(new ReadyCommand(2, 2, 2));
        source.Step();
        Check(source.AssaultBlocked && source.PendingSpawns == 50 && source.TotalSpawned == 100 &&
            source.Units.Values.Any(unit => unit.Assailant && unit.Position.X < 8),
            "Blocked east quota was lost or the west front failed to spawn");
        var replica = new UnitWorld(new TestMap());
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true)) source.WriteSnapshot(writer);
        bytes.Position = 0;
        using (var reader = new BinaryReader(bytes, System.Text.Encoding.UTF8, true)) replica.ReadSnapshot(reader);
        Check(replica.Difficulty == source.Difficulty && replica.WaveCount == source.WaveCount &&
            replica.PendingSpawns == source.PendingSpawns && replica.TotalSpawned == source.TotalSpawned &&
            replica.WaveDirection == source.WaveDirection,
            "Snapshot lost cooperative horde direction or blocked quota");
        foreach (var unit in source.Units.Values.Where(unit => unit.OwnerId == 1 &&
                     !unit.IsZombie && unit.Position.X > 119).ToArray())
        {
            source.Destroy(unit.Id);
            replica.Destroy(unit.Id);
        }
        for (int i = 0; i < 10; i++)
        {
            source.Step();
            replica.Step();
        }
        Check(source.TotalSpawned == replica.TotalSpawned && source.PendingSpawns == replica.PendingSpawns &&
            source.AssaultCount == replica.AssaultCount && source.WaveDirection == replica.WaveDirection,
            "Opening one cooperative front changed snapshot continuation");
        Check(source.PendingSpawns == 0 && source.TotalSpawned == 150 && source.AssaultCount == 100,
            "Reopened cooperative front did not complete its independent quota");
    }

    private static void MeasureFinalWave()
    {
        // Isolate the outer wave from wild packs and town reinforcements.
        var layout = RandomMapGenerator.GenerateEconomy(731);
        var map = new TestMap(new MapLayout(layout.Seed, layout.CopyCells(), layout.Sites, buildMargin: layout.BuildMargin));
        var world = new UnitWorld(map);
        world.StartEconomy();
        world.EnableFog();
        for (int wave = 1; wave < 10; wave++)
        {
            world.RequestWave();
            do
            {
                world.Step();
                foreach (var unit in world.Units.Values.Where(u => u.Assailant).ToArray()) world.Destroy(unit.Id);
            } while (world.PendingSpawns > 0);
            world.Step();
        }
        var times = new double[400];
        int gen0 = GC.CollectionCount(0);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        world.RequestWave();
        for (int i = 0; i < times.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            world.Step();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        Array.Sort(times);
        GD.Print($"ZD_HORDE_PERF steps={times.Length} alive={world.AssaultCount} pending={world.PendingSpawns} " +
            $"p95Ms={times[379]:F3} maxMs={times[^1]:F3} bytes={allocated} gen0={GC.CollectionCount(0) - gen0}");
        Check(world.AssaultCount == 10000 && world.PendingSpawns == 0 && world.BaseHealth > 0, "Lost arrivals in the border strip");
    }

    private static void MeasureMobilization(int size)
    {
        var world = new UnitWorld(new TestMap(RandomMapGenerator.GenerateEconomy(731, size)));
        world.StartEconomy();
        world.EnableFog();
        int ambient = world.ZombieCount;
        world.PrepareFinalForTest();
        world.SetHordeTick(90 * Day - 1);
        var times = new double[200];
        int gen0 = GC.CollectionCount(0);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < times.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            world.Step();
            times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (i == 0)
            {
                Check(world.MobilizedCount == ambient && world.AssaultCount == world.ZombieCount,
                    "Final wave skipped ambient zombies");
                foreach (var unit in world.Units.Values)
                    Check(!unit.IsZombie || unit.Assailant && unit.AssaultBaseId == world.BaseId,
                        "Survivor missing headquarters target");
            }
        }
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        double first = times[0];
        Array.Sort(times);
        GD.Print($"ZD_MOBILIZED_PERF size={size} steps={times.Length} ambient={ambient} alive={world.AssaultCount} " +
            $"pending={world.PendingSpawns} firstMs={first:F3} p95Ms={times[189]:F3} maxMs={times[^1]:F3} " +
            $"bytes={allocated} gen0={GC.CollectionCount(0) - gen0}");
        Check(!world.MatchFinished, "Match ended during mobilization measurement");
    }

    private static void TestVictoryConditions()
    {
        var survived = new UnitWorld(new TestMap());
        survived.StartEconomy();
        survived.SetHordeTick(100 * Day - 2);
        survived.Step();
        Check(!survived.MatchFinished && survived.AssaultCount > 0, "Ended before the last step of day 100");
        survived.Step();
        Check(survived.Phase == DefensePhase.Victory, "Surviving until day 100 did not win");

        var breached = new UnitWorld(new TestMap());
        breached.StartEconomy(cooperative: true);
        breached.SetHordeTick(100 * Day - 1);
        breached.Buildings[breached.BaseId].Health = 0;
        breached.Buildings[breached.SecondBaseId].Health = 0;
        breached.Step();
        Check(breached.Phase == DefensePhase.Defeat, "Base loss did not take priority over the day-100 win");
    }
}

public sealed partial class UnitWorld
{
    internal void SetHordeTick(int tick) => Tick = tick;

    internal void PrepareFinalForTest()
    {
        Wave = WaveCount - 1;
        PrepareWave(0);
    }
}
