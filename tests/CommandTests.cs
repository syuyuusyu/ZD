using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class CommandTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override void _Ready()
    {
        try
        {
            TestOrders();
            TestPatrolOrders();
            TestPausedOrders();
            TestStopWaiting();
            TestControls();
            TestEnemyInspection();
            TestBuildingSelection();
            GD.Print("ZD_COMMANDS_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_COMMANDS_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestOrders()
    {
        var world = new UnitWorld(new TestMap());
        var unit = world.Spawn(1, new Vector2(62.5f, 82.5f));
        var teammate = world.Spawn(1, new Vector2(65.5f, 86.5f));
        var enemy = world.Spawn(2, new Vector2(68.5f, 86.5f));
        var stops = new List<bool>();
        world.StopResolved += (_, accepted) => stops.Add(accepted);
        var first = new Vector2(65.5f, 82.5f);
        var second = new Vector2(70.5f, 82.5f);
        world.Enqueue(new MoveCommand(1, 1, [unit.Id], first));
        world.Enqueue(new MoveCommand(1, 2, [unit.Id], second, true, UnitOrderKind.ForceMove));
        world.Enqueue(new MoveCommand(1, 3, [teammate.Id], new Vector2(75.5f, 86.5f)));
        world.Step();
        Check(unit.CurrentOrder == UnitOrderKind.Move && unit.Destination == first, "First mixed waypoint");
        for (int i = 0; i < 100 && unit.CurrentOrder == UnitOrderKind.Move; i++) world.Step();
        Check(unit.CurrentOrder == UnitOrderKind.ForceMove && unit.Destination == second, "Forced waypoint");
        world.Enqueue(new MoveCommand(1, 4, [unit.Id], new Vector2(74.5f, 82.5f), true));
        world.Step();

        int[] ids = [unit.Id, unit.Id, enemy.Id, -1];
        world.Enqueue(new StopCommand(1, 5, ids));
        ids[0] = teammate.Id;
        ids[1] = teammate.Id;
        world.Enqueue(new StopCommand(1, 5, [teammate.Id]));
        world.Enqueue(new StopCommand(2, 1, [unit.Id]));
        world.Step();
        Check(stops.SequenceEqual([true, false, false]), "Stop validation and duplicate sequence");
        Check(unit.CurrentOrder == null && unit.Destination == null && !unit.Waiting, "Stop retained orders");
        Check(teammate.CurrentOrder == UnitOrderKind.Move && enemy.CurrentOrder == null, "Stop affected other units");
        var stopped = unit.Position;
        for (int i = 0; i < 100; i++) world.Step();
        Check(unit.Position == stopped && unit.CurrentOrder == null, "Stopped queue resumed");

        world.Enqueue(new MoveCommand(1, 6, [unit.Id], first));
        world.Enqueue(new StopCommand(1, 7, [unit.Id]));
        world.Enqueue(new MoveCommand(1, 8, [unit.Id], second, true, UnitOrderKind.ForceMove));
        world.Step();
        Check(unit.Destination == second && unit.Orders.Count == 1, "Move after stop in the same tick");
    }

    private static void TestPatrolOrders()
    {
        var world = new UnitWorld(new TestMap());
        var unit = world.Spawn(1, new Vector2(60.5f, 80.5f));
        var orders = new UnitOrders(world, null, 1);
        var start = unit.Position;
        var first = new Vector2(64.5f, 80.5f);
        var second = new Vector2(64.5f, 84.5f);
        var third = new Vector2(60.5f, 84.5f);

        orders.SelectMembers([unit.Id]);
        orders.MoveTo(first, append: false, kind: UnitOrderKind.Patrol);
        orders.MoveTo(second, append: true, kind: UnitOrderKind.Patrol);
        orders.MoveTo(third, append: true, kind: UnitOrderKind.Patrol);
        world.Step();
        Check(unit.CurrentOrder == UnitOrderKind.Patrol && unit.Destination is Vector2 outbound &&
            outbound.IsEqualApprox(first), "P patrol did not start at its selected point");

        bool visitedFirst = false, visitedSecond = false, visitedThird = false;
        int startReturns = 0;
        Vector2? previousDestination = unit.Destination;
        for (int i = 0; i < 1500 && !(visitedSecond && visitedThird && startReturns >= 2); i++)
        {
            world.Step();
            visitedFirst |= unit.Position.DistanceTo(first) < 0.25f;
            visitedSecond |= unit.Position.DistanceTo(second) < 0.25f;
            visitedThird |= unit.Position.DistanceTo(third) < 0.25f;
            if (previousDestination is Vector2 prior && unit.Destination is Vector2 current &&
                !current.IsEqualApprox(prior) && current.DistanceTo(start) < 0.25f)
                startReturns++;
            previousDestination = unit.Destination;
        }
        Check(visitedFirst && visitedSecond && visitedThird && startReturns >= 2 &&
            unit.CurrentOrder == UnitOrderKind.Patrol,
            "Patrol did not repeatedly return to its start and visit Shift-appended points");

        orders.Stop();
        world.Step();
        Check(unit.CurrentOrder == null && unit.Destination == null,
            "Stop did not exit patrol mode");
        orders.MoveTo(unit.Position, append: false, kind: UnitOrderKind.Patrol);
        world.Step();
        int searches = world.SearchCount;
        for (int i = 0; i < 10; i++) world.Step();
        Check(world.SearchCount == searches && unit.Waiting, "An idle patrol kept replanning the same point");
        orders.MoveTo(first, append: true, kind: UnitOrderKind.Patrol);
        world.Step();
        Check(unit.CurrentOrder == UnitOrderKind.Patrol && unit.Destination == first && !unit.Waiting,
            "A new waypoint did not wake the stationary patrol");
        orders.MoveTo(second, append: true, kind: UnitOrderKind.Move);
        for (int i = 0; i < 300 && unit.CurrentOrder != null; i++) world.Step();
        Check(unit.CurrentOrder == null && unit.Position == second,
            "A queued one-way move could not finish after a patrol");

        orders.MoveTo(first, append: false, kind: UnitOrderKind.Patrol);
        world.Step();
        var replacement = new Vector2(56.5f, 80.5f);
        orders.MoveTo(replacement, append: false, kind: UnitOrderKind.Move);
        world.Step();
        Check(unit.CurrentOrder == UnitOrderKind.Move && unit.Destination is Vector2 moved &&
            moved.IsEqualApprox(replacement), "A replacement move did not exit and overwrite patrol");

        var pausedWorld = new UnitWorld(new TestMap());
        var pausedUnit = pausedWorld.Spawn(1, new Vector2(60.5f, 80.5f));
        var pausedOrders = new UnitOrders(pausedWorld, null, 1);
        var pausedPosition = pausedUnit.Position;
        int pausedTick = pausedWorld.Tick;
        pausedOrders.SetPaused(true);
        pausedOrders.SelectMembers([pausedUnit.Id]);
        pausedOrders.MoveTo(first, append: false, kind: UnitOrderKind.Patrol);
        Check(pausedWorld.Tick == pausedTick && pausedUnit.Position == pausedPosition &&
            pausedUnit.CurrentOrder == null && pausedUnit.Destination == null,
            "A paused patrol started before the world resumed");
        pausedOrders.SetPaused(false);
        pausedWorld.Step();
        Check(pausedWorld.Tick == pausedTick + 1 && pausedUnit.CurrentOrder == UnitOrderKind.Patrol &&
            pausedUnit.Destination is Vector2 pausedDestination && pausedDestination.IsEqualApprox(first),
            "A queued paused patrol did not begin on the first resumed step");
    }

    private static void TestPausedOrders()
    {
        var map = new TestMap(new MapLayout(1, new Terrain[TestMap.Size, TestMap.Size], MapSites.Empty));
        var world = new UnitWorld(map);
        world.StartDeveloperTrial();
        world.SetFreeBuild(true);
        world.SetInstantProduction(true);
        world.UnlockDeveloperTech();

        var mover = world.Spawn(1, new Vector2(30.5f, 30.5f));
        var holder = world.Spawn(1, new Vector2(34.5f, 30.5f));
        var stopper = world.Spawn(1, new Vector2(38.5f, 30.5f));
        var garrisoned = world.Spawn(1, new Vector2(42.5f, 30.5f));
        var attacker = world.Spawn(1, new Vector2(46.5f, 30.5f));

        var towerOrigin = new Vector2I(64, 58);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.WoodWatchtower, towerOrigin));
        world.Step();
        var tower = world.Buildings.Values.Single(building => building.Origin == towerOrigin);
        Check(tower.Complete, "Paused-order fixture tower did not finish");

        var oldStopTarget = new Vector2(40.5f, 34.5f);
        world.Enqueue(new MoveCommand(1, 2, [stopper.Id], oldStopTarget));
        world.Step();
        Check(stopper.CurrentOrder == UnitOrderKind.Move && stopper.Destination.HasValue,
            "Paused-order stop fixture did not start moving");
        var oldStopDestination = stopper.Destination;

        var zombie = world.SpawnZombie(new Vector2(47.5f, 30.5f));
        var orders = new UnitOrders(world, null, 1);
        int tick = world.Tick;
        var first = new Vector2(32.5f, 34.5f);
        var second = new Vector2(35.5f, 36.5f);
        var buildOrigin = new Vector2I(65, 58);
        var resolved = new List<int>();
        world.Resolved += (command, _) =>
        {
            if (command is not BuildCommand) resolved.Add(command.Sequence);
        };

        orders.SetPaused(true);
        orders.SelectMembers([mover.Id]);
        orders.MoveTo(first, append: false, kind: UnitOrderKind.Move);
        orders.MoveTo(second, append: true, kind: UnitOrderKind.ForceMove);
        orders.SelectMembers([holder.Id]);
        orders.Hold();
        orders.SelectMembers([stopper.Id]);
        orders.Stop();
        orders.SelectMembers([garrisoned.Id]);
        orders.Garrison(tower.Id);
        orders.SelectMembers([attacker.Id]);
        orders.MoveTo(new Vector2(50.5f, 30.5f), append: false, kind: UnitOrderKind.AttackMove);

        orders.Place(BuildingKind.Wall, buildOrigin);
        var pausedWall = world.Buildings.Values.Single(building =>
            building.Origin == buildOrigin && building.Definition.Kind == BuildingKind.Wall);
        Check(world.Tick == tick && pausedWall.ProgressTicks == 0,
            "A wall placed during pause advanced the world or its construction");
        orders.Manage(BuildAction.Cancel, pausedWall.Id);

        Check(world.Tick == tick && resolved.Count == 0 && !world.Buildings.ContainsKey(pausedWall.Id) &&
            mover.CurrentOrder == null && !mover.Destination.HasValue && mover.Orders.Count == 0 &&
            !holder.Holding && holder.CurrentOrder == null &&
            stopper.CurrentOrder == UnitOrderKind.Move && stopper.Destination == oldStopDestination &&
            garrisoned.GarrisonId == 0 && !garrisoned.Garrisoned &&
            attacker.CurrentOrder == null && attacker.TargetId == 0 && zombie.Health == zombie.Definition.MaxHealth,
            "A queued battle order, stop, hold, garrison, or combat result executed during pause");

        orders.SetPaused(false);
        world.Step();
        Check(world.Tick == tick + 1 && mover.CurrentOrder == UnitOrderKind.Move &&
            mover.Destination == first && mover.Orders.Count == 2 && mover.Orders.Last().Target == second &&
            mover.Orders.Last().Kind == UnitOrderKind.ForceMove && resolved.SequenceEqual([3, 4, 5, 6, 7, 8]),
            "Resume did not execute the first move while preserving the appended Shift waypoint");
        Check(holder.Holding && holder.CurrentOrder == null && stopper.CurrentOrder == null &&
            stopper.Destination == null && garrisoned.GarrisonId == tower.Id && attacker.CurrentOrder == UnitOrderKind.AttackMove,
            "Resume did not apply the queued hold, stop, garrison, and attack-move commands in order");
    }

    private static void TestStopWaiting()
    {
        var world = new UnitWorld(new TestMap());
        var unit = world.Spawn(1, new Vector2(63.5f, 65.5f));
        var water = new Vector2(59.5f, 65.5f);
        world.Enqueue(new MoveCommand(1, 1, [unit.Id], water, Kind: UnitOrderKind.ForceMove));
        for (int i = 0; i < 100 && !unit.Waiting; i++) world.Step();
        Check(unit.Waiting && unit.CurrentOrder == UnitOrderKind.ForceMove, "Unit did not wait");
        world.Enqueue(new StopCommand(1, 2, [unit.Id]));
        world.Step();
        Check(unit.CurrentOrder == null && !unit.Waiting && unit.Destination == null, "Stop did not clear waiting");
        var stopped = unit.Position;
        world.EnqueueEdit(new Vector2I(59, 65), TerrainEdit.BuildBridge);
        for (int i = 0; i < 100; i++) world.Step();
        Check(unit.Position == stopped, "Stopped unit resumed after bridge");
    }

    private void TestControls()
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        AddChild(game);
        var camera = game.GetNode<MapCamera>("Camera");
        var viewport = GetViewport();
        var units = game.World.Units.Values.Where(u => !u.IsZombie).ToArray();
        // Keep both waypoints above the command deck in the 1152×648 window.
        camera.Zoom = Vector2.One * 0.75f;
        Vector2 Screen(Unit unit) => viewport.CanvasTransform * camera.Projection.ToWorld(unit.Position);
        Vector2 ScreenPoint(Vector2 point) => viewport.CanvasTransform * camera.Projection.ToWorld(point);
        void KeyPress(Key key, bool ctrl = false) => viewport.PushInput(
            new InputEventKey { Keycode = key, Pressed = true, CtrlPressed = ctrl }, true);
        void Click(Vector2 pos, MouseButton button = MouseButton.Left, bool shift = false, bool twice = false)
        {
            foreach (bool pressed in new[] { true, false })
                viewport.PushInput(new InputEventMouseButton
                {
                    Position = pos, ButtonIndex = button, Pressed = pressed,
                    ShiftPressed = shift, DoubleClick = twice && pressed
                }, true);
        }

        Check(new InputEventKey { Keycode = Key.Left, Pressed = true }.IsActionPressed("camera_left") &&
            !new InputEventKey { Keycode = Key.A, Pressed = true }.IsActionPressed("camera_left") &&
            !new InputEventKey { Keycode = Key.S, Pressed = true }.IsActionPressed("camera_down"),
            "Camera bindings conflict with unit commands");
        Click(Screen(units[0]));
        Check(game.Orders.Selected.SetEquals([units[0].Id]), "Select unit");
        KeyPress(Key.M);
        var target = new Vector2(68.5f, 69.5f);
        Click(ScreenPoint(target));
        game.World.Step();
        Check(units[0].CurrentOrder == UnitOrderKind.ForceMove && units[0].Destination is Vector2 dest &&
            dest.IsEqualApprox(target),
            "M plus click did not force move");
        var queued = new Vector2(69.5f, 70.5f);
        KeyPress(Key.M);
        Click(ScreenPoint(queued), shift: true);
        for (int i = 0; i < 200 && units[0].Destination is Vector2 current && current.IsEqualApprox(target); i++)
            game.World.Step();
        Check(units[0].CurrentOrder == UnitOrderKind.ForceMove && units[0].Destination is Vector2 next &&
            next.IsEqualApprox(queued), "Shift click did not append forced movement");
        KeyPress(Key.S);
        game.World.Step();
        Check(units[0].CurrentOrder == null && units[0].Destination == null, "S did not stop");

        KeyPress(Key.P);
        var patrolPoint = new Vector2(72.5f, 71.5f);
        Click(ScreenPoint(patrolPoint));
        game.World.Step();
        Check(units[0].CurrentOrder == UnitOrderKind.Patrol &&
            units[0].Destination is Vector2 patrolDestination && patrolDestination.IsEqualApprox(patrolPoint),
            "P plus map click did not issue a patrol order");
        KeyPress(Key.P);
        var extra = patrolPoint + Vector2.Right;
        Click(ScreenPoint(extra), shift: true);
        game.World.Step();
        Check(units[0].Orders.Count == 3 && units[0].Orders.ElementAt(1).Target.IsEqualApprox(extra),
            "Shift-click replaced the patrol or appended after the return leg");
        KeyPress(Key.Escape);
        KeyPress(Key.S);
        game.World.Step();
        Click(HudTests.Cell(viewport.GetVisibleRect().Size, 4));
        var panelPatrolPoint = new Vector2(74.5f, 72.5f);
        Click(ScreenPoint(panelPatrolPoint));
        game.World.Step();
        Check(units[0].CurrentOrder == UnitOrderKind.Patrol &&
            units[0].Destination is Vector2 panelDestination && panelDestination.IsEqualApprox(panelPatrolPoint),
            "The unit command panel did not submit its selected patrol point");
        KeyPress(Key.S);
        game.World.Step();

        foreach (var cancel in new[] { false, true })
        {
            KeyPress(Key.M);
            if (cancel) KeyPress(Key.Escape);
            else Click(ScreenPoint(target), MouseButton.Right);
            Check(game.Orders.Selected.SetEquals([units[0].Id]), "Cancel lost selection");
            Click(ScreenPoint(new Vector2(65.5f, 68.5f)), MouseButton.Right);
            game.World.Step();
            Check(units[0].CurrentOrder == UnitOrderKind.Move, "Cancel did not return to normal");
            KeyPress(Key.S);
            game.World.Step();
        }

        Click(Screen(units[1]), shift: true);
        KeyPress(Key.Key1, ctrl: true);
        Check(game.Orders.GroupCount(1) == 2 && game.Orders.ActiveGroup == 1, "Create group");
        Click(Screen(units[2]));
        KeyPress(Key.Key1);
        Check(game.Orders.Selected.SetEquals([units[0].Id, units[1].Id]), "Recall group");
        camera.PanBy(new Vector2(160, 100));
        var zoom = camera.Zoom;
        KeyPress(Key.Key1);
        var center = (Screen(units[0]) + Screen(units[1])) / 2;
        Check(center.DistanceTo(viewport.GetVisibleRect().Size / 2) < 40, "Double group key did not center");
        Check(camera.Zoom == zoom, "Recall changed zoom");
        KeyPress(Key.Key9, ctrl: true);
        Click(Screen(units[2]));
        KeyPress(Key.Key9, ctrl: true);
        KeyPress(Key.Escape);
        KeyPress(Key.Key9);
        Check(game.Orders.Selected.SetEquals([units[2].Id]), "Overwrite group 9");

        KeyPress(Key.B);
        KeyPress(Key.Key2, ctrl: true);
        Check(game.Orders.GroupCount(2) == 0, "Building mode created a group");
        KeyPress(Key.Escape);
        KeyPress(Key.Key1);
        Check(game.Orders.Selected.SetEquals([units[0].Id, units[1].Id]), "Building mode lost group");

        var size = viewport.GetVisibleRect().Size;
        Click(HudTests.Cell(size, 0));
        Click(ScreenPoint(target));
        game.World.Step();
        Check(units[1].CurrentOrder == UnitOrderKind.ForceMove, "Move button did not enter targeting");
        Click(HudTests.Cell(size, 2));
        game.World.Step();
        Check(units[1].CurrentOrder == null && game.Orders.Selected.Count == 2, "Stop button changed selection");
        if (size.X >= 1100)
        {
            game._Process(0);
            KeyPress(Key.Escape);
            Click(HudTests.DeckPoint(size, 322, -28));
            Check(game.Orders.Selected.SetEquals([units[0].Id, units[1].Id]), "Click to recall group");
        }

        var distant = game.World.Spawn(1, new Vector2(5.5f, 5.5f));
        var other = game.World.Spawn(2, new Vector2(62.5f, 59.5f));
        Click(Screen(units[2]), twice: true);
        Check(game.Orders.Selected.Contains(units[2].Id) && game.Orders.Selected.Count > 2,
            "Double click did not select visible units of same type");
        Check(!game.Orders.Selected.Contains(distant.Id) && !game.Orders.Selected.Contains(other.Id),
            "Double click included offscreen or foreign units");
        game.World.Destroy(units[0].Id);
        game.World.Step();
        game.Orders.RemoveDestroyed();
        Check(!game.Orders.Selected.Contains(units[0].Id) && game.Orders.GroupCount(1) == 1,
            "Destroyed unit retained in selection or group");
        var own = new Vector2I(66, 60);
        var ally = new Vector2I(64, 60);
        game.Orders.Place(BuildingKind.Wall, own);
        game.World.Enqueue(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Wall, ally));
        game._PhysicsProcess(0.05);
        var mine = game.World.Buildings.Values.Single(b => b.Origin == own);
        var theirs = game.World.Buildings.Values.Single(b => b.Origin == ally);
        Click(ScreenPoint((Vector2)own + Vector2.One / 2), twice: true);
        Check(game.Orders.Selected.Count == 0 && game.SelectedBuildings.Contains(mine.Id) &&
            !game.SelectedBuildings.Contains(theirs.Id), "Building selection retained units or included an ally");
        game.World.RemoveBuilding(mine);
        game._PhysicsProcess(0.05);
        Check(!game.SelectedBuildings.Contains(mine.Id), "Destroyed building retained in selection");
        Click(ScreenPoint((Vector2)ally + Vector2.One / 2));
        KeyPress(Key.Delete);
        game._PhysicsProcess(0.05);
        Check(game.World.Buildings.ContainsKey(theirs.Id), "Delete removed another player's building");

        var unitsView = game.GetNode<UnitView>("Units");
        var buildingsView = game.GetNode<BuildingView>("Buildings");
        KeyPress(Key.Key1);
        int tickBeforeHealth = game.World.Tick;
        Check(game.Orders.Selected.SetEquals([units[1].Id]), "Expected the surviving group member");
        viewport.PushInput(new InputEventKey { Keycode = Key.Alt, Pressed = true }, true);
        Check(unitsView.ShowAllHealth && buildingsView.ShowAllHealth,
            "Holding Alt did not show all unit and completed-building health bars");
        viewport.PushInput(new InputEventKey { Keycode = Key.Alt, Pressed = true, Echo = true }, true);
        Check(unitsView.ShowAllHealth && buildingsView.ShowAllHealth, "Alt echo hid health bars");
        viewport.PushInput(new InputEventKey { Keycode = Key.Alt, Pressed = false }, true);
        Check(!unitsView.ShowAllHealth && !buildingsView.ShowAllHealth,
            "Releasing Alt did not restore normal health-bar visibility");
        viewport.PushInput(new InputEventKey { Keycode = Key.Alt, Pressed = true }, true);
        Check(unitsView.ShowAllHealth && buildingsView.ShowAllHealth, "Alt could not be held again");
        game.GetWindow().EmitSignal(Window.SignalName.FocusExited);
        Check(!unitsView.ShowAllHealth && !buildingsView.ShowAllHealth,
            "Losing window focus left all health bars visible");
        Check(game.World.Tick == tickBeforeHealth && game.Orders.Selected.SetEquals([units[1].Id]),
            "Alt changed the simulation tick or unit selection");
        RemoveChild(game);
        game.QueueFree();
    }

    private void TestBuildingSelection()
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        game.RulesPath = $"user://building-selection-{Guid.NewGuid():N}.json";
        AddChild(game);
        ((Button)game.FindChild("BuildingTrial", true, false)).EmitSignal(Button.SignalName.Pressed);
        var camera = game.GetNode<MapCamera>("Camera");
        camera.MakeCurrent();
        var viewport = GetViewport();
        camera.Zoom = Vector2.One * (viewport.GetVisibleRect().Size.Y / 2050f);
        var world = game.World;
        camera.CenterOn(camera.Projection.ToWorld(new Vector2(70, 44)));

        Vector2 Screen(Building building) =>
            game.GetCanvasTransform() * camera.Projection.ToWorld(
                (Vector2)building.Origin + Vector2.One * (building.Definition.Size / 2f));

        void Click(Vector2 point, bool twice = false)
        {
            game._UnhandledInput(new InputEventMouseButton
            {
                Position = point, ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = twice
            });
            game._UnhandledInput(new InputEventMouseButton
            {
                Position = point, ButtonIndex = MouseButton.Left, Pressed = false
            });
        }

        void PressDelete() => game._UnhandledInput(new InputEventKey { Keycode = Key.Delete, Pressed = true });
        void Escape() => game._UnhandledInput(new InputEventKey { Keycode = Key.Escape, Pressed = true });

        Building Place(BuildingKind kind, Vector2I origin, GateDirection direction = default)
        {
            var check = world.CheckPlacement(1, kind, origin);
            Check(check == CommandResult.Success, $"Cannot place {kind} at {origin}: {check}");
            game.Orders.Place(kind, origin, direction);
            world.Step();
            return world.Buildings.Values.Single(building => building.Origin == origin);
        }

        var size = viewport.GetVisibleRect().Size;
        var firstWall = Place(BuildingKind.Wall, new Vector2I(65, 26));
        var secondWall = Place(BuildingKind.Wall, new Vector2I(65, 29));
        var thirdWall = Place(BuildingKind.Wall, new Vector2I(65, 34));
        var tower = Place(BuildingKind.WoodWatchtower, new Vector2I(68, 26));
        var gate = Place(BuildingKind.WoodGate, new Vector2I(72, 29));
        var crosswiseGate = Place(BuildingKind.WoodGate, new Vector2I(70, 31), GateDirection.AlongY);
        var offscreenWall = Place(BuildingKind.Wall, new Vector2I(120, 120));
        Check(!viewport.GetVisibleRect().HasPoint(Screen(offscreenWall)),
            $"Offscreen fixture {Screen(offscreenWall)} inside {viewport.GetVisibleRect()} at {camera.Zoom}");

        Click(Screen(firstWall));
        Check(game.SelectedBuildings.SetEquals([firstWall.Id]), "Click did not select one building");
        PressDelete();
        world.Step();
        Check(!world.Buildings.ContainsKey(firstWall.Id),
            "Delete on a selected building should demolish it without relying on the pointer");

        world.SetInstantProduction(false);
        var worksite = Place(BuildingKind.Wall, new Vector2I(65, 32));
        Check(!worksite.Complete, "Worksite fixture unexpectedly completed");
        Click(Screen(worksite));
        Check(game.SelectedBuildings.SetEquals([worksite.Id]), "Click did not select an unfinished building");
        Click(HudTests.Cell(size, 11));
        world.Step();
        Check(!world.Buildings.ContainsKey(worksite.Id), "The remove button should cancel an unfinished selected building");

        var headquarters = world.Buildings.Values.Single(building =>
            building.Definition.Kind == BuildingKind.Headquarters);
        Click(Screen(headquarters));
        Check(game.SelectedBuildings.SetEquals([headquarters.Id]), "Click did not select the headquarters");
        PressDelete();
        world.Step();
        Check(world.Buildings.ContainsKey(headquarters.Id), "Delete removed the protected headquarters");

        var unfinished = Place(BuildingKind.Wall, new Vector2I(66, 33));
        var visibleWalls = world.Buildings.Values
            .Where(building => building.OwnerId == 1 && building.Definition.Kind == BuildingKind.Wall &&
                viewport.GetVisibleRect().HasPoint(Screen(building)))
            .Select(building => building.Id).ToHashSet();
        Check(visibleWalls.SetEquals([secondWall.Id, thirdWall.Id, unfinished.Id]),
            "Expected the visible completed walls and worksite in the viewport");
        Click(Screen(secondWall), twice: true);
        Check(game.SelectedBuildings.SetEquals(visibleWalls) && !game.SelectedBuildings.Contains(offscreenWall.Id) &&
              !game.SelectedBuildings.Contains(tower.Id) && !game.SelectedBuildings.Contains(gate.Id) &&
              !game.SelectedBuildings.Contains(headquarters.Id),
            "Double click should select visible owned walls and worksite only");
        PressDelete();
        world.Step();
        Check(visibleWalls.All(world.Buildings.ContainsKey),
            "The first Delete on a multiple selection should only request confirmation");
        Escape();
        Check(game.SelectedBuildings.Count == 0, "Escape should clear the pending removal");
        camera.ToggleProjection();
        Click(Screen(gate), twice: true);
        var visibleGates = world.Buildings.Values
            .Where(building => building.OwnerId == 1 && building.Definition.Kind == BuildingKind.WoodGate &&
                viewport.GetVisibleRect().HasPoint(Screen(building)))
            .Select(building => building.Id).ToHashSet();
        Check(visibleGates.SetEquals([gate.Id, crosswiseGate.Id]) &&
              game.SelectedBuildings.SetEquals(visibleGates),
            "Top-down double click did not select same-kind gates with different directions");
        Click(Screen(thirdWall), twice: true);
        Check(game.SelectedBuildings.SetEquals(visibleWalls), "Top-down double click missed a visible same-kind worksite");
        game.Orders.SetPaused(true);
        int pausedTick = world.Tick;
        Click(HudTests.Cell(size, 11));
        Check(visibleWalls.All(world.Buildings.ContainsKey), "A new selection reused an earlier confirmation");
        PressDelete();
        Check(world.Tick == pausedTick && game.SelectedBuildings.Count == 0 &&
            world.Buildings.Keys.ToHashSet().SetEquals([headquarters.Id, offscreenWall.Id, tower.Id,
                gate.Id, crosswiseGate.Id]),
            "Confirmed paused batch Delete did not immediately remove just the selected walls and worksite");
        game.Orders.SetPaused(false);

        world.SetInstantProduction(true);
        var firstTent = Place(BuildingKind.Tent, new Vector2I(57, 41));
        var secondTent = Place(BuildingKind.Tent, new Vector2I(59, 41));
        var unpoweredTent = Place(BuildingKind.Tent, new Vector2I(61, 41));
        var cottage = Place(BuildingKind.Cottage, new Vector2I(57, 43));
        var stoneHouse = Place(BuildingKind.StoneHouse, new Vector2I(59, 43));
        world.SetInstantProduction(false);
        var unfinishedTent = Place(BuildingKind.Tent, new Vector2I(61, 43));
        unpoweredTent.Powered = false;
        Click(Screen(firstTent), twice: true);
        Check(game.SelectedBuildings.SetEquals([firstTent.Id, secondTent.Id, unpoweredTent.Id, unfinishedTent.Id]) &&
              !game.SelectedBuildings.Contains(cottage.Id) && !game.SelectedBuildings.Contains(stoneHouse.Id),
            "Double click should select same-kind tents and worksite, excluding other housing levels");
        Click(HudTests.Cell(size, 0));
        world.Step();
        Check(firstTent.Upgrading && secondTent.Upgrading,
            "Batch upgrade did not upgrade all eligible selected tents");
        Check(!unpoweredTent.Upgrading && !unfinishedTent.Upgrading && !unfinishedTent.Complete &&
              !cottage.Upgrading && !stoneHouse.Upgrading,
            "Batch upgrade changed an unpowered, unfinished, or different-kind home");

        world.SetInstantProduction(true);
        var firstTimberWall = Place(BuildingKind.Wall, new Vector2I(65, 33));
        var secondTimberWall = Place(BuildingKind.Wall, new Vector2I(67, 33));
        Click(Screen(firstTimberWall), twice: true);
        var selectedWalls = world.Buildings.Values
            .Where(building => building.OwnerId == 1 && building.Definition.Kind == BuildingKind.Wall &&
                viewport.GetVisibleRect().HasPoint(Screen(building)))
            .Select(building => building.Id).ToHashSet();
        Check(selectedWalls.SetEquals([firstTimberWall.Id, secondTimberWall.Id]) &&
              game.SelectedBuildings.SetEquals(selectedWalls),
            "Double click should select visible same-kind defensive walls");
        Click(HudTests.Cell(size, 0));
        world.Step();
        Check(firstTimberWall.Definition.Kind == BuildingKind.StoneWall &&
              secondTimberWall.Definition.Kind == BuildingKind.StoneWall,
            "Batch upgrade did not convert eligible timber walls to stone walls");
        Click(Screen(gate), twice: true);
        Click(HudTests.Cell(size, 0));
        world.Step();
        Check(gate.Definition.Kind == BuildingKind.StoneGate && gate.Definition.Direction == GateDirection.AlongX &&
              crosswiseGate.Definition.Kind == BuildingKind.StoneGate &&
              crosswiseGate.Definition.Direction == GateDirection.AlongY,
            "Batch upgrade must preserve each selected gate's direction");
        Click(Screen(headquarters));
        Escape();
        Check(game.SelectedBuildings.Count == 0, "Escape should clear the building selection");

        foreach (int id in world.Units.Keys.ToArray()) world.Destroy(id);
        world.Step();
        void DragBox(Vector2 from, Vector2 to, bool shift = false)
        {
            game._UnhandledInput(new InputEventMouseButton
                { Position = from, ButtonIndex = MouseButton.Left, Pressed = true, ShiftPressed = shift });
            game._UnhandledInput(new InputEventMouseMotion { Position = to });
            game._UnhandledInput(new InputEventMouseButton
                { Position = to, ButtonIndex = MouseButton.Left, Pressed = false, ShiftPressed = shift });
        }
        void Press(Key key, bool shift = false) => viewport.PushInput(
            new InputEventKey { Keycode = key, Pressed = true, ShiftPressed = shift }, true);

        var padding = Vector2.One * 6;
        var from = new Vector2(Screen(firstTent).X, Screen(tower).Y) - padding;
        var to = new Vector2(Screen(tower).X, Screen(firstTent).Y) + padding;
        int[] defenses = [tower.Id, firstTimberWall.Id, secondTimberWall.Id];
        DragBox(from, to);
        Check(game.SelectedBuildings.SetEquals(defenses) && game.Orders.Selected.Count == 0,
            "Defense buildings alone should exclude the homes in the same box");
        DragBox(Screen(firstTent), Screen(firstTent) + padding, shift: true);
        Check(game.SelectedBuildings.SetEquals(defenses.Append(firstTent.Id)),
            "Shift-drag should apply priority only to the added area");

        var ranger = world.Spawn(1, new Vector2(65.5f, 29.5f), UnitType.Ranger);
        var soldier = world.Spawn(1, new Vector2(65.5f, 34.5f), UnitType.Soldier);
        bool FullSelection() => game.Orders.Selected.SetEquals([ranger.Id, soldier.Id]) &&
            game.SelectedBuildings.SetEquals(defenses);
        var hud = game.GetNode<MapHud>("Overlay/Hud");
        int FirstSlot() => hud.BarSlot(HudTests.Cell(size, 0), CommandMode.Normal);
        DragBox(from, to);
        Check(FullSelection() && game.ActiveUnitType == UnitType.Soldier && FirstSlot() == 1,
            "Mixed selection should show movement for the leading unit type and exclude homes");
        Press(Key.Tab);
        Check(FullSelection() && game.ActiveUnitType == UnitType.Ranger && !camera.Projection.Isometric,
            "Tab should switch unit types without changing selection or projection");
        Press(Key.Tab);
        Check(FullSelection() && game.ActiveBuildingKind == BuildingKind.WoodWatchtower &&
            FirstSlot() == 108 && hud.ProductionKey(8, out _) == ProductionAction.Upgrade,
            "Tab should replace movement with the selected watchtower's crew and upgrade controls");
        Press(Key.F1);
        Check(camera.Projection.Isometric && FullSelection() && game.ActiveBuildingKind == BuildingKind.WoodWatchtower,
            "F1 should change projection while retaining the mixed selection");
        var tools = game.GetNode<Control>("TrialTools/DeveloperRoot/DeveloperPanel");
        Press(Key.F1, shift: true);
        Check(tools.Visible && camera.Projection.Isometric, "Shift+F1 should only expand the developer panel");
        Press(Key.F1, shift: true);
        Check(!tools.Visible && FullSelection(), "Closing developer tools lost the selection");
        Press(Key.F1);
        Press(Key.H);
        world.Step();
        Check(ranger.Holding && soldier.Holding, "Hold must reach all guards from a building panel");
        game._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true,
            Position = game.GetCanvasTransform() * camera.Projection.ToWorld(new Vector2(74.5f, 47.5f)) });
        world.Step();
        Check(ranger.CurrentOrder == UnitOrderKind.Move && soldier.CurrentOrder == UnitOrderKind.Move &&
              game.ActiveBuildingKind == BuildingKind.WoodWatchtower && FullSelection(),
            "Right-click should move all guards without losing the active building type");
        Press(Key.Tab);
        Check(game.ActiveBuildingKind == BuildingKind.StoneWall, "Tab missed the walls");
        PressDelete();
        Press(Key.Tab);
        Check(game.ActiveUnitType == UnitType.Soldier && FullSelection(), "Tab did not wrap to the first unit type");
        Press(Key.Tab);
        Press(Key.Tab);
        Press(Key.Tab);
        PressDelete();
        world.Step();
        Check(defenses.All(world.Buildings.ContainsKey), "Changing types retained a pending demolition confirmation");
        PressDelete();
        world.Step();
        Check(!world.Buildings.ContainsKey(firstTimberWall.Id) && !world.Buildings.ContainsKey(secondTimberWall.Id) &&
            world.Buildings.ContainsKey(tower.Id) && game.SelectedBuildings.SetEquals([tower.Id]) &&
            game.Orders.Selected.SetEquals([ranger.Id, soldier.Id]),
            "Confirmed demolition should only remove the active building type");
        game.QueueFree();
    }

    private void TestEnemyInspection()
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        AddChild(game);
        var camera = game.GetNode<MapCamera>("Camera");
        camera.MakeCurrent();
        var viewport = GetViewport();
        var world = game.World;

        foreach (int id in world.Units.Keys.ToArray()) world.Destroy(id);
        world.Step();
        var first = world.Spawn(1, new Vector2(78.5f, 78.5f));
        var second = world.Spawn(1, new Vector2(80.5f, 78.5f));
        var ally = world.Spawn(2, new Vector2(84.5f, 78.5f), UnitType.Ranger);
        var enemy = world.SpawnZombie(new Vector2(88.5f, 78.5f));
        var otherEnemy = world.SpawnZombie(new Vector2(92.5f, 78.5f));
        camera.CenterOn(camera.Projection.ToWorld(new Vector2(83, 78)));

        Vector2 Screen(Unit unit) => viewport.CanvasTransform * camera.Projection.ToWorld(unit.Position);
        Vector2 ScreenPoint(Vector2 point) => viewport.CanvasTransform * camera.Projection.ToWorld(point);
        void Click(Vector2 point, MouseButton button = MouseButton.Left, bool shift = false, bool twice = false)
        {
            game._UnhandledInput(new InputEventMouseButton
            {
                Position = point, ButtonIndex = button, Pressed = true, ShiftPressed = shift, DoubleClick = twice
            });
            game._UnhandledInput(new InputEventMouseButton
            {
                Position = point, ButtonIndex = button, Pressed = false, ShiftPressed = shift
            });
        }
        void DragBox(Vector2 from, Vector2 to)
        {
            game._UnhandledInput(new InputEventMouseButton
                { Position = from, ButtonIndex = MouseButton.Left, Pressed = true });
            game._UnhandledInput(new InputEventMouseMotion { Position = to });
            game._UnhandledInput(new InputEventMouseButton
                { Position = to, ButtonIndex = MouseButton.Left, Pressed = false });
        }
        void KeyPress(Key key, bool ctrl = false) => game._UnhandledInput(
            new InputEventKey { Keycode = key, Pressed = true, CtrlPressed = ctrl });

        Click(Screen(first));
        Click(Screen(second), shift: true);
        game.Orders.StoreGroup(1);
        Check(game.Orders.Selected.SetEquals([first.Id, second.Id]), "Enemy fixture could not select own units");

        var points = new[] { first, second, ally, enemy, otherEnemy }.Select(Screen).ToArray();
        var boxMin = new Vector2(points.Min(point => point.X), points.Min(point => point.Y)) - Vector2.One * 12;
        var boxMax = new Vector2(points.Max(point => point.X), points.Max(point => point.Y)) + Vector2.One * 12;
        DragBox(boxMin, boxMax);
        Check(game.Orders.InspectedEnemy == null && game.Orders.Selected.SetEquals([first.Id, second.Id]),
            "Box selection included an enemy or failed to select the owned units");

        Click(Screen(ally));
        Check(game.Orders.InspectedEnemy == null && game.Orders.Selected.Count == 0,
            "Clicking a teammate inspected it as an enemy");
        KeyPress(Key.Key1);
        var firstDestination = new Vector2(70.5f, 78.5f);
        game.Orders.Move(ScreenPoint(firstDestination), false, UnitOrderKind.Move);
        world.Step();
        int commands = 0;
        world.Resolved += (_, _) => commands++;

        DragBox(Screen(enemy), Screen(enemy) + new Vector2(24, 24));
        Check(game.Orders.Selected.Count == 0, "Dragging from a zombie should still start a box selection");
        KeyPress(Key.Key1);
        Click(Screen(enemy));
        Check(game.Orders.InspectedEnemy == null && game.Orders.ActiveGroup == 1 &&
            game.Orders.Selected.SetEquals([first.Id, second.Id]),
            "Left-clicking a visible zombie with defenders selected cleared the formation instead of attacking");
        Click(Screen(otherEnemy), shift: true);
        Check(first.CurrentOrder == UnitOrderKind.Move && commands == 0, "A click bypassed the simulation step");
        world.Step();
        Check(commands == 2 && new[] { first, second }.All(u =>
            u.Orders.All(order => order.Kind == UnitOrderKind.AttackUnit) &&
            u.Orders.Select(order => order.TargetUnitId).SequenceEqual([enemy.Id, otherEnemy.Id])),
            "A drag issued an order or Shift-click did not queue both targets by ID");
        KeyPress(Key.F1);
        Click(Screen(otherEnemy), twice: true);
        world.Step();
        Check(commands == 3 && game.Orders.Selected.SetEquals([first.Id, second.Id]) &&
            first.Orders.Single().TargetUnitId == otherEnemy.Id && second.Orders.Single().TargetUnitId == otherEnemy.Id,
            "Top-down double-click should replace the attack once without inspecting the enemy");
        KeyPress(Key.F1);
        commands = 0;
        var firstOrder = first.CurrentOrder;
        var firstGoal = first.Destination;
        var fleeting = world.SpawnZombie(new Vector2(86.5f, 76.5f));
        var pressedAt = Screen(fleeting);
        game._UnhandledInput(new InputEventMouseButton
            { Position = pressedAt, ButtonIndex = MouseButton.Left, Pressed = true });
        world.Destroy(fleeting.Id);
        game._UnhandledInput(new InputEventMouseButton
            { Position = pressedAt, ButtonIndex = MouseButton.Left, Pressed = false });
        Check(game.Orders.Selected.SetEquals([first.Id, second.Id]) && game.Orders.ActiveGroup == 1,
            "A target dying between press and release cleared the selected defenders");
        KeyPress(Key.Escape);
        Click(Screen(enemy));
        Check(game.Orders.InspectedEnemy == enemy && game.Orders.Selected.Count == 0,
            "Clicking an enemy did not inspect only that enemy");
        Click(Screen(otherEnemy), twice: true);
        Check(game.Orders.InspectedEnemy == otherEnemy && game.Orders.Selected.Count == 0,
            "Double-clicking an enemy selected more than the clicked enemy");

        Click(Screen(enemy), MouseButton.Right);
        KeyPress(Key.S);
        KeyPress(Key.H);
        KeyPress(Key.Key1, ctrl: true);
        world.Step();
        Check(commands == 0 && game.Orders.InspectedEnemy == otherEnemy && game.Orders.Selected.Count == 0 &&
              game.Orders.GroupCount(1) == 2 && first.CurrentOrder == firstOrder && first.Destination == firstGoal,
            "Viewing an enemy changed orders, stopped/held units, or replaced a formation");
        KeyPress(Key.Escape);
        Check(game.Orders.InspectedEnemy == null && game.Orders.Selected.Count == 0,
            "Escape did not clear enemy inspection");

        Click(Screen(enemy));
        KeyPress(Key.Key1);
        Check(game.Orders.InspectedEnemy == null && game.Orders.Selected.SetEquals([first.Id, second.Id]),
            "Recalling a formation did not replace enemy inspection with own selection");
        KeyPress(Key.Escape);
        Click(Screen(otherEnemy));
        Click(Screen(second));
        Check(game.Orders.InspectedEnemy == null && game.Orders.Selected.SetEquals([second.Id]),
            "Selecting an own unit did not clear enemy inspection");
        KeyPress(Key.Escape);
        Click(Screen(enemy));
        Click(ScreenPoint(new Vector2(83.5f, 76.5f)));
        Check(game.Orders.InspectedEnemy == null && game.Orders.Selected.Count == 0,
            "Clicking empty ground did not clear enemy inspection and selection");

        Click(Screen(enemy));
        world.Destroy(enemy.Id);
        world.Step();
        game.Orders.RemoveDestroyed();
        Check(game.Orders.InspectedEnemy == null,
            "Destroyed inspected enemy remained selected for inspection");
        Click(Screen(otherEnemy));
        Check(game.Orders.InspectedEnemy == otherEnemy, "The allied ranger did not share sight");
        world.Destroy(ally.Id);
        world.Step();
        game.Orders.RemoveDestroyed();
        Check(game.Orders.InspectedEnemy == null && world.Fog.IsExplored((Vector2I)otherEnemy.Position),
            "Inspection survived the loss of allied sight");
        KeyPress(Key.Alt);
        Click(Screen(otherEnemy), twice: true);
        Check(game.Orders.InspectedEnemy == null, "Alt or double-click revealed a hidden enemy");
        RemoveChild(game);
        game.QueueFree();
    }
}
