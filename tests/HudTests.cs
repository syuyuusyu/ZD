using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;

public partial class HudTests : Node
{
    public override void _Ready()
    {
        string rulesPath = ProjectSettings.GlobalizePath($"user://hud-tests-{Guid.NewGuid():N}.json");
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        try
        {
            game.RulesPath = rulesPath;
            AddChild(game);
            ((Button)game.FindChild("Economy", true, false)).EmitSignal(Button.SignalName.Pressed);
            ((LineEdit)game.FindChild("MapSeed", true, false)).Text = "731";
            ((Button)game.FindChild("StartRandom", true, false)).EmitSignal(Button.SignalName.Pressed);
            Check(game.GetNode<MapCamera>("Camera").Projection.Extent == 216, "Default economy map size");
            Check(game.World.EconomyEnabled && game.World.Tick == 0, "Economy match did not start");
            TestHordeMarkers();
            TestCursors(game);
            TestResourceUsage(game.World.Economy(1));
            TestPauseAndBuildMenu(game);
            TestDayAndIncome(game);
            RemoveChild(game);
            game.Free();
            game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            game.RulesPath = rulesPath;
            AddChild(game);
            ((Button)game.FindChild("BuildingEconomy", true, false)).EmitSignal(Button.SignalName.Pressed);
            TestFacilities(game);
            GD.Print("ZD_HUD_OK");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_HUD_FAILED: ", error);
            GetTree().Quit(1);
        }
        finally
        {
            game.QueueFree();
            if (File.Exists(rulesPath)) File.Delete(rulesPath);
        }
    }

    private static void TestResourceUsage(EconomyStatus account)
    {
        Check(account.WorkersUsed == 5 && account.FoodUsed == 1 && account.EnergyUsed == 0,
            $"Starting resource usage was wrong: workers {account.WorkersUsed}, food {account.FoodUsed}, energy {account.EnergyUsed}");
    }

    private static void TestHordeMarkers()
    {
        var markers = new HordeMarkers();
        markers.Reset(200, 0, DefensePhase.Preparing, true);
        var positions = markers.Positions();
        Check(positions.Length == 1 && positions[0].Y < 10 && positions[0].X == 100,
            "North horde warning did not place one marker near the north side");

        markers.Reset(200, 4, DefensePhase.Preparing, true);
        positions = markers.Positions();
        Check(positions.Length == 2 && positions[0].Y < 10 && positions[1].Y > 190,
            "Two-front horde warning did not mark both sides");
        markers.Reset(200, 6, DefensePhase.Preparing, true);
        positions = markers.Positions();
        Check(positions.Length == 2 && positions[0].X > 190 && positions[1].X < 10 &&
            positions[0].Y == 100 && positions[1].Y == 100, "East-west warning did not mark both edges");
        markers.Reset(200, 5, DefensePhase.Preparing, true);
        Check(markers.Positions().Length == 4, "Four-front horde warning did not mark all sides");
        markers.Reset(200, 0, DefensePhase.Preparing, false);
        Check(markers.Positions().IsEmpty, "Unwarned preparation showed horde markers");

        var runner = UnitDefinition.For(UnitType.Runner);
        var pack = new Vector2(35.4f, 41.4f);
        markers.Reset(200, 0, DefensePhase.Fighting, false);
        markers.Track(new Unit(1, 0, pack, runner, true));
        markers.Track(new Unit(2, 0, pack + Vector2.Right, runner, false));
        markers.Track(new Unit(3, 0, pack + Vector2.Down, runner, true) { Health = 0 });
        Check(markers.Positions().IsEmpty, "Roamers, dead or lone assailants gave away a position");
        markers.Track(new Unit(4, 0, pack + Vector2.Left, runner, true));
        positions = markers.Positions();
        Check(positions.Length == 1 && positions[0].DistanceTo(pack) < 10 && positions[0] != pack,
            "Expected an approximate marker at the group, not the exact enemy position");
        var largerPack = new Vector2(156, 153);
        for (int i = 0; i < 3; i++)
            markers.Track(new Unit(5 + i, 0, largerPack + Vector2.Down * i, runner, true));
        positions = markers.Positions();
        Check(positions.Length == 1 && positions[0].DistanceTo(largerPack) < 10,
            "Single-front marker missed the denser group");

        markers.Reset(200, 5, DefensePhase.Fighting, false);
        int id = 0;
        foreach (var front in new[] { Vector2.Up, Vector2.Right, Vector2.Down, Vector2.Left })
        {
            var point = new Vector2(103, 103) + front * 70;
            markers.Track(new Unit(++id, 0, point, runner, true));
            markers.Track(new Unit(++id, 0, point + Vector2.Right, runner, true));
        }
        Check(markers.Positions().Length == 4, "Fighting markers merged distant fronts");
        markers.Reset(200, 6, DefensePhase.Fighting, false);
        foreach (int x in new[] { 22, 23, 172, 173 })
            markers.Track(new Unit(++id, 0, new Vector2(x, 85), runner, true));
        positions = markers.Positions();
        Check(positions.Length == 2 && positions[0].X > 150 && positions[1].X < 50,
            "East-west groups in the same northern half merged");
        markers.Reset(200, 0, DefensePhase.Fighting, false);
        pack += new Vector2(40, 50);
        markers.Track(new Unit(1, 0, pack, runner, true));
        markers.Track(new Unit(4, 0, pack + Vector2.Left, runner, true));
        positions = markers.Positions();
        Check(positions.Length == 1 && positions[0].DistanceTo(pack) < 10, "Marker did not follow the horde");
        markers.Reset(200, 0, DefensePhase.Preparing, false);
        Check(markers.Positions().IsEmpty, "Horde markers remained after the wave ended");
    }

