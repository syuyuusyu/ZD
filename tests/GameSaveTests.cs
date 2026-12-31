using Godot;
using System;
using System.IO;
using System.Linq;

public partial class GameSaveTests : Node
{
    public override void _Ready()
    {
        try
        {
            TestRoundTripAndContinuation(128, 731);
            TestRoundTripAndContinuation(300, 36857);
            TestFogTownAndPendingCommands();
            TestPausedConstruction();
            TestSavedPatrol();
            TestPausedAttackUnitContinuation();
            TestDemolitionAndFinalWave();
            TestRejectsCorruptAndWrongModes();
            TestMainKeepsSeparateSaveFilesAndLoadsPaused();
            GD.Print("ZD_GAME_SAVE_OK");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_GAME_SAVE_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static UnitWorld NewGame(int side, int seed, out TestMap map)
    {
        map = new TestMap(RandomMapGenerator.GenerateEconomy(seed, side));
        var world = new UnitWorld(map);
        world.StartEconomy(difficulty: HordeDifficulty.Maximum);
        world.EnableFog();
        return world;
    }

    private static void TestRoundTripAndContinuation(int side, int seed)
    {
        var original = NewGame(side, seed, out var map);
        if (side == 300)
        {
            // Exercise a serialized cell beyond byte range and leave an explored patch outside HQ vision.
            var scout = original.Spawn(1, new Vector2(310.5f, 150.5f));
            original.Fog.Update();
            var wall = (from x in Enumerable.Range(305, 3)
                        from y in Enumerable.Range(147, 7)
                        let cell = new Vector2I(x, y)
                        where original.CheckPlacement(1, BuildingKind.Wall, cell) == CommandResult.Success
                        select cell).First();
            original.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, wall));
            original.Step();
            Check(map.BuildingAt(wall) != 0, "Wide map construction failed");
            original.Destroy(scout.Id);
        }
        original.Step();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        var bytes = original.SaveGameState();
        double writeMs = timer.Elapsed.TotalMilliseconds;
        Check(bytes.Length <= UnitWorld.GameSaveLimit, "Save exceeded its declared limit");
        timer.Restart();
        var restored = UnitWorld.LoadGameState(bytes, out var loadedMap);
        GD.Print($"ZD_SAVE_ROUNDTRIP side={side} units={original.Units.Count} bytes={bytes.Length} " +
            $"writeMs={writeMs:F1} readMs={timer.Elapsed.TotalMilliseconds:F1}");
        Check(loadedMap.Extent == map.Extent && loadedMap.Version == map.Version &&
              loadedMap.TerrainVersion == map.TerrainVersion &&
              loadedMap.BattleLayout?.Seed == map.BattleLayout?.Seed,
            $"Map metadata changed while restoring side {side}");
        Check(restored.Tick == original.Tick && restored.Economy(1) == original.Economy(1) &&
              restored.Wave == original.Wave && restored.Phase == original.Phase &&
              restored.Units.Count == original.Units.Count && restored.Buildings.Count == original.Buildings.Count,
            $"World state changed while restoring side {side}");
        Check(restored.Fog != null && original.Fog != null &&
              restored.Fog.Pixels.SequenceEqual(original.Fog.Pixels),
            $"Fog state changed while restoring side {side}");
        if (side == 300)
        {
            var wall = restored.Buildings.Values.Single(b => b.Origin.X > 255);
            Check(!wall.Complete && restored.Fog.IsVisible(wall.Origin + Vector2I.Right) &&
                restored.Fog.Pixels.Contains((byte)128), "Loading lost construction sight or explored territory");
        }

        for (int i = 0; i < 4; i++)
        {
            original.Step();
            restored.Step();
        }
        Check(original.SaveGameState().AsSpan().SequenceEqual(restored.SaveGameState()),
            $"Continuation diverged after loading side {side}");
    }

    private static void TestFogTownAndPendingCommands()
    {
        var world = NewGame(200, 731, out var map);
        Check(world.Fog != null && map.BattleLayout?.DoomTown != null,
            "Expected a fogged random economy map with Doom Town");
        var guards = world.Units.Values.Where(unit => unit.CanControl(1)).ToArray();
        var target = guards[0].Position + new Vector2(9, 5);
        world.Enqueue(new MoveCommand(1, 1, guards.Select(u => u.Id).ToArray(), target));
        for (int i = 0; i < 18; i++) world.Step();
        world.Enqueue(new HoldCommand(1, 2, [guards[0].Id]));
        byte[] bytes = world.SaveGameState();
        var restored = UnitWorld.LoadGameState(bytes, out var loadedMap);
        Check(restored.Fog != null && restored.Fog.Pixels.SequenceEqual(world.Fog.Pixels),
            "Fog exploration was lost");
        Check(loadedMap.BattleLayout?.DoomTown != null,
            "Doom Town layout was lost");
        world.Step();
        restored.Step();
        Check(restored.Units[guards[0].Id].Holding && world.SaveGameState().AsSpan().SequenceEqual(restored.SaveGameState()),
            "Pending command was lost or reordered");
    }

