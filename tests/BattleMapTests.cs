using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class BattleMapTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override async void _Ready()
    {
        try
        {
            if (OS.GetCmdlineUserArgs().Contains("--ruins"))
            {
                await CaptureRuins();
                GetTree().Quit();
                return;
            }
            TestDeploymentAndForces();
            TestSeedStability();
            TestBattleSiteFootprints();
            TestLargeMapNavigationAndCombat();
            MeasureCrowd();
            await TestSetup();
            GD.Print("ZD_BATTLE_MAP_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_BATTLE_MAP_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestDeploymentAndForces()
    {
        var forces = new Dictionary<UnitType, int>
        {
            [UnitType.Soldier] = 20,
            [UnitType.Ranger] = 20,
            [UnitType.Sniper] = 20,
            [UnitType.Flamer] = 10,
            [UnitType.RocketTrooper] = 10,
            [UnitType.Mech] = 10,
            [UnitType.Mutant] = 10
        };
        var world = BattleTestMap.Create(41, UnitRules.Default, forces, out var map);
        Check(map.Extent == 200, "Battle map must be 200 by 200");
        Check(BattleTestMap.Capacity == 1024, "Unexpected battle force capacity");
        Check(BattleTestMap.Deployment.Size == new Vector2I(40, 40), "Deployment must be 40 by 40");
        Check(BattleTestMap.Deployment.Position == new Vector2I(0, 160), "Expected southwest corner");
        Check(world.ZombieCount == 10_000 && world.AssaultCount == 0, "Expected 10,000 roaming enemies");
        var enemies = world.Units.Values.Where(u => u.IsZombie).ToArray();
        Check(enemies.Count(u => u.Definition.Type == UnitType.Behemoth) is >= 10 and <= 19, "Behemoths");
        Check(enemies.Count(u => u.Definition.Type == UnitType.Giant) is 8 or 9, "Giants");
        var grid = new GridNavigation(map);
        int region = grid.Region(BattleTestMap.Deployment.GetCenter());
        var taken = new HashSet<Vector2I>();
        foreach (var enemy in enemies)
        {
            var cell = (Vector2I)enemy.Position;
            Check(!BattleTestMap.Deployment.HasPoint(cell) && grid.Region(cell) == region && taken.Add(cell),
                "Inaccessible, overlapping or unsafe spawn");
            if (!enemy.Definition.NeedsWidePath) continue;
            Check(world.CanStandWide(enemy.Position) && taken.Add(cell + Vector2I.Up) &&
                taken.Add(cell + Vector2I.Left) && taken.Add(cell - Vector2I.One), "Invalid giant footprint");
        }

        int emptyGrass = 0;
        for (int y = BattleTestMap.Deployment.Position.Y; y < BattleTestMap.Deployment.End.Y; y++)
        for (int x = BattleTestMap.Deployment.Position.X; x < BattleTestMap.Deployment.End.X; x++)
        {
            var cell = new Vector2I(x, y);
            if (map.InBounds(cell) && map[cell] == Terrain.Grass && map.BuildingAt(cell) == 0) emptyGrass++;
        }
        Check(emptyGrass == BattleTestMap.Deployment.Size.X * BattleTestMap.Deployment.Size.Y,
            "All deployment cells must be empty grass");

        var deployed = world.Units.Values.Where(unit => unit.OwnerId == 1).ToArray();
        Check(deployed.All(u => BattleTestMap.Deployment.HasPoint((Vector2I)u.Position)), "Defenders outside deployment");
        Check(deployed.Length == forces.Values.Sum() && deployed.Length <= BattleTestMap.Capacity,
            "Configured force count or capacity mismatch");
        foreach (var (type, count) in forces)
            Check(deployed.Count(unit => unit.Definition.Type == type) == count,
                $"Configured force count mismatch for {type}");

        bool rejected = false;
        try
        {
            BattleTestMap.Create(41, UnitRules.Default,
                new Dictionary<UnitType, int> { [UnitType.Soldier] = BattleTestMap.Capacity + 1 }, out _);
        }
        catch (ArgumentOutOfRangeException)
        {
            rejected = true;
        }
        Check(rejected, "A force above capacity must be rejected");
    }

    private static void TestSeedStability()
    {
        var forces = new Dictionary<UnitType, int> { [UnitType.Ranger] = 1 };
        var first = BattleTestMap.Create(73, UnitRules.Default, forces, out var firstMap);
        var same = BattleTestMap.Create(73, UnitRules.Default, forces, out var sameMap);
        Check(first.Units.Values.Select(u => (u.Definition.Type, u.Position))
            .SequenceEqual(same.Units.Values.Select(u => (u.Definition.Type, u.Position))), "Spawn order changed");
        forces[UnitType.Ranger] = BattleTestMap.Capacity;
        var full = BattleTestMap.Create(74, UnitRules.Default, forces, out var differentMap);
        Check(full.Units.Values.Where(u => !u.IsZombie).Select(u => u.Position).Distinct().Count() ==
            BattleTestMap.Capacity, "Full formation overlaps");
        Check(MapHash(firstMap) == MapHash(sameMap), "Same seed produced different terrain");
        Check(MapHash(firstMap) != MapHash(differentMap), "Different seeds produced identical terrain");
    }

    private static ulong MapHash(TestMap map)
    {
        ulong hash = 14695981039346656037UL;
        for (int y = 0; y < map.Extent; y++)
        for (int x = 0; x < map.Extent; x++)
        {
            hash ^= (byte)map[new Vector2I(x, y)];
            hash *= 1099511628211UL;
        }
        return hash;
    }

    private static void TestBattleSiteFootprints()
    {
        var world = BattleTestMap.Create(731, UnitRules.Default,
            new Dictionary<UnitType, int> { [UnitType.Ranger] = 1 }, out var map);
        var sites = map.BattleLayout.Sites;
        Check(sites.Footprints.Count > 0, "Expected fixed-seed landmark footprints");
        foreach (var wreck in sites.Wrecks)
            Check(wreck.Footprint.Width == 1 && wreck.Footprint.Height == 2 ||
                  wreck.Footprint.Width == 2 && wreck.Footprint.Height == 1,
                $"Unexpected wreck footprint dimensions {wreck.Footprint}");
        var footprints = sites.Footprints.Concat(sites.Wrecks.Select(wreck => wreck.Footprint)).ToArray();
        Check(sites.Wrecks.Count > 0, "Expected fixed-seed wreck footprints");

        var grid = new GridNavigation(map);
        int routedFootprints = 0;
        foreach (var footprint in footprints)
        {
            Check(footprint.Fits(map.Extent), "Battle site footprint extends beyond the map");
            Check(footprint.Width > 0 && footprint.Height > 0, "Empty battle site footprint");
            for (int y = footprint.Top; y <= footprint.Bottom; y++)
            for (int x = footprint.Left; x <= footprint.Right; x++)
            {
                var cell = new Vector2I(x, y);
                Check(map.InBounds(cell) && !map.IsWalkable(cell) && !map.IsWalkable(cell, friendly: true) &&
                    !map.TryEdit(cell, TerrainEdit.Dig, 0, false), $"Battle site base is passable or removable at {cell}");
                Check(world.CheckPlacement(1, BuildingKind.Wall, cell) != CommandResult.Success,
                    $"Wall can be placed on battle site base at {cell}");
            }

            var center = footprint.Center;
            bool spawnRejected = false;
            try { world.SpawnZombie(new Vector2(center.X + 0.5f, center.Y + 0.5f)); }
            catch (ArgumentOutOfRangeException) { spawnRejected = true; }
            Check(spawnRejected, $"Zombie spawned on battle site base at {center}");

            // Search a clear horizontal crossing; a valid route must leave the solid base.
            var start = new Vector2I(footprint.Left - 1, center.Y);
            var goal = new Vector2I(footprint.Right + 1, center.Y);
            if (map.InBounds(start) && map.InBounds(goal) && map.IsWalkable(start) && map.IsWalkable(goal))
            {
                routedFootprints++;
                var path = grid.FindPath(start, goal);
                Check(path != null && path.All(cell => cell.X < footprint.Left || cell.X > footprint.Right ||
                        cell.Y < footprint.Top || cell.Y > footprint.Bottom),
                    $"Route did not go around battle site base {footprint}");
            }
        }
        Check(routedFootprints > 0, "No battle site footprint had clear route probes");

        if (sites.RoadStart.X >= 0)
        {
            foreach (var (x, y) in new[] { sites.VergeStart, sites.VergeEnd })
            {
                var cell = new Vector2I(x, y);
                Check(map.InBounds(cell) && !map.IsWalkable(cell),
                    $"Road verge center must block movement at {cell}");
            }
        }
    }

    private static void TestLargeMapNavigationAndCombat()
    {
        var world = BattleTestMap.Create(19, UnitRules.Default,
            new Dictionary<UnitType, int> { [UnitType.Ranger] = 1 }, out var largeMap);
        var grid = new GridNavigation(largeMap);
        var corner = new Vector2I(199, 199);
        Check(grid.FindPath(BattleTestMap.Deployment.GetCenter(), corner) != null &&
            grid.BuildFlow(corner).Reachable(BattleTestMap.Deployment.GetCenter()), "Route to far edge failed");
        var oldMap = new TestMap();
        var oldWorld = new UnitWorld(oldMap);
        int oldVersion = oldMap.Version;

        var deployment = BattleTestMap.Deployment;
        var mover = world.Spawn(1, new Vector2(deployment.Position.X + 5.5f, deployment.Position.Y + 5.5f), UnitType.Soldier);
        var destination = new Vector2(deployment.Position.X + deployment.Size.X - 4.5f,
            deployment.Position.Y + deployment.Size.Y - 4.5f);
        world.Enqueue(new MoveCommand(1, 1, [mover.Id], destination));
        world.Step();
        Check(mover.Route.Count > 0 && mover.Route.Last().DistanceTo(destination) < 2 &&
            (int)destination.Y >= TestMap.Size,
            "A route to a destination beyond the legacy 128-cell map was not planned");

        var shooter = world.Spawn(1, new Vector2(deployment.Position.X + 10.5f, deployment.Position.Y + 10.5f), UnitType.Sniper);
        var zombie = world.SpawnZombie(new Vector2(deployment.Position.X + 16.5f, deployment.Position.Y + 10.5f));
        world.Step();
        Check(zombie.Health < zombie.Definition.MaxHealth &&
            world.Events.Any(e => e.Kind == CombatEventKind.Damage && e.SourceId == shooter.Id && e.TargetId == zombie.Id),
            "Combat did not resolve in the large map area");

        Check(TestMap.Size == 128 && !oldMap.InBounds(new Vector2I(128, 128)) &&
            oldMap.Version == oldVersion && oldWorld.Units.Count == 0,
            "Creating or simulating the large battle map changed legacy map behavior");
    }

    private async Task CaptureRuins()
    {
        var world = BattleTestMap.Create(41, UnitRules.Default,
            new Dictionary<UnitType, int> { [UnitType.Soldier] = 100 }, out var map);
        var camera = new MapCamera();
        AddChild(camera);
        camera.SetMapExtent(map.Extent);
        camera.SetProcess(false);
        camera.SetProcessInput(false);
        var layout = map.BattleLayout;
        var theme = new WastelandTheme(0.26f);
        var view = new UnitView { InterpolateMovement = false };
        view.Setup(world, camera, new UnitOrders(world, camera, 1));
        var area = layout.Sites.Footprints.First(a => a.Width == 5);
        var center = new Vector2(area.Center.X + 0.5f, area.Center.Y + 0.5f);
        GD.Print($"ZD_RUIN_CENTER {center} verge={layout.Sites.VergeStart}");
        foreach (string angle in new[] { "iso", "top" })
        {
            var layer = theme.Build(layout, camera.Projection);
            int pylons = layout.Sites.VergeStart.X >= 0 ? 2 : 0;
            Check(layer.Landmarks.Count == layout.Sites.Footprints.Count + layout.Sites.Wrecks.Count + pylons &&
                layer.Landmarks.Select(item => item.Feet.Y).SequenceEqual(layer.Landmarks.Select(item => item.Feet.Y).Order()),
                "Missing or unsorted solid landmarks");
            view.TerrainLayer = layer;
            AddChild(layer);
            if (!view.IsInsideTree()) AddChild(view);
            MoveChild(view, -1);
            camera.Zoom = Vector2.One * 0.85f;
            camera.CenterOn(camera.Projection.ToWorld(center));
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Check(image.SavePng($"/tmp/zd-ruin-{angle}.png") == Error.Ok, "Ruin capture failed");
            layer.Free();
            camera.ToggleProjection();
        }
    }

    private async Task TestSetup()
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        game.RulesPath = ProjectSettings.GlobalizePath($"user://battle-tests-{Guid.NewGuid():N}.json");
        AddChild(game);
        void Click(string name) => ((Button)game.FindChild(name, true, false)).EmitSignal(Button.SignalName.Pressed);
        async Task Capture(string name)
        {
            if (!OS.GetCmdlineUserArgs().Contains("--capture")) return;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Check(image.SavePng($"/tmp/zd-battle-{name}.png") == Error.Ok, "Capture failed");
        }
        await Capture("menu");
        Click("BattleTrial");
        Click("BattleBack");
        Click("BattleTrial");
        var soldier = (LineEdit)game.FindChild("BattleSoldier", true, false);
        Check(soldier.IsVisibleInTree(), "Missing battle setup");
        var room = game.GetChildren().OfType<LanMenu>().Single();
        game._Input(new InputEventKey { Keycode = Key.F2, Pressed = true });
        Check(!room.Opened, "F2 opened LAN from battle setup");
        await Capture("setup");
        foreach (string invalid in new[] { "-1", "0.5", "1025" })
        {
            soldier.Text = invalid;
            Click("BattleStart");
            Check(game.World == null, $"Menu accepted invalid count {invalid}");
        }
        soldier.Text = "41";
        Click("BattleStart");
        var world = game.World;
        Check(world.Fog == null, "Battle test started with fog");
        Check(world.Units.Count == 10101 && world.Units.Values.Count(u => u.Definition.Type == UnitType.Soldier) == 41,
            "Menu did not apply the chosen forces");
        var camera = game.GetNode<MapCamera>("Camera");
        await Capture("opening");
        var target = new Vector2(23.5f, 175.5f);
        var unit = world.Units.Values.First(u => u.OwnerId == 1);
        var origin = unit.Position;
        game.Orders.SelectMembers([unit.Id]);
        Check(game.Orders.Move(game.GetCanvasTransform() * camera.Projection.ToWorld(target), false, UnitOrderKind.Move),
            "Could not issue a move while paused");
        game._PhysicsProcess(0.05);
        Check(world.Tick == 0 && unit.Position == origin, "Battle started without unpausing");
        game._UnhandledInput(new InputEventKey { Keycode = Key.Space, Pressed = true });
        game._PhysicsProcess(0.05);
        Check(world.Tick == 1 && unit.Position != origin, "Queued move did not start on resume");
        game._UnhandledInput(new InputEventKey { Keycode = Key.Space, Pressed = true });
        game._Process(0);
        var hud = game.GetNode<MapHud>("Overlay/Hud");
        game._Input(new InputEventKey { Keycode = Key.F2, Pressed = true });
        Check(!hud.LanAvailable && !room.Opened, "Battle test exposed LAN controls");
        Check(hud.NavigateMap(HudTests.DeckPoint(GetViewport().GetVisibleRect().Size, 218, 172)) &&
            camera.Projection.ToLogical(camera.GlobalPosition).DistanceTo(new Vector2(165, 165)) < 1,
            "Minimap did not navigate beyond the original boundary");
        await Capture("horde");
        game.Orders.ClearSelection(); // With guards selected a left click now commands an attack.
        Unit ClickEnemy(UnitType type)
        {
            var enemy = world.Units.Values.Where(u => u.Definition.Type == type)
                .MinBy(u => u.Position.DistanceSquaredTo(new Vector2(100, 100)));
            var feet = camera.Projection.ToWorld(enemy.Position);
            camera.CenterOn(feet + Vector2.Down * 50);
            var screen = game.GetCanvasTransform() * (feet + Vector2.Up * (12 * UnitArt.Scale(type)));
            foreach (bool pressed in new[] { true, false })
                game._UnhandledInput(new InputEventMouseButton
                    { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = screen });
            game._Process(0);
            return enemy;
        }
        void Inspect(UnitType type)
        {
            var enemy = ClickEnemy(type);
            Check(game.Orders.InspectedEnemy == enemy && game.Orders.Selected.Count == 0 && world.Tick == 1,
                $"Failed to inspect {type} in a paused horde");
        }
        Inspect(UnitType.Walker);
        Inspect(UnitType.Giant);
        await Capture("enemy");
        game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
        Check(!camera.Projection.Isometric && camera.Projection.Pick(camera.Projection.ToWorld(new Vector2(199, 199)))
            == new Vector2I(199, 199), "Projection switch lost the map extent");
        Inspect(UnitType.Behemoth);
        var guards = world.Units.Values.Where(u => u.CanControl(1)).ToArray();
        game.Orders.SelectMembers(guards.Select(u => u.Id));
        int packets = 0;
        world.Resolved += (command, result) =>
        {
            if (command is MoveCommand { Kind: UnitOrderKind.AttackUnit } move &&
                move.UnitIds.Length <= 100 && result == CommandResult.Success) packets++;
        };
        var focus = ClickEnemy(UnitType.Behemoth);
        Check(world.Tick == 1 && packets == 0 && game.Orders.Selected.Count == 101 && unit.CurrentOrder == UnitOrderKind.Move,
            "A paused attack lost the army or interrupted the current move before resuming");
        game._UnhandledInput(new InputEventKey { Keycode = Key.Space, Pressed = true });
        game._PhysicsProcess(0.05);
        Check(packets == 2 && guards.All(u => u.Orders.TryPeek(out var order) && order.TargetUnitId == focus.Id),
            "A 101-unit attack did not resume in two commands locked to the same behemoth");
        game.QueueFree();
    }

    private static void MeasureCrowd()
    {
        var forces = new Dictionary<UnitType, int> { [UnitType.Soldier] = 100 };
        var world = BattleTestMap.Create(2026, UnitRules.Default, forces, out _);
        int behemoths = world.Units.Values.Count(u => u.Definition.Type == UnitType.Behemoth);
        int giants = world.Units.Values.Count(u => u.Definition.Type == UnitType.Giant);
        int planted = world.ZombieCount;
        // Measure a warmed simulation without turning machine-specific timing into a pass condition.
        for (int i = 0; i < 5; i++) world.Step();
        var elapsed = new double[120];
        long beforeBytes = GC.GetTotalAllocatedBytes(true);
        int collections = GC.CollectionCount(0);
        var total = Stopwatch.StartNew();
        for (int i = 0; i < elapsed.Length; i++)
        {
            long step = Stopwatch.GetTimestamp();
            world.Step();
            elapsed[i] = Stopwatch.GetElapsedTime(step).TotalMilliseconds;
        }
        total.Stop();
        long allocated = GC.GetTotalAllocatedBytes(true) - beforeBytes;
        Array.Sort(elapsed);
        GD.Print($"ZD_BATTLE_CROWD_OBSERVATION guards=100 roamers={planted} behemoths={behemoths} giants={giants} steps=120 p95_ms={elapsed[113]:F3} max_ms={elapsed[^1]:F3} total_ms={total.Elapsed.TotalMilliseconds:F1} allocated_bytes={allocated} gc0={GC.CollectionCount(0) - collections}");
    }
}