    private static void TestCursors(Main game)
    {
        var hud = game.GetNode<MapHud>("Overlay/Hud");
        var world = game.World;
        var hq = world.Buildings[world.BaseId];
        var atlas = GD.Load<Texture2D>("res://assets/hud/cursors.svg");
        Check(atlas.GetSize() == new Vector2(40 * Enum.GetValues<MapHud.CursorIcon>().Length, 40),
            "Missing cursor artwork");
        hud.UpdateBuild(0, null, CommandResult.Outside, hq);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Building &&
            hud.CursorFor(true, true) == MapHud.CursorIcon.Select, "Drag should override building hover");
        hud.UpdateCommands(CommandMode.ForceMove, world, game.Orders);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Move, "Move cursor");
        hud.UpdateCommands(CommandMode.AttackMove, world, game.Orders);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Attack &&
            hud.CursorFor(false, false) == MapHud.CursorIcon.Select, "Attack cursor should stop at the HUD");
        hud.UpdateCommands(CommandMode.Build, world, game.Orders);
        hud.UpdateBuild(0, BuildingDefinition.Wall, CommandResult.Occupied, hq);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Blocked, "Blocked building cursor");
        hud.UpdateBuild(0, BuildingDefinition.Wall, CommandResult.Success, null);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Place, "Valid building cursor");
        game._Process(0);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Select, "Normal cursor not restored");
    }

    private static void TestPauseAndBuildMenu(Main game)
    {
        void Key(Key key)
        {
            game._UnhandledInput(new InputEventKey { Keycode = key, Pressed = true });
            game._UnhandledInput(new InputEventKey { Keycode = key, Pressed = false });
        }

        game.Orders.ClearSelection();
        int beforeExitMenu = game.World.Tick;
        Key(Godot.Key.Escape);
        var exitMenu = (CanvasLayer)game.FindChild("ExitMenu", true, false);
        Check(exitMenu.Visible, "Escape with no selection did not open the exit menu");
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforeExitMenu, "Simulation advanced while the exit menu was open");
        game._Input(new InputEventKey { Keycode = Godot.Key.Escape, Pressed = true });
        Check(!exitMenu.Visible, "Escape did not dismiss the open exit menu");
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforeExitMenu + 1, "Dismissing the exit menu did not resume simulation");
        Key(Godot.Key.Escape);
        Check(exitMenu.Visible, "Escape did not reopen the exit menu during play");
        ((Button)game.FindChild("ExitResume", true, false)).EmitSignal(Button.SignalName.Pressed);
        Check(!exitMenu.Visible, "Exit-menu resume did not close the menu");
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforeExitMenu + 2, "Exit-menu resume did not continue simulation");

        var hud = game.GetNode<MapHud>("Overlay/Hud");
        int beforePause = game.World.Tick;
        Key(Godot.Key.Space);
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforePause, "Space did not pause simulation time");

        Key(Godot.Key.B);
        Check(Mode(game) == CommandMode.BuildMenu && hud.BuildPage == 0 &&
            Field<BuildingDefinition>(game, "_tool") == null,
            "B entered placement mode before a building was selected");
        TestBuildMenuSelection(game);
        Key(Godot.Key.Key5);
        Check(Mode(game) == CommandMode.BuildMenu && hud.BuildPage == 5 &&
            Field<BuildingDefinition>(game, "_tool") == null,
            "Opening a build category entered placement mode before selecting a building");
        TestBuildMenuSelection(game);
        Key(Godot.Key.Key1);
        var tool = Field<BuildingDefinition>(game, "_tool");
        Check(tool?.Kind == BuildingKind.Barracks && Mode(game) == CommandMode.Build,
            "Selecting a barracks did not enter placement mode");
        Check(game.World.Tick == beforePause, "Building menu advanced simulation while paused");

        Key(Godot.Key.Escape);
        Check(Mode(game) == CommandMode.BuildMenu && hud.BuildPage == 5 &&
            Field<BuildingDefinition>(game, "_tool") == null && !exitMenu.Visible,
            "First Escape did not clear the selected building while paused");
        Key(Godot.Key.Escape);
        Check(Mode(game) == CommandMode.BuildMenu && hud.BuildPage == 0,
            "Second Escape did not return to build categories while paused");
        Key(Godot.Key.Escape);
        Check(Mode(game) == CommandMode.Normal, "Third Escape did not close the build menu");
        Check(game.World.Tick == beforePause, "Returning through the build menu advanced simulation");

        TestUnexploredWall(game, Key);
        Key(Godot.Key.Space);
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforePause + 1, "Space did not resume simulation time");

        int beforeButton = game.World.Tick;
        var view = hud.GetViewportRect().Size;
        var pausePoint = new Vector2(view.X / 2 - 218 * MapHud.ScaleFor(view), 40 * MapHud.ScaleFor(view));
        Check(!hud.InCommandBar(new Vector2(10, 10)), "Top-left should be clear");
        var camera = game.GetNode<MapCamera>("Camera");
        var top = new Vector2(view.X / 2, 1);
        Check(hud.InCommandBar(top), "Expected the clock at the top edge");
        var start = camera.GlobalPosition;
        camera._Input(new InputEventMouseMotion { Position = top });
        camera._Process(0.05);
        Check(camera.GlobalPosition.Y < start.Y, "The clock blocked upward edge scrolling");
        var afterScroll = camera.GlobalPosition;
        camera._Input(new InputEventMouseMotion { Position = new Vector2(top.X, 16) });
        camera._Process(0.05);
        Check(camera.GlobalPosition.IsEqualApprox(afterScroll), "Scrolling continued outside the top edge");
        camera.ResetPointer();
        camera.CenterOn(start);
        Check(hud.BarSlot(pausePoint, CommandMode.Normal) == 106, "Missing pause button");
        Click(game, pausePoint);
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforeButton, "Top-center pause button did not pause simulation time");
        Click(game, pausePoint);
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforeButton + 1, "Top-center pause button did not resume simulation time");

        TestPausedPlacement(game, Key);
    }

    private static void TestBuildMenuSelection(Main game)
    {
        var hud = game.GetNode<MapHud>("Overlay/Hud");
        int page = hud.BuildPage;
        var units = game.World.Units.Values.Where(unit => unit.OwnerId == 1).OrderBy(unit => unit.Id).Take(2).ToArray();
        Check(units.Length == 2, "Build-menu drag fixture requires two friendly guards");
        var camera = game.GetNode<MapCamera>("Camera");
        int tick = game.World.Tick;
        int buildingCount = game.World.Buildings.Count;

        void DragSelect(Unit unit, MouseButton button)
        {
            var center = camera.Projection.ToWorld(unit.Position);
            camera.CenterOn(center);
            var screen = game.GetCanvasTransform() * center;
            var start = screen - new Vector2(14, 12);
            var end = screen + new Vector2(14, 12);
            game._UnhandledInput(new InputEventMouseButton
                { Position = start, ButtonIndex = button, Pressed = true });
            game._UnhandledInput(new InputEventMouseMotion { Position = end });
            Check(game.Orders.SelectionBox.HasValue,
                $"{button} drag did not show a selection box from the build menu");
            game._UnhandledInput(new InputEventMouseButton
                { Position = end, ButtonIndex = button, Pressed = false });
            Check(Mode(game) == CommandMode.BuildMenu && hud.BuildPage == page &&
                game.Orders.Selected.Contains(unit.Id) && !unit.Destination.HasValue &&
                unit.CurrentOrder == null && game.World.Buildings.Count == buildingCount && game.World.Tick == tick,
                $"{button} drag did not select a guard without issuing a world command");
        }

        DragSelect(units[0], MouseButton.Right);
        DragSelect(units[1], MouseButton.Right);
        DragSelect(units[0], MouseButton.Left);
    }

    private static void TestUnexploredWall(Main game, Action<Key> key)
    {
        var world = game.World;
        var camera = game.GetNode<MapCamera>("Camera");
        var hud = game.GetNode<MapHud>("Overlay/Hud");
        var balance = world.Economy(1);
        var initialCenter = camera.GlobalPosition;
        int tick = world.Tick;
        int span = world.MapExtent / 3;
        var origin = (from y in Enumerable.Range(span, span)
                      from x in Enumerable.Range(span, span)
                      let cell = new Vector2I(x, y)
                      where !world.Fog.IsExplored(cell) &&
                          world.CheckPlacement(1, BuildingKind.Tent, cell) == CommandResult.NoCoverage &&
                          world.CheckPlacement(1, BuildingKind.Wall, cell) == CommandResult.Success
                      select cell).First();
        key(Godot.Key.B);
        key(Godot.Key.Key6);
        key(Godot.Key.Key1);
        var point = camera.Projection.ToWorld((Vector2)origin + Vector2.One * 0.5f);
        camera.CenterOn(point);
        var screen = game.GetCanvasTransform() * point;
        camera._Input(new InputEventMouseMotion { Position = screen });
        game._Process(0);
        Check(Field<BuildingDefinition>(hud, "_tool")?.Kind == BuildingKind.Wall &&
            Field<CommandResult>(hud, "_placement") == CommandResult.Success &&
            !world.Fog.IsExplored(origin), "Wall preview blocked or revealed the unexplored cell");
        Click(game, screen);
        Check(world.Fog.IsVisible(origin) && world.Buildings.Values.Any(site =>
            site.Origin == origin && site.Definition.IsWall && site.ProgressTicks == 0),
            "Clicking an unexplored cell while paused did not place a wall and reveal it");
        foreach (bool pressed in new[] { true, false })
            game._UnhandledInput(new InputEventMouseButton
                { ButtonIndex = MouseButton.Right, Pressed = pressed, Position = screen });
        Check(Mode(game) == CommandMode.Normal && hud.BuildPage == 0 &&
            Field<BuildingDefinition>(game, "_tool") == null && game.Orders.DragStart == null &&
            game.SelectedBuildings.Count == 0,
            "A single right-click after placing a wall did not return to selection mode");
        key(Godot.Key.X);
        Check(world.Tick == tick && world.Economy(1) == balance && world.Buildings.Count == 1 &&
            world.Fog.IsExplored(origin) && !world.Fog.IsVisible(origin),
            "Cancelling the wall did not restore funds and leave remembered terrain");
        camera.ResetPointer();
        camera.CenterOn(initialCenter);
    }

    private static void TestPausedPlacement(Main game, Action<Key> key)
    {
        var world = game.World;
        var camera = game.GetNode<MapCamera>("Camera");
        int tick = world.Tick;
        var beforeEconomy = world.Economy(1);
        var cost = EconomyRules.Building(BuildingKind.Tent).Cost;
        var origin = FindPausedBuildable(world);
        var outOfSight = origin + new Vector2I(5, 0);
        var mover = world.Units.Values.First(unit => unit.OwnerId == 1);
        var start = mover.Position;
        key(Godot.Key.Space);
        game._PhysicsProcess(0.05);
        Check(world.Tick == tick, "Pausing before construction advanced the simulation");

        game.Orders.SelectMembers([mover.Id]);
        game.Orders.MoveTo(start + new Vector2(5, 0), false, UnitOrderKind.Move);
        Check(!mover.Destination.HasValue, "A paused move command executed before resuming");

        key(Godot.Key.B);
        key(Godot.Key.Key1);
        key(Godot.Key.Key1);
        Check(Field<BuildingDefinition>(game, "_tool")?.Kind == BuildingKind.Tent,
            "Paused build input did not select a tent");
        var point = camera.Projection.ToWorld((Vector2)origin + Vector2.One * 0.5f);
        camera.CenterOn(point);
        var placement = game.GetCanvasTransform() * point;
        Click(game, placement);

        var site = world.Buildings.Values.SingleOrDefault(building =>
            building.OwnerId == 1 && building.Origin == origin && building.Definition.Kind == BuildingKind.Tent);
        Check(site != null && site.ProgressTicks == 0 && world.Tick == tick,
            "Paused placement did not immediately occupy the site without advancing construction");
        var afterEconomy = world.Economy(1);
        Check(afterEconomy.Gold == beforeEconomy.Gold - cost.Gold &&
            afterEconomy.Wood == beforeEconomy.Wood - cost.Wood &&
            afterEconomy.Stone == beforeEconomy.Stone - cost.Stone &&
            afterEconomy.Iron == beforeEconomy.Iron - cost.Iron,
            "Paused placement did not immediately charge the tent cost");
        Check(world.Fog.IsVisible(outOfSight), "A paused construction did not immediately provide its local vision");
        game._Process(0);
        var hud = game.GetNode<MapHud>("Overlay/Hud");
        Check(Field<EconomyStatus>(hud, "_economy") == afterEconomy, "Paused HUD kept the prior balance");

        camera._Input(new InputEventMouseMotion { Position = placement });
        key(Godot.Key.X);
        Check(!world.Buildings.ContainsKey(site.Id) &&
            world.CheckPlacement(1, BuildingKind.Tent, origin) == CommandResult.Success,
            "Cancelling a paused tent did not immediately free its footprint");
        var afterCancel = world.Economy(1);
        Check(afterCancel == beforeEconomy, "Cancelling a paused tent did not refund its full cost immediately");
        Check(!world.Fog.IsVisible(outOfSight) && world.Fog.IsExplored(outOfSight),
            "Cancelling a paused tent did not restore the prior explored fog state");
        game._Process(0);
        Check(Field<EconomyStatus>(hud, "_economy") == afterCancel,
            "Paused HUD did not show the refunded balance immediately");

        key(Godot.Key.X);
        Check(world.Economy(1) == afterCancel && world.Buildings.Count == 1,
            "Repeating cancel on an empty paused site refunded resources or left a tent");
        Click(game, placement);
        site = world.Buildings.Values.SingleOrDefault(building =>
            building.OwnerId == 1 && building.Origin == origin && building.Definition.Kind == BuildingKind.Tent);
        Check(site != null && site.ProgressTicks == 0 && world.Economy(1) == afterEconomy &&
            world.Fog.IsVisible(outOfSight),
            "A cancelled paused tent could not be rebuilt with its occupancy and vision");
        game._Process(0);
        Check(Field<EconomyStatus>(hud, "_economy") == afterEconomy,
            "Paused HUD did not show the rebuilt tent cost immediately");

        key(Godot.Key.Escape);
        Check(Field<BuildingDefinition>(game, "_tool") == null && world.Buildings.ContainsKey(site.Id),
            "Exiting the build tool removed the paused construction site");
        key(Godot.Key.Key1);
        Click(game, placement);
        Check(world.Economy(1) == afterEconomy && mover.Position == start && !mover.Destination.HasValue &&
            world.Buildings.Count == 2,
            "Clicking the occupied tile again submitted a duplicate tent");

        var guard = world.Units.Values.First(unit => unit.CanControl(1) && unit != mover);
        var center = UnitView.DisplayFeet(world, guard, camera.Projection, game.Orders.DisplayFraction) + Vector2.Up * 8;
        camera.CenterOn(center);
        var target = game.GetCanvasTransform() * center;
        var padding = Vector2.One * 6;
        game._UnhandledInput(new InputEventMouseButton
            { Position = target - padding, ButtonIndex = MouseButton.Right, Pressed = true });
        game._UnhandledInput(new InputEventMouseMotion { Position = target + padding });
        Check(Mode(game) == CommandMode.Normal && game.Orders.SelectionBox.HasValue,
            "Right-dragging out of build mode did not immediately show the selection box");
        game._UnhandledInput(new InputEventMouseButton
            { Position = target + padding, ButtonIndex = MouseButton.Right, Pressed = false });
        Check(game.Orders.Selected.Contains(guard.Id) && !game.Orders.Selected.Contains(mover.Id) &&
            game.Orders.DragStart == null && world.Buildings.ContainsKey(site.Id),
            "Right-dragging after placement did not select the new guard and preserve the site");
        key(Godot.Key.Space);
        game._PhysicsProcess(0.05);
        Check(world.Tick == tick + 1 && mover.Destination.HasValue && site.ProgressTicks == 1 &&
            world.Buildings.Count == 2 && world.Economy(1).Gold == afterEconomy.Gold,
            "Resuming did not execute the queued move and advance exactly one tent worksite");
        key(Godot.Key.Space);
        game.Orders.Manage(BuildAction.Cancel, site.Id);
        Check(!world.Buildings.ContainsKey(site.Id) && world.Economy(1) == beforeEconomy &&
            !world.Fog.IsVisible(outOfSight), "Paused cancellation did not free the site, refund or revoke sight");
        key(Godot.Key.Space);
    }

    private static Vector2I FindPausedBuildable(UnitWorld world)
    {
        for (int y = 0; y < world.MapExtent; y++)
        for (int x = 0; x < world.MapExtent - 5; x++)
        {
            var origin = new Vector2I(x, y);
            var farEdge = origin + new Vector2I(5, 0);
            if (world.Fog.IsVisible(origin) && !world.Fog.IsVisible(farEdge) &&
                world.CheckPlacement(1, BuildingKind.Tent, origin) == CommandResult.Success &&
                Enumerable.Range(2, 3).All(dx => TestMap.IsBuildable(world.TerrainAt(origin + Vector2I.Right * dx))))
                return origin;
        }
        throw new Exception("No legal tent site with an unseen vision edge");
    }

    private static void TestDayAndIncome(Main game)
    {
        var world = game.World;
        var initial = world.Economy(1);
        Check(initial.GoldRate > 0, "Expected positive starting income");
        for (int payment = 1; payment <= 3; payment++)
        {
            int tick = payment * 30 * UnitWorld.TicksPerSecond;
            for (int i = world.Tick; i < tick - 1; i++) game._PhysicsProcess(0.05);
            Check(MapHud.DisplayedDay(world.Tick) == 1 &&
                world.Economy(1).Gold == initial.Gold + (payment - 1) * initial.GoldRate,
                $"Early day change or gold payment before tick {tick}");
            game._PhysicsProcess(0.05);
            Check(world.Tick == tick && MapHud.DisplayedDay(tick) == (payment == 3 ? 2 : 1) &&
                world.Economy(1).Gold == initial.Gold + payment * initial.GoldRate,
                $"Wrong day or gold payment at tick {tick}");
        }
    }

    private static void TestFacilities(Main game)
    {
        var world = game.World;
        world.SetFreeBuild(true);
        world.FillDeveloperStock();
        var camera = game.GetNode<MapCamera>("Camera");
        camera.MakeCurrent();
        var size = game.GetViewportRect().Size;
        var hud = game.GetNode<MapHud>("Overlay/Hud");
        void Press(Key key, bool shift = false) => game._UnhandledInput(
            new InputEventKey { Keycode = key, Pressed = true, ShiftPressed = shift });
        void Select(Building b)
        {
            var center = camera.Projection.ToWorld((Vector2)b.Origin + Vector2.One * b.Definition.Size / 2);
            camera.CenterOn(center);
            Click(game, game.GetCanvasTransform() * center);
            Check(game.SelectedBuildings.SetEquals([b.Id]), "Building click failed");
        }

        var origin = new Vector2I(67, 68);
        game.Orders.Place(BuildingKind.Workshop, origin);
        game._PhysicsProcess(0.05);
        var workshop = world.Buildings.Values.Single(b => b.Origin == origin);
        Select(workshop);
        Press(Key.Space, true);
        game._PhysicsProcess(0.05);
        Check(workshop.Paused && world.Tick == 2, "Shift+Space must pause just the worksite");
        Click(game, Cell(size, 0));
        world.SetInstantProduction(true);
        game._PhysicsProcess(0.05);
        Check(workshop.Complete, "Site resume click failed");
        game.Orders.Place(BuildingKind.Barracks, new Vector2I(72, 68));
        game._PhysicsProcess(0.05);
        world.SetInstantProduction(false);
        var barracks = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Barracks);
        Click(game, Cell(size, 0));
        Press(Key.W);
        game._PhysicsProcess(0.05);
        Check(workshop.Jobs.SequenceEqual([Product.Farms, Product.Snipers]), "Workshop click and hotkey");
        Click(game, DeckPoint(size, 980, 42));
        game._PhysicsProcess(0.05);
        Check(workshop.Jobs.SequenceEqual([Product.Farms]), "Cancel removed the wrong job");
        workshop.Health -= 10;
        Check(hud.ProductionKey(3, out var fourth) == ProductionAction.Queue && hud.RepairKey == Key.Y,
            "A damaged workshop must keep R for research and show Y for repair");
        Press(Key.R);
        game._PhysicsProcess(0.05);
        Check(workshop.Jobs.SequenceEqual([Product.Farms, fourth]) && hud.ShowRepair,
            "R should queue research without repairing the workshop");
        Press(Key.Y);
        game._PhysicsProcess(0.05);
        Check(workshop.Health == workshop.Definition.MaxHealth && workshop.Jobs.SequenceEqual([Product.Farms, fourth]),
            "Y should repair the workshop without changing its queue");

        int repairAllCommands = 0;
        world.BuildResolved += (command, result) =>
        {
            if (command.Action == BuildAction.RepairAll)
            {
                Check(command.PlayerId == 1 && result == CommandResult.Success,
                    "Global repair command did not succeed for the local player");
                repairAllCommands++;
            }
        };
        var headquarters = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Headquarters);
        headquarters.Health -= 20;
        workshop.Health -= 10;
        Press(Key.Escape);
        Check(game.SelectedBuildings.Count == 0, "Escape did not clear the workshop before global repair");
        var globalRepairPoint = DeckPoint(size, 1160, 108);
        Check(hud.BarSlot(globalRepairPoint, CommandMode.Normal) == 109,
            "Global repair was not available with no building selected");
        Click(game, globalRepairPoint);
        game._PhysicsProcess(0.05);
        Check(headquarters.Health == headquarters.Definition.MaxHealth &&
            workshop.Health == workshop.Definition.MaxHealth && repairAllCommands == 1 &&
            game.SelectedBuildings.Count == 0,
            "Global repair did not repair all damaged buildings exactly once without selecting a building");

        headquarters.Health -= 20;
        workshop.Health -= 10;
        Select(workshop);
        var singleRepairPoint = DeckPoint(size, 1160, 172);
        Check(hud.BarSlot(globalRepairPoint, CommandMode.Normal) == 109 &&
            hud.BarSlot(singleRepairPoint, CommandMode.Normal) == 107,
            "Global and selected-building repair buttons conflicted");
        Click(game, singleRepairPoint);
        game._PhysicsProcess(0.05);
        Check(workshop.Health == workshop.Definition.MaxHealth && headquarters.Health < headquarters.Definition.MaxHealth &&
            repairAllCommands == 1 && game.SelectedBuildings.SetEquals([workshop.Id]),
            "Single-building repair affected other buildings or cleared the selection");
        Click(game, globalRepairPoint);
        game._PhysicsProcess(0.05);
        Check(headquarters.Health == headquarters.Definition.MaxHealth && repairAllCommands == 2 &&
            game.SelectedBuildings.SetEquals([workshop.Id]),
            "Global repair with a building selected did not retain the selection");
        Press(Key.F1);
        camera.CenterOn(camera.Projection.ToWorld((barracks.Center + workshop.Center) / 2));
        Vector2 Screen(Building site) => game.GetCanvasTransform() * camera.Projection.ToWorld(site.Center);
        game._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true,
            Position = Screen(barracks) + Vector2.One * 5 });
        game._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false,
            Position = Screen(workshop) - Vector2.One * 5 });
        Check(game.SelectedBuildings.SetEquals([barracks.Id, workshop.Id]) &&
            hud.ProductionKey(0, out var trainingProduct) == ProductionAction.Queue && trainingProduct == Product.Ranger,
            "Reverse drag from barracks should select both facilities and show training");
        Press(Key.Tab);
        Check(game.ActiveBuildingKind == BuildingKind.Workshop &&
            hud.ProductionKey(0, out var researchProduct) == ProductionAction.Queue && researchProduct == Product.Farms,
            "Tab should immediately switch the command deck to research");
        Press(Key.Tab);
        Check(game.ActiveBuildingKind == BuildingKind.Barracks && game.SelectedBuildings.SetEquals([barracks.Id, workshop.Id]),
            "Tab did not cycle back to barracks with the full selection");
        Click(game, Cell(size, 0));
        Press(Key.Q);
        game._PhysicsProcess(0.05);
        Check(barracks.Jobs.SequenceEqual([Product.Ranger, Product.Ranger]), "Repeated training did not queue");
        int training = barracks.WorkTicks, research = workshop.WorkTicks;
        Press(Key.Space);
        void RightClick(Vector2 logical)
        {
            var screen = game.GetCanvasTransform() * camera.Projection.ToWorld(logical);
            foreach (bool pressed in new[] { true, false })
                game._UnhandledInput(new InputEventMouseButton
                    { ButtonIndex = MouseButton.Right, Pressed = pressed, Position = screen });
        }
        var rally = barracks.Center + new Vector2(2.25f, -3.5f);
        RightClick(rally);
        Check(barracks.RallyPoint?.IsEqualApprox(rally) == true && workshop.RallyPoint == null,
            "Paused right-click did not set the active barracks rally point");
        Press(Key.Tab);
        RightClick(barracks.Center);
        Check(barracks.RallyPoint?.IsEqualApprox(rally) == true, "The workshop panel changed the barracks rally point");
        Press(Key.Tab);
        Press(Key.F1);
        camera.CenterOn(camera.Projection.ToWorld(barracks.Center));
        rally = barracks.Center + new Vector2(-3.5f, -2.25f);
        RightClick(rally);
        Check(barracks.RallyPoint?.IsEqualApprox(rally) == true, "Changing projection broke rally placement");
        game.Orders.SelectMembers([world.Units.Values.First(u => u.CanControl(1)).Id]);
        RightClick(barracks.Center);
        Check(barracks.RallyPoint?.IsEqualApprox(rally) == true, "Mixed selection changed rally instead of ordering troops");
        game.Orders.ClearSelection();
        RightClick(barracks.Center);
        Check(barracks.RallyPoint == null && barracks.WorkTicks == training, "Right-click on self did not clear rally");
        Press(Key.F1);
        Click(game, DeckPoint(size, 1160, 48));
        Click(game, Cell(size, 5));
        Check(hud.BuildPage == 6 && hud.BuildChoice(7) == 0 &&
            hud.BuildChoice(8) == 47 && hud.BuildChoice(9) == 48 &&
            hud.BuildChoice(10) == 45 && hud.BuildChoice(11) == 46,
            "Defense category or trap and scouting slots");
        Press(Key.Key9);
        Check(Field<BuildingDefinition>(game, "_tool")?.Kind == BuildingKind.WoodenTrap, "9 did not select wood traps");
        Press(Key.Key0);
        Check(Field<BuildingDefinition>(game, "_tool")?.Kind == BuildingKind.IronTrap, "0 did not select iron traps");
        Press(Key.Escape);
        Check(hud.BarSlot(globalRepairPoint, CommandMode.Build) == 109 &&
            hud.BarSlot(DeckPoint(size, 1160, 172), CommandMode.Build) == 103,
            "Build-menu back action did not move below the global repair row");
        Click(game, DeckPoint(size, 1160, 172));
        Check(hud.BuildPage == 0, "Global back did not return to categories");
        Click(game, Cell(size, 6));
        Check(hud.BuildPage == 7 && hud.BuildChoice(0) == 40 && hud.BuildChoice(4) == 44,
            "Category 7 did not expose the five wonder build slots");
        Click(game, Cell(size, 0));
        Check(Field<BuildingDefinition>(game, "_tool")?.Kind == BuildingKind.CrystalPalace,
            "First wonder build hotkey did not select the Crystal Palace");
        Press(Key.Escape);
        Press(Key.Escape);
        Check(hud.BuildPage == 0 && Field<BuildingDefinition>(game, "_tool") == null,
            "Leaving the wonder menu did not clear the preview and return to categories");
        Press(Key.B);
        game._PhysicsProcess(0.05);
        Check(game.SelectedBuildings.Contains(barracks.Id) && training == barracks.WorkTicks &&
            research == workshop.WorkTicks, "Paused navigation lost selection or advanced queues");
        Press(Key.Space);
        game._PhysicsProcess(0.05);
        Check(barracks.WorkTicks == training + 1 && workshop.WorkTicks == research + 1, "Queues failed to resume");
        world.RemoveBuilding(barracks);
        game._PhysicsProcess(0.05);
        Check(game.ActiveBuildingKind == BuildingKind.Workshop && game.SelectedBuildings.SetEquals([workshop.Id]) &&
            hud.ProductionKey(0, out var fallback) == ProductionAction.Queue && fallback == Product.Farms,
            "Destroying the active building left a stale command deck");

        world.SetInstantProduction(true);
        var foundryOrigin = FindBuildable(world, BuildingKind.Foundry);
        game.Orders.Place(BuildingKind.Foundry, foundryOrigin);
        game._PhysicsProcess(0.05);
        var foundry = world.Buildings.Values.Single(b => b.Origin == foundryOrigin &&
            b.Definition.Kind == BuildingKind.Foundry);
        Select(foundry);
        Check(EconomyRules.ProductsFor(BuildingKind.Foundry).Length == 12 &&
            hud.ProductionKey(9, out var tenthResearch) == ProductionAction.Queue &&
            tenthResearch == Product.AtlasConverter &&
            hud.ProductionKey(10, out var eleventhResearch) == ProductionAction.Queue &&
            eleventhResearch == Product.RadarTowers &&
            hud.ProductionKey(11, out var twelfthResearch) == ProductionAction.Queue &&
            twelfthResearch == Product.IronTraps, "Foundry research slots shifted");
        world.SetInstantProduction(false);
        world.IndustryTestSetTech(1, Product.StoneWorkshops);
        world.IndustryTestSetTech(1, Product.Foundries);
        world.IndustryTestSetStock(EconomyRules.Item(Product.AtlasConverter).Cost);
        Press(Key.X);
        game._PhysicsProcess(0.05);
        Check(foundry.Jobs.Contains(Product.AtlasConverter),
            "X did not queue the tenth Foundry research action");
        world.IndustryTestSetStock(EconomyRules.Item(Product.RadarTowers).Cost);
        Click(game, Cell(size, 10));
        game._PhysicsProcess(0.05);
        Check(foundry.Jobs.Contains(Product.RadarTowers),
            "The eleventh Foundry research action was not available from its command slot");
        Select(workshop);
        world.IndustryTestSetStock(EconomyRules.Item(Product.ObserverResearch).Cost);
        Press(Key.D);
        game._PhysicsProcess(0.05);
        Check(workshop.Jobs.Contains(Product.ObserverResearch) && world.Economy(1).Gold == 0,
            "D did not queue paid Observer research in the wood workshop");
        world.IndustryTestSetStock(EconomyRules.Item(Product.LookoutTowers).Cost);
        Press(Key.Z);
        game._PhysicsProcess(0.05);
        Check(workshop.Jobs.Contains(Product.LookoutTowers), "Z did not queue lookout research");
        world.SetInstantProduction(true);
        for (int i = 0; i < 4; i++) game._PhysicsProcess(0.05);
        Check(world.Economy(1).Unlocked(Product.LookoutTowers) && world.Economy(1).Unlocked(Product.RadarTowers),
            "Completed scouting research did not unlock both towers");
        world.IndustryTestSetStock(EconomyRules.Item(Product.WoodenTraps).Cost);
        Press(Key.X);
        game._PhysicsProcess(0.05);
        Check(world.Economy(1).Unlocked(Product.WoodenTraps), "Workshop X did not research wooden traps");
        Select(foundry);
        world.IndustryTestSetStock(EconomyRules.Item(Product.IronTraps).Cost);
        Check(hud.EconomyActionAt(Cell(size, 11), out var trap) == ProductionAction.Queue && trap == Product.IronTraps,
            "Twelfth foundry button did not target iron traps");
        Press(Key.G);
        game._PhysicsProcess(0.05);
        Check(world.Economy(1).Unlocked(Product.IronTraps), "Foundry G did not research iron traps");
    }

    private static Vector2I FindBuildable(UnitWorld world, BuildingKind kind)
    {
        for (int y = 0; y < TestMap.Size; y++)
        for (int x = 0; x < TestMap.Size; x++)
        {
            var origin = new Vector2I(x, y);
            if (world.CheckPlacement(1, kind, origin) == CommandResult.Success) return origin;
        }
        throw new Exception($"No legal location found for {kind}");
    }

    // The expected centers come from the 1600-wide design, independently of HUD hit testing.
    internal static Vector2 DeckPoint(Vector2 size, float x, float y)
    {
        return new Vector2(size.X / 2, size.Y) + new Vector2(x - 800, y - 222) * MapHud.ScaleFor(size);
    }

    internal static Vector2 Cell(Vector2 size, int index) =>
        DeckPoint(size, 1309 + index % 4 * 77, 47 + index / 4 * 64);

    private static void Click(Main game, Vector2 point)
    {
        game._UnhandledInput(new InputEventMouseButton
        {
            Position = point, ButtonIndex = MouseButton.Left, Pressed = true
        });
        game._UnhandledInput(new InputEventMouseButton
        {
            Position = point, ButtonIndex = MouseButton.Left, Pressed = false
        });
    }

    private static CommandMode Mode(Main game) => Field<CommandMode>(game, "_mode");

    private static T Field<T>(Node game, string name)
    {
        var field = game.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new Exception($"{game.GetType().Name} field {name} was not found");
        return (T)field.GetValue(game);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
