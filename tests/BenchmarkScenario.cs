using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Identical initial conditions and command schedule for the headless and rendered replays.
internal sealed class BenchmarkScenario
{
    public static readonly string[] Cases =
    [
        "idle", "roam", "march1000", "march5000", "march10000", "march20000", "march30000",
        "multi", "passage", "terrain", "orders", "towers", "noise1", "noise8", "noise32", "deaths"
    ];

    public readonly TestMap Map = new();
    public readonly UnitWorld World;
    public readonly string Name;
    private readonly int _sources;
    private readonly Vector2I _gate = new(70, 68);
    public int FirstCrossing { get; private set; }
    public int Crossed { get; private set; }
    public int Deaths { get; private set; }
    public int Shots { get; private set; }
    public int Investigating { get; private set; }
    public int Changes { get; private set; }
    public int Population { get; }
    private readonly HashSet<int> _passed = new();
    private readonly WeakReference<Unit>[] _victims;

    public BenchmarkScenario(string name)
    {
        Name = name;
        World = new UnitWorld(Map);
        if (name == "towers") BenchmarkBattle.Towers(World, Map);
        else if (name == "deaths")
        {
            BenchmarkBattle.Deaths(World, Map);
            _victims = World.Units.Values.Where(u => u.IsZombie).Select(u => new WeakReference<Unit>(u)).ToArray();
        }
        else if (name.StartsWith("noise"))
        {
            _sources = int.Parse(name[5..]);
            BenchmarkBattle.Noise(World, Map, _sources);
        }
        else if (name == "orders")
        {
            for (int i = 0; i < 1000; i++)
                World.Spawn(1, new Vector2(4 + i % 40 * 0.8f, 55 + i / 40 * 0.8f));
            int[] ids = World.Units.Keys.ToArray();
            for (int i = 0; i < 4; i++)
                World.Enqueue(new MoveCommand(1, i + 1, ids[(250 * i)..(250 * (i + 1))], new Vector2(100, 40 + i * 12)));
        }
        else
        {
            bool assault = name is not ("idle" or "roam");
            if (assault)
            {
                Vector2I[] bases = name switch
                {
                    "multi" => [new(20, 15), new(100, 15), new(20, 108), new(100, 108)],
                    "passage" => [new(45, 30)],
                    _ => [new(68, 60)]
                };
                for (int i = 0; i < bases.Length; i++)
                    World.Enqueue(new BuildCommand(1, i + 1, BuildAction.Place, BuildingKind.Headquarters, bases[i]));
                for (int i = 0; i < BuildingDefinition.Headquarters.BuildTicks; i++) World.Step();
                if (World.Buildings.Count != bases.Length) throw new Exception("Missing benchmark HQ");
            }
            bool heavy = name == "heavy10000";
            bool front = heavy || name.StartsWith("front");
            if (heavy) World.SpawnSingleDefenders(true);
            else if (front)
                for (int i = 0; i < 100; i++)
                    World.Spawn(1, new Vector2(60.1f + i % 10 * 0.76f, 60.1f + i / 10 * 0.76f),
                        UnitWorld.DefenderInRow(i / 10));
            int count = name.StartsWith("march") || front ? int.Parse(name[5..]) :
                name is "passage" or "terrain" ? 5000 : 10000;
            var random = new Random(602);
            for (int i = 0; i < count; i++)
            {
                Vector2 p;
                do
                {
                    p = new Vector2(random.NextSingle() * (name == "passage" ? 18 : TestMap.Size),
                        random.NextSingle() * TestMap.Size);
                } while (!Map.IsWalkable((Vector2I)p) || (Vector2I)p == _gate ||
                    (front && p.DistanceSquaredTo(new Vector2(70, 62)) < 19 * 19) ||
                    (p.X >= 92 && p.X < 103 && p.Y >= 90 && p.Y < 101));
                var unit = World.SpawnZombie(p, assault, front ? UnitWorld.FinalWaveType(i) : UnitType.Runner);
                if (name == "idle")
                {
                    unit.Approach = p;
                    unit.NextWanderTick = int.MaxValue;
                }
            }
            // Spawning primes the base fields. Force one real cold rebuild inside the sample.
            if (assault) World.ResetBenchmarkFields();
        }
        Population = World.Units.Count;
        Map.Changed += _ => Changes++;
    }

