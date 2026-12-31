using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class UnitTests : Node
{
    public override async void _Ready()
    {
        try
        {
            TestLifetime();
            TestCommands();
            TestMovement();
            TestWaypoints();
            await TestControls();
            GD.Print("ZD_UNITS_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_UNITS_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static UnitWorld CreateWorld() => new(new TestMap());

    private static void TestLifetime()
    {
        var world = CreateWorld();
        var ids = new List<int>();
        for (int i = 0; i < 100; i++)
            ids.Add(world.Spawn(1, new Vector2(60 + i % 10, 80 + i / 10)).Id);

        Check(world.Units.Count == 100 && ids.Distinct().Count() == 100, "Spawn IDs");
        Check(world.Units[ids[0]].CanControl(1) && !world.Units[ids[0]].CanControl(2), "Ownership");
        foreach (int id in ids)
            world.Destroy(id);
        Check(world.Units.Count == 0, "Destroy all");
        var replacement = world.Spawn(1, new Vector2(64, 84));
        Check(!ids.Contains(replacement.Id), "Destroyed ID reused");
        world.Enqueue(new MoveCommand(1, 1, new[] { ids[0] }, new Vector2(65, 84)));
        world.Step();
        Check(replacement.Destination == null, "Stale ID affected replacement");
    }

    private static void TestCommands()
    {
        var world = CreateWorld();
        var own = world.Spawn(1, new Vector2(62, 82));
        var other = world.Spawn(2, new Vector2(63, 82));
        var results = new List<bool>();
        world.CommandResolved += (_, accepted) => results.Add(accepted);
        var target = new Vector2(66, 84);
        var start = own.Position;
        world.Enqueue(new MoveCommand(1, 1, new[] { own.Id, own.Id, other.Id, -1 }, target));
        Check(own.Position == start && own.Destination == null && results.Count == 0 && world.Tick == 0,
            "Enqueue changed world");
        world.Step();
        Check(world.Tick == 1 && results.SequenceEqual(new[] { true }), "Queued command resolution");
        Check(own.Destination == target && other.Destination == null, "Control and ID filtering");

        void Resolve(MoveCommand command, bool expected)
        {
            int count = results.Count;
            world.Enqueue(command);
            world.Step();
            Check(results.Count == count + 1 && results[count] == expected, $"Resolution for sequence {command.Sequence}");
        }

        Resolve(new MoveCommand(1, 1, new[] { own.Id }, new Vector2(65, 85)), false);
        Check(own.Destination == target, "Duplicate command changed destination");
        Resolve(new MoveCommand(1, 3, new[] { other.Id, -1 }, target), false);
        Resolve(new MoveCommand(1, 2, new[] { own.Id }, target), false);
        Resolve(new MoveCommand(1, 4, new[] { own.Id }, new Vector2(-0.1f, 84)), false);
        Resolve(new MoveCommand(1, 5, new[] { own.Id }, new Vector2(128, 84)), false);
        Resolve(new MoveCommand(1, 6, new[] { own.Id }, new Vector2(float.NaN, 66.5f)), false);
        Check(own.Destination == target && other.Destination == null, "Rejected commands changed actions");
        Resolve(new MoveCommand(2, 1, new[] { other.Id }, new Vector2(67, 85)), true);
    }

    private static void TestMovement()
    {
        var world = CreateWorld();
        var units = new List<Unit>();
        for (int i = 0; i < 100; i++)
            units.Add(world.Spawn(1, new Vector2(60 + i % 10, 80 + i / 10)));

        var target = new Vector2(85, 85);
        world.Enqueue(new MoveCommand(1, 1, units.Select(unit => unit.Id).ToArray(), target));
        var initial = units[0].Position;
        world.Step();
        Check(units[0].PreviousPosition == initial && units[0].Position.DistanceTo(initial) > 0,
            "Movement and previous position");
        for (int i = 0; i < 10; i++)
            world.Step();

        var redirect = new Vector2(66, 96);
        world.Enqueue(new MoveCommand(1, 2, units.Select(unit => unit.Id).ToArray(), redirect));
        world.Step();
        for (int i = 0; i < 400; i++)
            world.Step();

        var map = new TestMap();
        for (int i = 0; i < units.Count; i++)
        {
            var position = units[i].Position;
            Check(position.DistanceTo(redirect) < 8, "Unit did not reach redirected area");
            Check(map.IsWalkable(new Vector2I(Mathf.FloorToInt(position.X), Mathf.FloorToInt(position.Y))),
                "Landing on blocked terrain");
            for (int j = 0; j < i; j++)
                Check(position.DistanceTo(units[j].Position) > 0.1f, "Group landing overlap");
        }

        var single = CreateWorld();
        var unit = single.Spawn(1, new Vector2(62, 82));
        var exact = new Vector2(68.25f, 84.75f);
        single.Enqueue(new MoveCommand(1, 1, new[] { unit.Id }, exact));
        for (int i = 0; i < 100; i++)
            single.Step();
        Check(unit.Position.DistanceTo(exact) < 0.01f, "Single unit exact landing");

        var blocked = new UnitWorld(map);
        var walker = blocked.Spawn(1, new Vector2(63.5f, 65.5f));
        var water = new Vector2(59.5f, 65.5f);
        bool accepted = false;
        blocked.CommandResolved += (_, result) => accepted = result;
        blocked.Enqueue(new MoveCommand(1, 1, [walker.Id], water));
        for (int i = 0; i < 100; i++) blocked.Step();
        Check(accepted && walker.Waiting && walker.Destination == water &&
            walker.Position.DistanceTo(new Vector2(60.5f, 65.5f)) < 0.8f,
            "Water target did not stop at nearest reachable cell");
        int searches = blocked.SearchCount;
        for (int i = 0; i < 50; i++) blocked.Step();
        Check(blocked.SearchCount == searches, "Waiting water target repeatedly searched");
        blocked.EnqueueEdit(new Vector2I(59, 65), TerrainEdit.BuildBridge);
        for (int i = 0; i < 100; i++) blocked.Step();
        Check(walker.Position.DistanceTo(water) < 0.01f && walker.Destination == null,
            "Water target did not resume after bridge");
    }

    private static void TestWaypoints()
    {
        var world = CreateWorld();
        var unit = world.Spawn(1, new Vector2(63.5f, 65.5f));
        var other = world.Spawn(2, new Vector2(70.5f, 65.5f));
        var water = new Vector2(59.5f, 65.5f);
        var middle = new Vector2(65.5f, 67.5f);
        var final = new Vector2(59.5f, 66.5f);
        var results = new List<bool>();
        world.CommandResolved += (_, accepted) => results.Add(accepted);
        world.Enqueue(new MoveCommand(1, 1, [unit.Id], water));
        world.Enqueue(new MoveCommand(1, 2, [unit.Id], middle, true));
        world.Enqueue(new MoveCommand(1, 3, [unit.Id], final, true));
        world.Enqueue(new MoveCommand(1, 3, [unit.Id], middle));
        world.Enqueue(new MoveCommand(2, 1, [unit.Id], middle));
        world.Enqueue(new MoveCommand(1, 4, [unit.Id], new Vector2(float.NaN, 65)));
        world.Step();
        Check(results.SequenceEqual([true, true, true, false, false, false]) &&
            unit.Destination == water && other.Destination == null, "Append command validation");

        for (int i = 0; i < 100 && unit.Destination == water; i++) world.Step();
        Check(unit.Destination == middle && unit.Position.DistanceTo(new Vector2(60.5f, 65.5f)) < 1,
            "Skipped nearest reachable intermediate point");
        for (int i = 0; i < 150 && unit.Destination == middle; i++) world.Step();
        Check(unit.Destination == final && unit.Position.DistanceTo(middle) < 0.5f, "Skipped second waypoint");
        for (int i = 0; i < 150; i++) world.Step();
        Check(unit.Waiting && unit.Destination == final, "Unreachable final waypoint did not wait");

        var next = new Vector2(67.5f, 67.5f);
        world.Enqueue(new MoveCommand(1, 5, [unit.Id], next, true));
        for (int i = 0; i < 150; i++) world.Step();
        Check(unit.Destination == null && unit.Position.DistanceTo(next) < 0.01f, "Append while waiting");

        world.Enqueue(new MoveCommand(1, 6, [unit.Id], middle));
        world.Enqueue(new MoveCommand(1, 7, [unit.Id], water, true));
        world.Enqueue(new MoveCommand(1, 8, [unit.Id], next));
        for (int i = 0; i < 150; i++) world.Step();
        Check(unit.Destination == null && unit.Position.DistanceTo(next) < 0.01f, "Replacement retained old waypoints");
    }

    private async Task TestControls()
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        AddChild(game);
        var camera = game.GetNode<MapCamera>("Camera");
        var viewport = GetViewport();
        var soldiers = game.World.Units.Values.Where(u => !u.IsZombie).ToArray();
        Check(soldiers.Length == 100 && Engine.PhysicsTicksPerSecond == UnitWorld.TicksPerSecond, "Main setup");

        void Click(Vector2 point, MouseButton button = MouseButton.Left, bool shift = false)
        {
            foreach (bool pressed in new[] { true, false })
                viewport.PushInput(new InputEventMouseButton
                    { Position = point, ButtonIndex = button, Pressed = pressed, ShiftPressed = shift }, true);
        }

        Vector2 Screen(Vector2 logical) => viewport.CanvasTransform * camera.Projection.ToWorld(logical);
        var center = viewport.GetVisibleRect().Size / 2;
        camera.PanBy(new Vector2(35, 25));
        camera.ZoomAt(center, 0.8f);
        foreach (bool iso in new[] { true, false })
        {
            if (!iso) camera.ToggleProjection();
            Click(Screen(soldiers[0].Position));
            Click(Screen(soldiers[1].Position), shift: true);
            Check(game.Orders.Selected.SetEquals([soldiers[0].Id, soldiers[1].Id]), "Shift selection");
            var box = new Rect2(center - new Vector2(308, 228), new Vector2(616, 456));
            viewport.PushInput(new InputEventMouseButton
                { Position = box.End, ButtonIndex = MouseButton.Left, Pressed = true }, true);
            viewport.PushInput(new InputEventMouseButton
                { Position = box.Position, ButtonIndex = MouseButton.Left }, true);
            Check(game.Orders.Selected.Count == 100, "Reverse marquee");
        }

        game.World.Destroy(soldiers[0].Id);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Check(game.Orders.Selected.Count == 99, "Destroyed selection not cleared");
        Click(Screen(soldiers[1].Position));
        var start = soldiers[1].Position;
        void KeyPress(Key key) => viewport.PushInput(new InputEventKey { Keycode = key, Pressed = true }, true);
        KeyPress(Key.F4);
        Check(game.GetNode<UnitView>("Units").ShowPaths, "Path toggle");
        KeyPress(Key.F3);
        var edits = new System.Collections.Generic.List<(Vector2I, bool)>();
        game.World.EditResolved += (cell, accepted) => edits.Add((cell, accepted));
        Click(Screen(start));
        var water = new Vector2(59.5f, 65.5f);
        Click(Screen(water));
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Click(Screen(water));
        KeyPress(Key.Escape);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Check(edits.SequenceEqual([((Vector2I)start, false), ((Vector2I)water, true), ((Vector2I)water, true)])
            && game.Orders.Selected.SetEquals([soldiers[1].Id]), "Edit controls or selection preservation");
        // Travel into empty ground so local avoidance does not change the speed measurement.
        camera.PanBy(new Vector2(0, -300));
        var target = start + Vector2.Up * 8;
        var tick = game.World.Tick;
        var frame = Engine.GetProcessFrames();
        Click(Screen(target), MouseButton.Right);
        var secondTarget = start + Vector2.Up * 10;
        Click(Screen(secondTarget), MouseButton.Right, shift: true);
        viewport.PushInput(new InputEventKey { Keycode = Key.Escape, Pressed = true }, true);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Check(game.Orders.Selected.Count == 0 && soldiers[1].Destination is Vector2 destination
            && destination.IsEqualApprox(target), "Escape cancelled the pending order or coordinate conversion failed");
        // The scene advances itself. Run with --fixed-fps to vary the render cadence.
        while (game.World.Tick - tick < 40)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        float distance = soldiers[1].Position.DistanceTo(start);
        float expectedDistance = Mathf.Min(8f, soldiers[1].Definition.MoveSpeed * 2f);
        Check(Mathf.Abs(distance - expectedDistance) < 0.001f,
            $"Expected {expectedDistance} cells from this unit's speed in 40 ticks, got {distance}");
        GD.Print($"ZD_MOVEMENT frames={Engine.GetProcessFrames() - frame} ticks=40 distance={distance:0.000}");
        for (int i = 0; i < 100 && soldiers[1].Destination != null; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Check(soldiers[1].Destination == null && soldiers[1].Position.DistanceTo(secondTarget) < 0.01f,
            "Shift right-click did not reach second waypoint");

        // Exercise the viewport's real input dispatch after moving the camera and the unit.
        var enemy = game.World.SpawnZombie(target, type: UnitType.Chubby);
        camera.CenterOn(camera.Projection.ToWorld(target));
        Click(Screen(soldiers[1].Position));
        Click(Screen(enemy.Position));
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        Check(game.Orders.Selected.SetEquals([soldiers[1].Id]) && soldiers[1].Orders.TryPeek(out var focus) &&
            focus.Kind == UnitOrderKind.AttackUnit && focus.TargetUnitId == enemy.Id,
            "Viewport left-click did not lock the selected defender onto the enemy");
        game.QueueFree();
        // Allow the audio mixer to release the last footsteps and gunshots before quitting.
        await ToSignal(GetTree().CreateTimer(0.15), SceneTreeTimer.SignalName.Timeout);
    }
}
