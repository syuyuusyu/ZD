using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// The reference world receives the original commands. Its peer sees only the encoded inputs.
// In verify mode there is no reference world or player script. Digests are read only by the test.
public partial class ReplayTests : Node
{
    private static readonly string[] Cases = ["fort", "traps", "coop", "aggro", "orders", "roam", "horde", "abilities", "vault", "acid", "hearing", "sweep", "grid", "economy", "farm", "warehouse", "market", "bank", "industry", "match"];

    public override void _Ready()
    {
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            string mode = args.Length == 0 ? "pair" : args[0];
            if (args.Length != 0 && (args.Length != 2 || mode is not ("record" or "verify")))
                throw new ArgumentException("Expected no arguments, or record|verify DIRECTORY");
            GD.Print($"M75_ENV mode={mode} godot={Engine.GetVersionInfo()["string"]} arch={RuntimeInformation.ProcessArchitecture} runtime={System.Environment.Version}");
            NegativeControl();
            foreach (string name in Cases) Run(name, mode, args.Length == 0 ? null : args[1]);
            GD.Print($"ZD_REPLAY_OK mode={mode} cases={Cases.Length}");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr("ZD_REPLAY_FAILED ", e);
            GetTree().Quit(1);
        }
    }

    private sealed class Simulation
    {
        public readonly TestMap Map = new();
        public readonly UnitWorld World;
        private readonly MemoryStream _state = new();
        private readonly BinaryWriter _writer;
        private readonly List<byte> _results = new();
        public double StepMs { get; private set; }

        public Simulation(string name)
        {
            World = name == "match" ? ReplayMatch.Create(Map) : ReplayScenarios.Create(name, Map);
            World.Resolved += (_, result) => _results.Add((byte)result);
            World.EditResolved += (_, success) => _results.Add(success ? (byte)255 : (byte)254);
            _writer = new BinaryWriter(_state);
        }

        public void Step()
        {
            _results.Clear();
            long start = Stopwatch.GetTimestamp();
            World.Step();
            StepMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }

        public ReadOnlySpan<byte> State()
        {
            _state.SetLength(0);
            Map.WriteTerrain(_writer, null);
            World.WriteSnapshot(_writer);
            // Check derived counters and actual grid occupancy as well as the building records.
            _writer.Write(World.ZombieCount);
            _writer.Write(World.AssaultCount);
            // Queued group members may already have reserved slots for a later leg.
            foreach (var unit in World.Units.Values.Where(u => !u.IsZombie).OrderBy(u => u.Id))
            foreach (var order in unit.Orders)
            {
                bool assigned = order.Formation.TryGetValue(unit.Id, out var assignment);
                _writer.Write(assigned);
                if (!assigned) continue;
                _writer.Write(assignment.Center.X);
                _writer.Write(assignment.Center.Y);
                _writer.Write(assignment.Slot.X);
                _writer.Write(assignment.Slot.Y);
            }
            for (int y = 0; y < TestMap.Size; y++)
            for (int x = 0; x < TestMap.Size; x++)
            {
                int id = Map.BuildingAt(new Vector2I(x, y));
                if (id == 0) continue;
                _writer.Write(y * TestMap.Size + x);
                _writer.Write(id);
            }
            _writer.Write(-1);
            foreach (byte result in _results) _writer.Write(result);
            return _state.GetBuffer().AsSpan(0, (int)_state.Length);
        }
    }

    private static void Compare(string name, Simulation source, ReadOnlySpan<byte> actual)
    {
        var expected = source.State();
        if (expected.SequenceEqual(actual)) return;
        int offset = 0;
        while (offset < Math.Min(expected.Length, actual.Length) && expected[offset] == actual[offset]) offset++;
        throw new InvalidDataException($"{name} first divergence tick={source.World.Tick} byte={offset} expected={Convert.ToHexString(SHA256.HashData(expected))} actual={Convert.ToHexString(SHA256.HashData(actual))}");
    }

    private static void NegativeControl()
    {
        // Reverse two competing builds. Both clients see the same inputs, but order matters.
        var a = new Simulation("match");
        var b = new Simulation("match");
        var first = new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(82, 82));
        var second = first with { PlayerId = 2 };
        for (int tick = 1; tick <= 3; tick++)
        {
            if (tick == 3)
            {
                a.World.Submit(first);
                a.World.Submit(second);
                b.World.Submit(second);
                b.World.Submit(first);
            }
            a.Step();
            b.Step();
            try { Compare("reordered", a, b.State()); }
            catch (InvalidDataException) when (tick == 3 && a.World.Points(1) == 795 && b.World.Points(2) == 795)
            {
                GD.Print("M75_NEGATIVE_OK first_divergence=3");
                return;
            }
        }
        throw new Exception("Reordered build conflict went undetected");
    }

    private static void Run(string name, string mode, string directory)
    {
        bool verify = mode == "verify";
        string path = Path.Combine(directory ?? "", name);
        using var output = mode == "record" ? new StreamWriter(path + ".sha256") : null;
        using var expected = verify ? new StreamReader(path + ".sha256") : null;
        var log = new ReplayInputs(verify ? File.ReadAllBytes(path + ".inputs") : null);
        var source = verify ? null : new Simulation(name);
        var replica = new Simulation(name);
        var driver = name == "match" && !verify ? new ReplayMatch() : null;
        var world = replica.World;
        int limit = name == "match" ? 20000 : ReplayScenarios.Duration(name);
        string hash;
        for (int tick = 0; ; tick++)
        {
            if (tick > 0)
            {
                if (source != null) log.Record(name, source.World, driver);
                log.Apply(world);
                source?.Step();
                replica.Step();
            }
            if (world.Tick != tick) throw new Exception($"{name} did not advance at tick={tick}");
            var state = replica.State();
            if (source != null) Compare(name, source, state);
            hash = Convert.ToHexString(SHA256.HashData(state));
            output?.WriteLine(hash);
            if (verify)
            {
                string wanted = expected.ReadLine();
                if (wanted != hash)
                    throw new InvalidDataException($"{name} first divergence tick={tick} expected={wanted} actual={hash}");
            }
            if (name != "match" && tick > 0) ReplayScenarios.Observe(name, world);
            if (tick == limit || world.MatchFinished) break;
        }
        if (verify && expected.ReadLine() != null) throw new InvalidDataException($"{name} timeline ended early");
        log.CheckConsumed();
        if (name == "match") ReplayMatch.Check(world);
        else ReplayScenarios.Check(name, world, replica.Map);
        if (mode == "record") log.Save(path + ".inputs");
        GD.Print($"M75 case={name} ticks={world.Tick} inputs={log.Count} bytes={log.Length} totalStepMs={replica.StepMs:F2} avgStepMs={replica.StepMs/world.Tick:F3} zombies={world.ZombieCount} phase={world.Phase} hp={world.BaseHealth}/{world.SecondBaseHealth} hash={hash}");
    }
}