    public void BeforeStep(int i)
    {
        if (_sources != 0 && i % 5 == 0) BenchmarkBattle.Emit(World, _sources);
        if (Name is "terrain" or "orders" && i % 5 == 2)
            World.EnqueueEdit(_gate, Map[_gate] == Terrain.Rock ? TerrainEdit.Dig : TerrainEdit.PlaceRock);
    }

    public void Observe(int i)
    {
        if (Name == "deaths" && i == 0 && World.ZombieCount != 0) throw new Exception("Deaths not simultaneous");
        foreach (var e in World.Events)
        {
            if (e.Kind == CombatEventKind.Death) Deaths++;
            if (e.Kind == CombatEventKind.Shot) Shots++;
        }
        if (Name == "passage")
        {
            foreach (var u in World.Units.Values)
                if ((Vector2I)u.Position == new Vector2I(30, 32) && _passed.Add(u.Id))
                {
                    if (FirstCrossing == 0) FirstCrossing = i + 1;
                    Crossed++;
                }
        }
        if (_sources != 0 && i == 0)
            Investigating = World.Units.Values.Count(u => u.State == ZombieState.Investigate);
    }

    public string Verify(int ticks)
    {
        if (Name == "deaths" && (Deaths != 1000 || World.ZombieCount != 0 ||
            World.QueryRadius(new Vector2(64, 64), 100).Any(u => u.IsZombie)))
            throw new Exception("Death or spatial cleanup mismatch");
        if (_victims != null)
        {
            // Deliberately outside the measured interval. Keep the world alive during collection.
            GC.Collect();
            int retained = _victims.Count(w => w.TryGetTarget(out _));
            if (retained != 0) throw new Exception($"Retained {retained} dead units");
        }
        if ((Name.StartsWith("front") || Name == "heavy10000") &&
            (World.Buildings.Count == 0 || (ticks >= 120 && Shots == 0)))
            throw new Exception("Sustained march lost its target or did not reach the defenders");
        if (Name == "towers" && Shots < 100)
            throw new Exception("Tower fixture failed");
        if (_sources != 0 && Investigating == 0) throw new Exception("No listeners");
        if (Name is "terrain" or "orders" && Changes < ticks / 5) throw new Exception("Edits blocked");
        if (Name == "passage" && ticks >= 400 && Crossed == 0) throw new Exception("No passage throughput");
        // Stable across processes, independent of timing or render mode.
        ulong hash = 14695981039346656037;
        void Mix(int n) => hash = unchecked((hash ^ (uint)n) * 1099511628211);
        Mix(Map.Version);
        Mix(Shots);
        Mix(Deaths);
        foreach (var u in World.Units.Values)
        {
            if (!Map.IsWalkable((Vector2I)u.Position)) throw new Exception("Unit inside obstacle");
            Mix(u.Id); Mix(u.Definition.Id); Mix(u.HealthHundredths); Mix(u.TargetId); Mix((int)u.State);
            if (Name == "heavy10000")
            {
                Mix(u.Experience); Mix(u.NextAttackTick); Mix(u.MeleeMode ? 1 : 0);
                Mix(u.BurnUntilTick); Mix(u.NextBurnTick); Mix(u.BurnSourceId); Mix(u.RegenAtTick);
            }
            Mix(BitConverter.SingleToInt32Bits(u.Position.X)); Mix(BitConverter.SingleToInt32Bits(u.Position.Y));
        }
        foreach (var b in World.Buildings.Values) { Mix(b.Id); Mix(b.Health); }
        return hash.ToString("x16");
    }
}