    private static void TestSavedPatrol()
    {
        var world = NewGame(128, 731, out _);
        var guards = world.Units.Values.Where(u => u.CanControl(1)).Take(2).ToArray();
        var ids = guards.Select(u => u.Id).ToArray();
        var orders = new UnitOrders(world, null, 1);
        orders.SelectMembers(ids);
        orders.SetPaused(true);
        orders.MoveTo(guards[0].Position + new Vector2(2, 3), false, UnitOrderKind.Patrol);
        var loaded = UnitWorld.LoadGameState(world.SaveGameState(), out _);
        Check(loaded.Units[ids[0]].CurrentOrder == null, "Loading executed a paused patrol");
        for (int i = 0; i < 6; i++) loaded.Step();
        var restored = UnitWorld.LoadGameState(loaded.SaveGameState(), out _);
        foreach (var guard in guards)
        {
            var route = restored.Units[guard.Id].Orders;
            Check(route.Count == 2 && route.Single(o => o.PatrolOrigin).Target == guard.Position,
                "Lost an individual patrol origin when restoring a group");
        }
        var append = new MoveCommand(1, 2, ids, guards[1].Position, true, UnitOrderKind.Patrol);
        loaded.Enqueue(append);
        restored.Enqueue(append);
        for (int i = 0; i < 90; i++)
        {
            loaded.Step();
            restored.Step();
        }
        Check(restored.Units[ids[1]].Orders.Count == 3 &&
            loaded.SaveGameState().AsSpan().SequenceEqual(restored.SaveGameState()),
            "Restored patrol diverged after appending another waypoint");
    }

    private static void TestPausedConstruction()
    {
        var world = NewGame(128, 731, out var map);
        var scout = world.Units.Values.First(u => u.CanControl(1));
        var origin = (Vector2I)scout.Position;
        var orders = new UnitOrders(world, null, 1);
        var other = world.Units.Values.First(u => u.CanControl(1) && u.Id != scout.Id);
        // Pause after a click but before the next physics frame. The later order must still wait.
        orders.SelectMembers([other.Id]);
        orders.Hold();
        orders.SelectMembers([scout.Id]);
        orders.Place(BuildingKind.Wall, origin);
        orders.Hold();
        orders.SetPaused(true);
        int id = map.BuildingAt(origin);
        Check(id != 0 && world.Buildings[id].Clearing && !scout.Holding && !other.Holding && world.Tick == 0,
            "Paused construction must not apply unit orders before or after the building command");
        var balance = world.Economy(1);
        var loaded = UnitWorld.LoadGameState(world.SaveGameState(), out var restoredMap);
        Check(restoredMap.BuildingAt(origin) == id && loaded.Buildings[id].ProgressTicks == 0 &&
              loaded.Buildings[id].Clearing && loaded.Economy(1) == balance && !loaded.Units[other.Id].Holding &&
              loaded.Fog.Pixels.SequenceEqual(world.Fog.Pixels), "Loading changed the paused reservation");
        loaded.Step();
        Check(loaded.Units[scout.Id].Holding && loaded.Units[other.Id].Holding &&
              loaded.Buildings.Count == 2 && loaded.Economy(1) == balance,
            "Resuming lost the next order or repeated the build charge");
    }

