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
        "multi", "passage", "terrain", "orders", "towers", "noise1", "noise8", "noise32", "deaths", "hearing10000"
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
    public int AcidLaunches { get; private set; }
    public int AcidImpacts { get; private set; }
    public int GiantSwings { get; private set; }
    public int BehemothSwings { get; private set; }
    public int SecondaryHits { get; private set; }
    public int Investigating { get; private set; }
    public int DistantListeners { get; private set; }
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
        else if (name.StartsWith("noise") || name == "hearing10000")
        {
            bool mixed = name == "hearing10000";
            _sources = mixed ? 8 : int.Parse(name[5..]);
            BenchmarkBattle.Noise(World, Map, _sources, mixed);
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
            bool vault = name is "vault10000" or "venom10000";
            bool walls = vault || name == "sweep10000";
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
                if (walls)
                    for (int i = 0; i < 48; i++)
                        World.Enqueue(new BuildCommand(1, i + 2, BuildAction.Place, BuildingKind.Wall,
                            new Vector2I(60 + i % 24, 71 + i / 24)));
                for (int i = 0; i < BuildingDefinition.Headquarters.BuildTicks; i++) World.Step();
                if (World.Buildings.Count != bases.Length + (walls ? 48 : 0)) throw new Exception("Missing benchmark buildings");
            }
            bool heavy = name == "heavy10000";
            bool front = heavy || walls || name.StartsWith("front");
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
                var type = front ? UnitWorld.FinalWaveType(i) : UnitType.Runner;
                if (vault && i % 10 == 0) type = UnitType.Vaulter;
                if (name == "venom10000" && i % 10 == 1) type = UnitType.Spitter;
                if (name == "sweep10000")
                {
                    if (i % 100 == 0) type = UnitType.Giant;
                    if (i % 100 == 1) type = UnitType.Behemoth;
                }
                Vector2 p;
                do
                {
                    p = new Vector2(random.NextSingle() * (name == "passage" ? 18 : TestMap.Size),
                        random.NextSingle() * TestMap.Size);
                } while (!Map.IsWalkable((Vector2I)p) || (Vector2I)p == _gate ||
                    (type == UnitType.Giant && !World.CanStandWide(p)) ||
                    (front && p.DistanceSquaredTo(new Vector2(70, 62)) < 19 * 19) ||
                    (p.X >= 92 && p.X < 103 && p.Y >= 90 && p.Y < 101));
                var unit = World.SpawnZombie(p, assault, type);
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
        int sweeper = 0, primary = 0;
        foreach (var e in World.Events)
        {
            if (e.Kind == CombatEventKind.Death) Deaths++;
            if (e.Kind == CombatEventKind.Shot) Shots++;
            if (e.Kind == CombatEventKind.AcidLaunch) AcidLaunches++;
            if (e.Kind == CombatEventKind.AcidImpact) AcidImpacts++;
            if (e.Kind == CombatEventKind.Sweep)
            {
                if (e.Amount == (int)UnitType.Giant) GiantSwings++;
                if (e.Amount == (int)UnitType.Behemoth) BehemothSwings++;
                sweeper = e.SourceId;
                primary = e.TargetId;
            }
            if (sweeper != 0 && e.Kind == CombatEventKind.Damage && e.SourceId == sweeper && e.TargetId != primary)
                SecondaryHits++;
        }
        if (Name is "vault10000" or "venom10000")
        {
            foreach (var u in World.Units.Values)
                if (u.Definition.Type == UnitType.Vaulter && u.Position.DistanceSquaredTo(u.PreviousPosition) > 1)
                {
                    if (FirstCrossing == 0) FirstCrossing = i + 1;
                    Crossed++;
                }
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
        if (Name == "hearing10000" && i == 0)
        {
            foreach (var unit in World.Units.Values)
            {
                if (unit.Investigation is not Vector2 sound) continue;
                float distance = unit.Position.DistanceTo(sound);
                if (distance > BenchmarkBattle.NoiseRadius * unit.Definition.HearingMultiplier)
                    throw new Exception("Listener beyond hearing range");
                if (distance > BenchmarkBattle.NoiseRadius) DistantListeners++;
            }
            if (DistantListeners == 0) throw new Exception("No extended-range listener");
        }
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
        if (Name is "vault10000" or "venom10000" && ticks >= 240 && (Crossed == 0 || Shots == 0))
            throw new Exception("Mixed horde did not vault or engage defenders");
        if (Name == "venom10000" && (AcidLaunches != AcidImpacts + World.AcidShots.Count ||
            (ticks >= 240 && AcidImpacts == 0)))
            throw new Exception("Acid flight/impact count mismatch");
        // Stable across processes, independent of timing or render mode.
        ulong hash = 14695981039346656037;
        void Mix(int n) => hash = unchecked((hash ^ (uint)n) * 1099511628211);
        Mix(Map.Version);
        Mix(Shots);
        Mix(Deaths);
        if (Name == "sweep10000")
        {
            if (ticks >= 240 && (GiantSwings == 0 || BehemothSwings == 0 || SecondaryHits == 0))
                throw new Exception("Mixed horde did not produce both sweeps and secondary damage");
            Mix(GiantSwings); Mix(BehemothSwings); Mix(SecondaryHits);
        }
        if (Name == "venom10000")
        {
            Mix(AcidLaunches); Mix(AcidImpacts);
            foreach (var shot in World.AcidShots)
            {
                Mix(shot.SourceId); Mix(shot.ImpactTick);
                Mix(BitConverter.SingleToInt32Bits(shot.From.X)); Mix(BitConverter.SingleToInt32Bits(shot.From.Y));
                Mix(BitConverter.SingleToInt32Bits(shot.To.X)); Mix(BitConverter.SingleToInt32Bits(shot.To.Y));
            }
        }
        foreach (var u in World.Units.Values)
        {
            if (!Map.IsWalkable((Vector2I)u.Position)) throw new Exception("Unit inside obstacle");
            if (u.Definition.NeedsWidePath && !World.CanStandWide(u.Position))
                throw new Exception("Giant overlaps obstacle");
            Mix(u.Id); Mix(u.Definition.Id); Mix(u.HealthHundredths); Mix(u.TargetId); Mix((int)u.State);
            if (Name == "hearing10000" && u.Investigation is Vector2 sound)
            {
                Mix(BitConverter.SingleToInt32Bits(sound.X)); Mix(BitConverter.SingleToInt32Bits(sound.Y));
            }
            if (u.AggroSourceId != 0)
            {
                Mix(u.AggroSourceId); Mix(u.AggroUntilTick);
            }
            if (u.Definition.Type == UnitType.Spitter) Mix(u.NextAttackTick);
            if (u.Definition.Type == UnitType.Vaulter)
            {
                Mix(u.NextAttackTick); Mix(u.VaultEndTick); Mix(u.VaultDirection.X); Mix(u.VaultDirection.Y);
                Mix(u.VaultLanding.X); Mix(u.VaultLanding.Y);
            }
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
