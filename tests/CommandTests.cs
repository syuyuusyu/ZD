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
            TestStopWaiting();
            TestControls();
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
        var stopButton = new Vector2(size.X / 2 + 60, size.Y - 98);
        Click(stopButton - new Vector2(144, 0));
        Click(ScreenPoint(target));
        game.World.Step();
        Check(units[1].CurrentOrder == UnitOrderKind.ForceMove, "Move button did not enter targeting");
        Click(stopButton);
        game.World.Step();
        Check(units[1].CurrentOrder == null && game.Orders.Selected.Count == 2, "Stop button changed selection");
        if (size.X >= 1100)
        {
            game._Process(0);
            KeyPress(Key.Escape);
            Click(new Vector2(size.X - 219, size.Y - 98));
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
        var barButton = new Vector2(viewport.GetVisibleRect().Size.X / 2, viewport.GetVisibleRect().Size.Y - 98);

        Building Place(BuildingKind kind, Vector2I origin, GateDirection direction = default)
        {
            var check = world.CheckPlacement(1, kind, origin);
            Check(check == CommandResult.Success, $"Cannot place {kind} at {origin}: {check}");
            game.Orders.Place(kind, origin, direction);
            world.Step();
            return world.Buildings.Values.Single(building => building.Origin == origin);
        }

        var hud = game.GetNode<MapHud>("Overlay/Hud");
        Vector2 BarPoint(int wanted)
        {
            var size = viewport.GetVisibleRect().Size;
            for (int x = 0; x < (int)size.X; x += 2)
            {
                var candidate = new Vector2(x, size.Y - 98);
                if (hud.BarSlot(candidate, CommandMode.Normal) == wanted) return candidate;
            }
            throw new Exception($"Building-selection bar did not expose slot {wanted}");
        }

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
        Click(barButton);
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
        Click(BarPoint(100));
        world.Step();
        Check(visibleWalls.All(world.Buildings.ContainsKey), "A new selection reused an earlier confirmation");
        PressDelete();
        world.Step();
        Check(world.Buildings.Keys.ToHashSet().SetEquals([headquarters.Id, offscreenWall.Id, tower.Id,
                gate.Id, crosswiseGate.Id]),
            "Confirmed batch Delete should remove visible walls and preserve other kinds and offscreen buildings");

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
        Click(BarPoint(101));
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
        Click(BarPoint(101));
        world.Step();
        Check(firstTimberWall.Definition.Kind == BuildingKind.StoneWall &&
              secondTimberWall.Definition.Kind == BuildingKind.StoneWall,
            "Batch upgrade did not convert eligible timber walls to stone walls");
        Click(Screen(gate), twice: true);
        Click(BarPoint(101));
        world.Step();
        Check(gate.Definition.Kind == BuildingKind.StoneGate && gate.Definition.Direction == GateDirection.AlongX &&
              crosswiseGate.Definition.Kind == BuildingKind.StoneGate &&
              crosswiseGate.Definition.Direction == GateDirection.AlongY,
            "Batch upgrade must preserve each selected gate's direction");
        Click(Screen(headquarters));
        Escape();
        Check(game.SelectedBuildings.Count == 0, "Escape should clear the building selection");
        game.QueueFree();
    }
}