    private static void TestPausedAttackUnitContinuation()
    {
        var world = NewGame(128, 731, out _);
        var guard = world.Units.Values.First(u => u.CanControl(1));
        var target = world.SpawnZombie(guard.Position + new Vector2(3, 0), type: UnitType.Chubby);
        var continuation = new Vector2(76.5f, 82.5f);
        var buildSite = (Vector2I)guard.Position;
        world.Enqueue(new MoveCommand(1, 1, [guard.Id], target.Position, Kind: UnitOrderKind.AttackUnit,
            TargetUnitId: target.Id));
        world.Enqueue(new MoveCommand(1, 2, [guard.Id], continuation, Append: true));
        world.Enqueue(new BuildCommand(1, 3, BuildAction.Place, BuildingKind.Wall, buildSite));
        var orders = new UnitOrders(world, null, 1);
        orders.SetPaused(true);
        Check(guard.CurrentOrder == null && world.Buildings.Count == 2,
            "Pause applied a combat order before saving its deferred sequence");

        var restored = UnitWorld.LoadGameState(world.SaveGameState(), out _);
        Check(restored.Units[guard.Id].CurrentOrder == null,
            "Loading a paused save executed a deferred AttackUnit order");
        world.Step();
        restored.Step();
        Check(restored.Units[guard.Id].Orders.TryPeek(out var active) &&
            active.Kind == UnitOrderKind.AttackUnit && active.TargetUnitId == target.Id &&
            restored.Units[guard.Id].Orders.Count == 2 &&
            world.SaveGameState().AsSpan().SequenceEqual(restored.SaveGameState()),
            "Saved paused AttackUnit and its appended order did not resume identically");
        for (int i = 0; i < 12; i++)
        {
            world.Step();
            restored.Step();
        }
        Check(world.SaveGameState().AsSpan().SequenceEqual(restored.SaveGameState()),
            "AttackUnit continuation diverged after loading");
    }

    private static void TestDemolitionAndFinalWave()
    {
        var world = NewGame(128, 731, out var map);
        var site = world.DoomBuildings.First(s => map.IsWalkable(s.Origin + Vector2I.Left));
        var guard = world.Spawn(1, (Vector2)(site.Origin + Vector2I.Left) + Vector2.One / 2);
        world.Fog.Update();
        site.Health = 1;
        world.Enqueue(new MoveCommand(1, 1, [guard.Id], site.Center, Kind: UnitOrderKind.AttackMove));
        world.Step();
        Check(site.Health == 0 && site.Pending > 0, "Expected escapees at a demolished Doom Town building");
        var loaded = UnitWorld.LoadGameState(world.SaveGameState(), out var restoredMap);
        Check(restoredMap.DoomAt(site.Origin) == null && world.DoomResidents == loaded.DoomResidents &&
            loaded.Units[guard.Id].Orders.Peek().Focus?.Id == site.Id, "Lost rubble or its attack order");
        for (int tick = 0; tick < 5; tick++)
        {
            world.Step();
            loaded.Step();
        }
        Check(world.SaveGameState().AsSpan().SequenceEqual(loaded.SaveGameState()), "Demolition continuation diverged");

        loaded.PrepareFinalForTest();
        loaded.RequestWave();
        loaded.Step();
        var final = UnitWorld.LoadGameState(loaded.SaveGameState(), out _);
        Check(final.MobilizedCount > 0 && final.AssaultCount == loaded.AssaultCount &&
            final.PendingSpawns == loaded.PendingSpawns && final.DoomAssaultSpawned == loaded.DoomAssaultSpawned,
            "The final wave lost its survivors, spawns or town attackers");
        final.RemoveBuilding(final.Buildings[final.BaseId]);
        final.Step();
        Check(UnitWorld.LoadGameState(final.SaveGameState(), out _).Phase == DefensePhase.Defeat,
            "Could not save the defeat screen after losing headquarters");
    }

    private static void TestRejectsCorruptAndWrongModes()
    {
        var world = NewGame(128, 1, out _);
        byte[] bytes = world.SaveGameState();
        bytes[bytes.Length / 2] ^= 0x40;
        Check(Rejected(() => UnitWorld.LoadGameState(bytes, out _)), "Corrupt save was accepted");
        Check(Rejected(() => UnitWorld.LoadGameState(new byte[UnitWorld.GameSaveLimit + 1], out _)),
            "Oversized save was accepted");
        var developer = new UnitWorld(new TestMap());
        developer.StartDeveloperTrial();
        Check(Rejected(() => developer.SaveGameState()), "Developer state was accepted as a regular save");
    }

