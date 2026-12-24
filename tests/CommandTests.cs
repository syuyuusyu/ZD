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
        game.QueueFree();
    }
}
