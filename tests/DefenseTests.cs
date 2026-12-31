using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class DefenseTests : Node
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public override void _Ready() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        try
        {
            TestBaseAndBreach();
            TestCooperativeBases();
            TestDefeat();
            TestLastAcidShot();
            TestBlockedWave();
            TestWaveRosters();
            TestSoundAndControls();
            TestHeavyTrial();
            await TestVictoryAndRestart();
            GD.Print("ZD_DEFENSE_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_DEFENSE_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestBaseAndBreach()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        world.StartDefense();
        int seq = 0;
        void Wall(int x, int y) => world.Enqueue(new BuildCommand(1, ++seq, BuildAction.Place, BuildingKind.Wall, new Vector2I(x, y)));
        world.Enqueue(new BuildCommand(1, ++seq, BuildAction.Demolish, BuildingId: world.BaseId));
        world.Enqueue(new BuildCommand(1, ++seq, BuildAction.Place, BuildingKind.Headquarters, new Vector2I(80, 80)));
        world.Step();
        Check(world.Buildings.Count == 1 && world.BaseHealth == 2000, "Base can be demolished or duplicated");
        // The two rock cells above the HQ complete the ring. Leave a gap at (70,64).
        for (int y = 60; y <= 63; y++) { Wall(67, y); Wall(72, y); }
        for (int x = 68; x <= 71; x++)
        {
            if (x < 70) Wall(x, 59);
            if (x != 70) Wall(x, 64);
        }
        world.Step();
        var nav = new GridNavigation(map);
        var goal = new Vector2I(70, 62);
        var pos = new Vector2I(65, 62);
        var before = nav.BuildFlow(goal, true);
        Check(before.Next(new Vector2I(66, 62)) == new Vector2I(67, 62), "Siege route diverted to gap");
        Wall(70, 64);
        // Finish all sites so that construction noise does not influence the route comparison.
        for (int i = 0; i < BuildingDefinition.Wall.BuildTicks; i++) world.Step();
        var after = nav.BuildFlow(goal, true);
        for (int i = 0; i < 10 && pos != goal; i++)
        {
            Check(before.Next(pos) == after.Next(pos), "New wall changed siege route");
            pos = after.Next(pos).Value;
        }
        Check(pos == goal, "Siege route did not lead to base");
        var weaker = world.Buildings[map.BuildingAt(new Vector2I(70, 64))];
        foreach (var wall in world.Buildings.Values.Where(b => b.Definition.Kind == BuildingKind.Wall))
            wall.Health = wall == weaker ? 12 : 24;
        int version = map.Version;
        var zombie = world.SpawnZombie(new Vector2(65.5f, 62.5f), true);
        for (int i = 0; i < 650 && world.BaseHealth == 2000; i++)
        {
            world.Step();
            Check(map.IsWalkable((Vector2I)zombie.Position), "Zombie crossed a live wall");
        }
        Check(map.Version > version && world.BaseHealth < 2000,
            $"Did not breach and reach base: version {version}->{map.Version}, {zombie.Position}, {zombie.State}");
        Check(world.Buildings.ContainsKey(weaker.Id), "Unexpected detour based on wall health");
    }

    private static void TestCooperativeBases()
    {
        var world = new UnitWorld(new TestMap());
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Headquarters, new Vector2I(25, 75)));
        world.Enqueue(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Headquarters, new Vector2I(65, 75)));
        for (int i = 0; i < BuildingDefinition.Headquarters.BuildTicks; i++) world.Step();
        var west = world.Buildings.Values.Single(b => b.OwnerId == 1);
        var east = world.Buildings.Values.Single(b => b.OwnerId == 2);
        var a = world.SpawnZombie(new Vector2(36.5f, 76.5f), true);
        var b = world.SpawnZombie(new Vector2(55.5f, 76.5f), true);
        Check(a.AssaultBaseId == west.Id && b.AssaultBaseId == east.Id, "Wrong base at spawn");
        world.Enqueue(new BuildCommand(2, 2, BuildAction.Demolish, BuildingId: east.Id));
        for (int i = 0; i < 5; i++) world.Step();
        Check(b.AssaultBaseId == west.Id && b.Position.X < 55.5f, "Failed to redirect to surviving base");
    }

    private static void TestDefeat()
    {
        var world = new UnitWorld(new TestMap());
        world.StartDefense();
        for (int i = 0; i < 799; i++) world.Step();
        Check(world.ZombieCount == 0 && world.SecondsLeft == 1, "Countdown ended early");
        world.Step();
        Check(world.ZombieCount == 50 && world.Wave == 1, "Initial wave");
        for (int i = 0; i < 1600 && !world.MatchFinished; i++) world.Step();
        Check(world.Phase == DefensePhase.Defeat && !world.Buildings.ContainsKey(world.BaseId), "Undefended base survived");
        int tick = world.Tick;
        world.Step();
        Check(tick == world.Tick, "Defeated world kept running");
    }

    private static void TestLastAcidShot()
    {
        var world = new UnitWorld(new TestMap());
        world.StartDefense();
        world.Buildings[world.BaseId].Health = 30;
        world.RequestWave();
        world.SpawnZombie(new(65.5f, 62.5f), true, UnitType.Spitter);
        world.Step();
        int impact = world.AcidShots.Single().ImpactTick;
        foreach (int id in world.Units.Keys.ToArray()) world.Destroy(id);
        while (world.Tick + 1 < impact)
        {
            world.Step();
            Check(world.Phase == DefensePhase.Fighting && world.Wave == 1 && world.BaseHealth == 30,
                "Wave ended before the last incoming shot");
        }
        world.Step();
        Check(world.Phase == DefensePhase.Defeat && world.AcidShots.Count == 0 && world.BaseHealth == 0,
            "Lethal acid did not resolve after the last attacker died");
    }

    private static void TestBlockedWave()
    {
        var world = new UnitWorld(new TestMap());
        world.StartDefense();
        for (int n = 0; n < 4; n++)
        {
            world.EnqueueEdit(new Vector2I(67, 60 + n), TerrainEdit.PlaceRock);
            world.EnqueueEdit(new Vector2I(72, 60 + n), TerrainEdit.PlaceRock);
            world.EnqueueEdit(new Vector2I(68 + n, 59), TerrainEdit.PlaceRock);
            world.EnqueueEdit(new Vector2I(68 + n, 64), TerrainEdit.PlaceRock);
        }
        world.RequestWave();
        world.Step();
        Check(world.Wave == 1 && world.TotalSpawned == 0, "Rock seal skipped first wave");
        world.EnqueueEdit(new Vector2I(67, 62), TerrainEdit.Dig);
        world.Step();
        Check(world.Wave == 1 && world.ZombieCount == 50, "Lost wave after opening the rock seal");
    }

    private Main CreateMatch()
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        GetTree().Root.AddChild(game);
        return game;
    }

    private static void TestWaveRosters()
    {
        var world = new UnitWorld(new TestMap());
        world.StartDefense();
        (int Runners, int Executives, int Chubbies)[] counts =
            [(50, 0, 0), (90, 10, 0), (176, 20, 4), (430, 60, 10), (820, 160, 20)];
        int[] directions = [0, 1, 2, 4, 5]; // North, east, south, north/south, all.
        foreach (var expected in counts)
        {
            Check(world.WaveDirection == directions[world.Wave - 1], $"Wrong trial direction in wave {world.Wave}");
            world.RequestWave();
            world.Step();
            int Count(UnitType type) => world.Units.Values.Count(u => u.Assailant && u.Definition.Type == type);
            Check(Count(UnitType.Walker) == 0, $"Slow walker in wave {world.Wave}");
            Check((Count(UnitType.Runner), Count(UnitType.Executive), Count(UnitType.Chubby))
                == expected, $"Wrong mix in wave {world.Wave}");
            foreach (int id in world.Units.Keys.ToArray()) world.Destroy(id);
            world.Step();
        }
        Check(world.Phase == DefensePhase.Victory && world.TotalSpawned == 1850, "Wave roster total");
    }

    private void Press(Key key) => GetViewport().PushInput(new InputEventKey { Keycode = key, Pressed = true }, true);

    private void Click(Vector2 point)
    {
        foreach (bool pressed in new[] { true, false })
            GetViewport().PushInput(new InputEventMouseButton
                { Position = point, ButtonIndex = MouseButton.Left, Pressed = pressed }, true);
    }

    private void TestSoundAndControls()
    {
        string Simulate(bool mute)
        {
            var game = CreateMatch();
            var world = game.World;
            var camera = game.GetNode<MapCamera>("Camera");
            Vector2 Screen(Vector2 p) => GetViewport().CanvasTransform * camera.Projection.ToWorld(p);
            var first = world.Units.Values.First();
            Click(Screen(first.Position));
            Press(Key.A);
            Click(Screen(new Vector2(64.5f, 58.5f)));
            game._PhysicsProcess(0.05);
            Check(first.CurrentOrder == UnitOrderKind.AttackMove, "A click");
            Press(Key.H);
            game._PhysicsProcess(0.05);
            Check(first.Holding && first.CurrentOrder == null, "H did not clear movement");
            var size = GetViewport().GetVisibleRect().Size;
            Click(HudTests.Cell(size, 1));
            Click(Screen(new Vector2(63.5f, 58.5f)));
            game._PhysicsProcess(0.05);
            Check(first.CurrentOrder == UnitOrderKind.AttackMove && !first.Holding, "Attack-move button");
            Click(HudTests.Cell(size, 3));
            game._PhysicsProcess(0.05);
            Check(first.Holding, "Hold button");
            if (mute)
            {
                Press(Key.V);
                camera.PanBy(new Vector2(2000, 0));
            }
            Check(game.Muted == mute, "Audio toggle");
            // Keep the construction noise source within headquarters vision.
            var zombie = world.SpawnZombie(new Vector2(85.5f, 71.5f));
            game.Orders.Place(BuildingKind.Wall, new Vector2I(76, 71));
            var trace = new System.Text.StringBuilder();
            for (int i = 0; i < 30; i++)
            {
                game._PhysicsProcess(0.05);
                foreach (var e in world.Events) trace.Append(e);
                trace.Append(zombie.Position).Append(zombie.Investigation);
            }
            Check(zombie.Position.X < 85, "Did not follow sound");
            Press(Key.Enter);
            game._PhysicsProcess(0.05);
            Check(world.TotalSpawned == 50 && world.Phase == DefensePhase.Fighting, "Early launch");
            GetTree().Root.RemoveChild(game);
            game.Free();
            return trace.ToString();
        }
        Check(Simulate(false) == Simulate(true), "Presentation changed hearing or movement");
    }

    private void TestHeavyTrial()
    {
        var game = CreateMatch();
        void Toggle() => GetViewport().PushInput(new InputEventKey { Keycode = Key.T, ShiftPressed = true, Pressed = true }, true);
        Toggle();
        var trial = game.World;
        foreach (var type in new[] { UnitType.Flamer, UnitType.RocketTrooper, UnitType.Mech, UnitType.Mutant })
            Check(trial.Units.Values.Count(u => u.Definition.Type == type) == 2, $"Missing trial {type}");
        Check(trial.Units.Count - trial.ZombieCount == 100 && trial.Points(1) == 800, "Trial budget");
        Press(Key.Enter);
        for (int i = 0; i < 450 && trial.Wave == 1; i++) game._PhysicsProcess(0.05);
        Check(trial.TotalSpawned == 50 && trial.Wave == 2, "Heavy trial did not complete its first wave");
        Toggle();
        Check(game.World != trial && game.World.Units.Values.Count(u => u.Definition.Type == UnitType.Soldier) == 60,
            "Did not restore standard defense");
        GetTree().Root.RemoveChild(game);
        game.Free();
    }

    private async Task TestVictoryAndRestart()
    {
        var game = CreateMatch();
        GetTree().CurrentScene = game;
        var w = game.World;
        int onMap = w.ZombieCount;
        int Count(UnitType type) => w.Units.Values.Count(u => u.Definition.Type == type);
        Check(onMap == 24 && w.AssaultCount == 0 && Count(UnitType.Walker) == 12 &&
            Count(UnitType.Runner) == 9 && Count(UnitType.Executive) == 2 && Count(UnitType.Chubby) == 1,
            "Missing initial roaming zombies");
        Check(Count(UnitType.Ranger) == 20 && Count(UnitType.Soldier) == 60 && Count(UnitType.Sniper) == 20,
            "Wrong single-player roster");
        var script = new ReplayMatch();
        ReplayMatch.IssueOpening(w, 1, w.Submit);
        var timer = Stopwatch.StartNew();
        int[] totals = [50, 150, 350, 850, 1850];
        int waves = 0;
        for (int i = 0; i < 20000 && !w.MatchFinished; i++)
        {
            w.Step();
            script.IssueReinforcements(w, w.Submit);
            if (w.Phase != DefensePhase.Fighting || w.Wave <= waves) continue;
            Check(w.TotalSpawned == totals[waves], "Wave size");
            waves++;
            GD.Print($"ZD_WAVE {waves} tick={w.Tick} waveAlive={w.AssaultCount} roaming={w.ZombieCount - w.AssaultCount} soldiers={w.Units.Count - w.ZombieCount} hp={w.BaseHealth}");
        }
        GD.Print($"ZD_MATCH phase={w.Phase} tick={w.Tick} waveAlive={w.AssaultCount} roaming={w.ZombieCount - w.AssaultCount} soldiers={w.Units.Count - w.ZombieCount} hp={w.BaseHealth} ms={timer.ElapsedMilliseconds}");
        Check(waves == 5 && w.Phase == DefensePhase.Victory && w.AssaultCount == 0 && w.ZombieCount > 0, "Did not win a real five-wave match");
        Press(Key.R);
        await ToSignal(GetTree(), SceneTree.SignalName.SceneChanged);
        var fresh = (Main)GetTree().CurrentScene;
        Check(fresh.World == null, "Restart must wait for the pre-match settings");
        var tuning = fresh.GetChildren().OfType<UnitTuningMenu>().Single();
        // Restart loads Main as the root, where the embedded test scene's short-game button is absent.
        tuning.Call("Submit", 1);
        Check(fresh.World != w && fresh.World.Wave == 1 && fresh.World.SecondsLeft == 40 &&
            fresh.World.TotalSpawned == 0 && fresh.World.Buildings.Count == 1 && fresh.World.Units.Count == 100 + onMap && fresh.World.ZombieCount == onMap &&
            fresh.World.Points(1) == 800 && fresh.Orders.Selected.Count == 0, "Restart leaked state");
    }
}