    private void TestMainKeepsSeparateSaveFilesAndLoadsPaused()
    {
        string directory = Path.Combine(Path.GetTempPath(), "zd-game-save-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        try
        {
            game.RulesPath = Path.Combine(directory, "units.json");
            game.SaveDirectory = directory;
            AddChild(game);
            void Click(string name) => ((Button)game.FindChild(name, true, false)).EmitSignal(Button.SignalName.Pressed);
            Click("FormalGame");
            ((LineEdit)game.FindChild("MapSide", true, false)).Text = "128";
            ((LineEdit)game.FindChild("MapSeed", true, false)).Text = "731";
            ((OptionButton)game.FindChild("HordeDifficulty", true, false)).Select(1);
            Click("StartRandom");
            Check(game.World?.EconomyEnabled == true, "Formal game did not start");
            game.SetPhysicsProcess(false);
            Unit scout = game.World.Units.Values.First(unit => unit.CanControl(1));
            game.Orders.SelectMembers([scout.Id]);
            game.Orders.StoreGroup(1);
            game.Orders.Hold();
            game.GetNode<MapCamera>("Camera").Zoom = Vector2.One * 0.62f;
            game.GetNode<MapCamera>("Camera").CenterOn(new Vector2(70, 70));
            Vector2 savedCenter = game.GetNode<MapCamera>("Camera").GlobalPosition;
            game._Input(new InputEventKey { Keycode = Key.F5, Pressed = true });
            string[] first = Directory.GetFiles(directory, "*.zds");
            Check(first.Length == 1, "F5 did not create a save file");
            game.World.Step();
            game.Orders.Stop();
            game._Input(new InputEventKey { Keycode = Key.F5, Pressed = true });
            string[] saves = Directory.GetFiles(directory, "*.zds");
            Check(saves.Length == 2, "A second F5 replaced the previous save");
            int tick = game.World.Tick;
            game.World.Step();
            game._Input(new InputEventKey { Keycode = Key.F9, Pressed = true });
            Check(game.World.Tick == tick, "F9 did not load the newest save");
            Check(game.Orders.ActiveGroup == 1 && game.Orders.GroupCount(1) == 1 &&
                  game.GetNode<MapCamera>("Camera").Zoom.IsEqualApprox(Vector2.One * 0.62f) &&
                  game.GetNode<MapCamera>("Camera").GlobalPosition.DistanceTo(savedCenter) < 0.01f,
                "Quick load did not restore the camera and control group");
            game.Orders.SelectMembers([scout.Id]);
            game.Orders.MoveTo(scout.Position + new Vector2(2, 2), append: false, kind: UnitOrderKind.Move);
            game.World.Step();
            Check(game.World.Units[scout.Id].Destination.HasValue,
                "A post-load move command was rejected, possibly due to a reused sequence number");
            int loadedTick = game.World.Tick;
            game._PhysicsProcess(0.05);
            Check(game.World.Tick == loadedTick, "Loaded game was not paused");

            TestOpeningMenuLoadSave(directory, game.RulesPath, savedCenter);
            string newest = saves.OrderByDescending(File.GetLastWriteTimeUtc)
                .ThenByDescending(path => Path.GetFileName(path), StringComparer.Ordinal).First();
            File.WriteAllBytes(newest, [1, 2, 3]);
            var active = game.World;
            game._Input(new InputEventKey { Keycode = Key.F9, Pressed = true });
            Check(game.World == active, "A corrupt latest save replaced the active game");
        }
        finally
        {
            game.QueueFree();
            Directory.Delete(directory, recursive: true);
        }
    }

    private void TestOpeningMenuLoadSave(string directory, string rulesPath, Vector2 expectedCenter)
    {
        var menuGame = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        try
        {
            menuGame.RulesPath = rulesPath + ".menu";
            menuGame.SaveDirectory = directory;
            AddChild(menuGame);
            void Click(string name) => ((Button)menuGame.FindChild(name, true, false)).EmitSignal(Button.SignalName.Pressed);
            Click("LoadSave");
            Check(menuGame.FindChild("Save_1", true, false) is Button,
                "Opening menu did not list the saved game");
            Click("Save_1");
            Check(menuGame.World?.EconomyEnabled == true && menuGame.World.Tick == 0,
                "Opening menu failed to load the selected save");
            Check(menuGame.Orders.ActiveGroup == 1 && menuGame.Orders.GroupCount(1) == 1 &&
                  menuGame.GetNode<MapCamera>("Camera").GlobalPosition.DistanceTo(expectedCenter) < 0.01f,
                "Opening menu did not restore camera and group state");
            menuGame._PhysicsProcess(0.05);
            Check(menuGame.World.Tick == 0, "Opening menu loaded into a running game");
        }
        finally { menuGame.QueueFree(); }
    }

    private static bool Rejected(Action action)
    {
        try { action(); return false; }
        catch (Exception error) when (error is IOException or InvalidDataException or ArgumentException or InvalidOperationException or
            FormatException or OverflowException) { return true; }
    }
}
