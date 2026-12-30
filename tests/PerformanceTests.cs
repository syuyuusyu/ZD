using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class PerformanceTests : Node
{
    public override void _Ready() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            bool window = DisplayServer.GetName() != "headless";
            int ticks = args.Length > 1 ? int.Parse(args[1]) : 40;
            var detail = args.Length > 2 ? Enum.Parse<UnitView.DetailMode>(args[2], true) : UnitView.DetailMode.Normal;
            if (ticks <= 0) throw new ArgumentOutOfRangeException(nameof(ticks));
            string[] cases = args.Length == 0 || args[0] == "all" ? BenchmarkScenario.Cases : args[0].Split(',');
            if (cases.Except(BenchmarkScenario.Cases).Any(c => c is not ("front5000" or "front10000" or "front20000" or "front30000" or "heavy10000" or "vault10000" or "venom10000" or "sweep10000")))
                throw new ArgumentException("Unknown benchmark");
            GD.Print($"M6_ENV {Engine.GetVersionInfo()["string"]} {DisplayServer.GetName()} {GetViewport().GetVisibleRect().Size} debug={OS.IsDebugBuild()}");
            var warm = new BenchmarkScenario("march1000");
            for (int i = 0; i < 5; i++) warm.World.Step();
            foreach (string name in cases)
            {
                GC.Collect();
                await Measure(new BenchmarkScenario(name), ticks, window, detail);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            GD.Print("ZD_M6_OK");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_M6_FAILED ", error);
            GetTree().Quit(1);
        }
    }

    private async Task Measure(BenchmarkScenario scene, int ticks, bool window, UnitView.DetailMode detail)
    {
        var world = scene.World;
        if (OS.GetCmdlineUserArgs().Contains("--fog")) world.EnableFog();
        var map = scene.Map;
        var camera = window ? new MapCamera() : null;
        var units = window ? new UnitView { Detail = detail } : null;
        var terrain = window ? new MeshInstance2D() : null;
        var buildings = window ? new BuildingView() : null;
        var fog = window && world.Fog != null ? new FogLayer { ZIndex = 20 } : null;
        using var process = Process.GetCurrentProcess();
        if (window)
        {
            AddChild(camera);
            camera.SetProcess(false);
            camera.SetProcessInput(false);
            camera.ZoomAt(GetViewport().GetVisibleRect().Size / 2, 0.5f);
            camera.CenterOn(camera.Projection.ToWorld(scene.Name == "passage" ? new Vector2(26, 32) : new Vector2(64, 64)));
            terrain.Mesh = TerrainMesh.Build(map, camera.Projection);
            AddChild(terrain);
            AddChild(buildings);
            buildings.Setup(world, camera);
            AddChild(units);
            units.Setup(world, camera, new UnitOrders(world, camera, 1));
            if (fog != null)
            {
                AddChild(fog);
                fog.Setup(world.Fog, camera);
            }
            for (int i = 0; i < 6; i++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }

        int frames = window ? ticks * 3 : 0;
        var steps = new double[ticks];
        var intervals = new double[frames];
        var draws = new double[frames];
        int visible = 0, flow = world.FlowBuilds, version = map.TerrainVersion;
        double plan = world.PlanningMs, redraw = 0;
        long bytes = 0, peak = 0, pause = GC.GetTotalPauseDuration().Ticks;
        int gc = GC.CollectionCount(0);
        long begin = Stopwatch.GetTimestamp();
        for (int i = 0; i < ticks; i++)
        {
            long frame = Stopwatch.GetTimestamp();
            scene.BeforeStep(i);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            long start = Stopwatch.GetTimestamp();
            world.Step();
            steps[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            bytes += GC.GetAllocatedBytesForCurrentThread() - allocated;
            scene.Observe(i);
            if (window)
            {
                units.CaptureEvents(buildings);
                if (version != map.TerrainVersion)
                {
                    version = map.TerrainVersion;
                    long rebuild = Stopwatch.GetTimestamp();
                    terrain.Mesh = TerrainMesh.Build(map, camera.Projection);
                    redraw += Stopwatch.GetElapsedTime(rebuild).TotalMilliseconds;
                }
                // Replay one authoritative step per three rendered frames, regardless of wall-clock speed.
                for (int j = 0; j < 3; j++)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    intervals[i * 3 + j] = Stopwatch.GetElapsedTime(frame).TotalMilliseconds;
                    draws[i * 3 + j] = units.DrawMs;
                    visible = Math.Max(visible, units.VisibleCount);
                    frame = Stopwatch.GetTimestamp();
                }
            }
            process.Refresh();
            peak = Math.Max(peak, process.WorkingSet64);
        }

        double elapsed = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
        double gcMs = TimeSpan.FromTicks(GC.GetTotalPauseDuration().Ticks - pause).TotalMilliseconds;
        int collections = GC.CollectionCount(0) - gc;
        long candidates = world.Candidates;
        string hash = scene.Verify(ticks);
        if (window && scene.Name == "idle")
        {
            // Draw commands alone cannot detect incorrect canvas culling. The only
            // difference between these two static frames must be the unit layer.
            using var shown = GetViewport().GetTexture().GetImage();
            units.Hide();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var hidden = GetViewport().GetTexture().GetImage();
            if (visible == 0 || shown.GetData().AsSpan().SequenceEqual(hidden.GetData()))
                throw new Exception("Visible zombie layer did not reach the framebuffer");
        }
        static string Stats(double[] samples)
        {
            if (samples.Length == 0) return "-";
            Array.Sort(samples);
            return $"{samples.Average():F3}/{samples[(int)Math.Ceiling(samples.Length * 0.95) - 1]:F3}/{samples[^1]:F3}";
        }
        GD.Print($"M6 case={scene.Name} mode={(window ? detail : "Headless")} active={scene.Population} visible={visible} " +
            $"steps={ticks} frames={frames} ms={elapsed:F1} step={Stats(steps)} frame={Stats(intervals)} draw={Stats(draws)} " +
            $"rssMiB={peak / 1048576.0:F1} allocKiB={bytes / 1024.0:F1} gc={collections} pauseMs={gcMs:F3} " +
            $"planMs={world.PlanningMs - plan:F2} formationMs={world.FormationMs:F2} flows={world.FlowBuilds - flow} " +
            $"edits={scene.Changes} terrainMs={redraw:F2} candidates={candidates} combatCandidates={world.CombatCandidates} " +
            $"noiseMs={world.NoiseMs:F2} combatMs={world.CombatMs:F2} investigating={scene.Investigating} distant={scene.DistantListeners} " +
            $"shots={scene.Shots} deaths={scene.Deaths} buildings={world.Buildings.Count} first={scene.FirstCrossing} crossed={scene.Crossed} " +
            $"acidLaunches={scene.AcidLaunches} acidImpacts={scene.AcidImpacts} " +
            $"giantSwings={scene.GiantSwings} behemothSwings={scene.BehemothSwings} secondaryHits={scene.SecondaryHits} hash={hash}");
        fog?.Free();
        units?.Free();
        buildings?.Free();
        terrain?.Free();
        camera?.Free();
    }
}
