using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public partial class BuildingTests : Node
{
    private sealed class Scenario
    {
        public readonly TestMap Map = new();
        public readonly UnitWorld World;
        public readonly List<CommandResult> Results = new();

        public Scenario()
        {
            World = new UnitWorld(Map);
            World.BuildResolved += (_, result) => Results.Add(result);
        }

        public void Send(BuildCommand command, CommandResult expected)
        {
            int count = Results.Count;
            World.Enqueue(command);
            World.Step();
            Check(Results.Count == count + 1 && Results[^1] == expected,
                $"Build {command}: expected {expected}, got {(Results.Count > count ? Results[^1].ToString() : "no result")}");
        }

        public void Place(int player, int sequence, BuildingKind kind, Vector2I origin,
            CommandResult expected = CommandResult.Success) =>
            Send(new BuildCommand(player, sequence, BuildAction.Place, kind, origin), expected);
    }

    public override void _Ready()
    {
        try
        {
            TestPlacement();
            TestWallThickness();
            TestGateDirections();
            TestFriendlyPassage();
            TestEvacuation();
            TestReservation();
            TestFormationEvacuation();
            TestBlockedEvacuation();
            TestOwnershipAndLifecycle();
            TestBudget();
            TestSequences();
            TestReopening();
            TestBuildingTarget();
            TestRerouting(1);
            TestRerouting(12);
            TestControls();
            GD.Print("ZD_BUILDINGS_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_BUILDINGS_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestWallThickness()
    {
        // The center and each arm must be rejected when placed last, even at the map edge.
        Vector2I[] cross = [Vector2I.Zero, Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down];
        for (int missing = 0; missing < cross.Length; missing++)
        {
            var s = new Scenario();
            var center = missing % 2 == 0 ? Vector2I.One : new Vector2I(126, 126);
            for (int i = 0; i < cross.Length; i++)
                if (i != missing) s.Place(1, i + 1, BuildingKind.Wall, center + cross[i]);
            var gap = center + cross[missing];
            var first = s.World.Buildings.Values.First();
            s.Send(new BuildCommand(1, 10, BuildAction.Pause, BuildingId: first.Id), CommandResult.Success);
            int points = s.World.Points(2), version = s.Map.Version;
            Check(s.World.CheckPlacement(2, BuildingKind.Wall, gap) == CommandResult.WallTooThick,
                $"Preview accepted a wall surrounded on all four sides at {center}");
            s.Place(2, 1, BuildingKind.Wall, gap, CommandResult.WallTooThick);
            Check(s.World.Points(2) == points && s.Map.Version == version && s.Map.BuildingAt(gap) == 0,
                "Rejected wall charged points or changed the map");
            s.Send(new BuildCommand(1, 11, BuildAction.Cancel, BuildingId: first.Id), CommandResult.Success);
            s.Place(2, 2, BuildingKind.Wall, gap);
        }

        foreach (bool vertical in new[] { false, true })
        {
            Vector2I Cell(int x, int y) => vertical ? new(y, x) : new(x, y);
            var bands = new Scenario();
            int sequence = 0;
            foreach (int y in new[] { 5, 6, 8, 9 })
            for (int x = 3; x <= 12; x++)
                bands.Place(1, ++sequence, BuildingKind.Wall, Cell(x, y));
            foreach (int y in new[] { 4, 7, 10 })
            {
                var extra = Cell(7, y);
                Check(bands.World.CheckPlacement(1, BuildingKind.Wall, extra) == CommandResult.WallTooThick,
                    $"Preview allowed a third layer at {extra}");
                bands.Place(1, ++sequence, BuildingKind.Wall, extra, CommandResult.WallTooThick);
            }
            bands.Place(1, ++sequence, BuildingKind.Wall, Cell(3, 7));
            bands.Place(1, ++sequence, BuildingKind.Wall, Cell(4, 7), CommandResult.WallTooThick);
        }

        var mixed = new Scenario();
        mixed.Place(1, 1, BuildingKind.Tower, new(5, 5));
        for (int i = 0; i < 3; i++)
            mixed.Place(1, i + 2, BuildingKind.Wall, new(7, 5 + i));
        mixed.Place(1, 5, BuildingKind.Wall, new(5, 7));
        mixed.Place(1, 6, BuildingKind.Wall, new(6, 7));

        // Wood and stone walls share the same thickness and neighbor rules.
        var world = BuildingTestMap.Create(UnitRules.Default, out var map);
        var centerCell = new Vector2I(70, 30);
        int seq = 0;
        foreach (var delta in new[] { Vector2I.Right, Vector2I.Up, Vector2I.Left, Vector2I.Down })
        {
            var kind = delta.X == 0 ? BuildingKind.StoneWall : BuildingKind.Wall;
            world.Enqueue(new BuildCommand(1, ++seq, BuildAction.Place, kind, centerCell + delta));
            world.Step();
            Check(!map.IsWalkable(centerCell + delta, true) && !map.IsWalkable(centerCell + delta),
                $"{kind} must block both teams");
        }
        foreach (var kind in new[] { BuildingKind.Wall, BuildingKind.StoneWall })
            Check(world.CheckPlacement(1, kind, centerCell) == CommandResult.WallTooThick &&
                world.CheckPlacement(1, kind, centerCell + Vector2I.One) == CommandResult.Success,
                "Mixed wooden and stone walls did not share wall thickness and adjacency rules");
    }

    private static void TestGateDirections()
    {
        Vector2I[] axes = [Vector2I.Right, Vector2I.One, Vector2I.Down, new(1, -1)];
        var directions = Enum.GetValues<GateDirection>();
        var world = BuildingTestMap.Create(UnitRules.Default, out var map);
        world.SetInstantProduction(false);
        int sequence = world.DeveloperSequence;
        var gates = new List<Building>();
        foreach (var kind in new[] { BuildingKind.WoodGate, BuildingKind.StoneGate })
        {
            for (int i = 0; i < directions.Length; i++)
            {
                var direction = directions[i];
                var origin = new Vector2I(20 + i * 15, kind == BuildingKind.WoodGate ? 10 : 20);
                Check(world.CheckPlacement(1, kind, origin, direction) == CommandResult.Success,
                    $"Gate preview rejected {kind} {direction}");
                var command = new BuildCommand(1, ++sequence, BuildAction.Place, kind, origin, Direction: direction);
                using (var bytes = new MemoryStream())
                {
                    using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, leaveOpen: true))
                        LanCommands.Write(writer, command);
                    bytes.Position = 0;
                    using var reader = new BinaryReader(bytes);
                    var decoded = (BuildCommand)LanCommands.ReadForPlayer(reader, 1);
                    Check(decoded == command, $"LAN command lost {kind} direction {direction}");
                }
                world.Enqueue(command);
                world.Step();
                var gate = world.Buildings.Values.Single(building => building.Origin == origin);
                var definition = gate.Definition;
                Check(definition.IsGate && definition.Direction == direction && definition.GateAxis == axes[i] &&
                    definition.CellCount == 3 && !gate.Complete,
                    $"Wrong worksite, gate axis, or footprint for {kind} {direction}");
                for (int index = 0; index < definition.CellCount; index++)
                {
                    var cell = definition.CellAt(origin, index);
                    Check(cell == origin + axes[i] * (index - 1) && map.BuildingAt(cell) == gate.Id &&
                        !map.IsWalkable(cell) && map.IsWalkable(cell, true),
                        $"Wrong gate cell or friendly passage at {kind} {direction} {cell}");
                }
                gates.Add(gate);
            }
        }

        var invalid = world.CheckPlacement(1, BuildingKind.WoodGate, new Vector2I(10, 10), (GateDirection)4);
        Check(invalid == CommandResult.Invalid, "Invalid gate direction was accepted");
        Check(world.CheckPlacement(1, BuildingKind.WoodGate, new Vector2I(22, 10), GateDirection.AlongX) ==
            CommandResult.Occupied, "A gate must reject an occupied endpoint");

        var copy = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out var snapshotMap, buildingTrial: true);
        foreach (var gate in gates)
        {
            var restored = copy.Buildings.Values.Single(building => building.Origin == gate.Origin);
            Check(restored.Definition.Kind == gate.Definition.Kind &&
                restored.Definition.Direction == gate.Definition.Direction && restored.Definition.CellCount == 3 &&
                snapshotMap.BuildingAt(restored.Origin + restored.Definition.GateAxis) == restored.Id,
                $"Save lost {gate.Definition.Kind} direction {gate.Definition.Direction}");
        }

        var worksiteGate = gates.Single(gate =>
            gate.Definition.Kind == BuildingKind.WoodGate && gate.Definition.Direction == GateDirection.AlongX);
        var stationary = world.Spawn(1, (Vector2)worksiteGate.Origin + new Vector2(0.5f, 0.5f));
        var teammate = world.Spawn(2, new Vector2(17.5f, 10.5f));
        var formation = Enumerable.Range(0, 8)
            .Select(index => world.Spawn(1, new Vector2(62.5f, 10.5f + index * 0.12f))).ToArray();
        world.Enqueue(new MoveCommand(2, 1, [teammate.Id], new Vector2(23.5f, 10.5f)));
        world.Enqueue(new MoveCommand(1, ++sequence, formation.Select(unit => unit.Id).ToArray(), new Vector2(68.5f, 10.5f)));
        Check(map.BuildingAt((Vector2I)stationary.Position) == worksiteGate.Id &&
            map.IsWalkable((Vector2I)stationary.Position, true), "Friendly unit could not stand on a gate worksite");
        for (int tick = 0; tick < 200; tick++) world.Step();
        Check(worksiteGate.ProgressTicks > 0 && !worksiteGate.Complete &&
            map.BuildingAt((Vector2I)stationary.Position) == worksiteGate.Id && stationary.Destination == null,
            "A friendly unit must be allowed to stay on the construction footprint");
        Check(teammate.Position.X > 22 && teammate.Destination == null &&
            formation.All(unit => unit.Position.X > 67 && unit.Destination == null),
            "Single, allied, and formation movement orders must pass through friendly gate worksites");

        foreach (var (kind, origin) in new[]
        {
            (BuildingKind.WoodWatchtower, new Vector2I(5, 45)),
            (BuildingKind.StoneWatchtower, new Vector2I(10, 45)),
            (BuildingKind.Tower, new Vector2I(15, 45)),
            (BuildingKind.Relay, new Vector2I(20, 45))
        })
        {
            world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, kind, origin));
            world.Step();
            var building = world.Buildings.Values.Single(candidate => candidate.Origin == origin);
            Check(building.Definition.AllowsFriendlyPassage && map.IsWalkable(origin, true) && !map.IsWalkable(origin),
                $"{kind} must pass friendly units while blocking enemies");
        }

        world.SetInstantProduction(true);
        world.Step();
        var removed = gates[0];
        var removedCells = Enumerable.Range(0, removed.Definition.CellCount)
            .Select(index => removed.Definition.CellAt(removed.Origin, index)).ToArray();
        world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Demolish, BuildingId: removed.Id));
        world.Step();
        Check(removedCells.All(cell => map.BuildingAt(cell) == 0),
            $"Demolishing {removed.Definition.Kind} did not clear all three gate cells");

        var edgeOrigins = new[]
        {
            new Vector2I(127, 64), new Vector2I(127, 127), new Vector2I(64, 127), new Vector2I(127, 0)
        };
        for (int i = 0; i < directions.Length; i++)
            Check(world.CheckPlacement(1, BuildingKind.WoodGate, edgeOrigins[i], directions[i]) ==
                CommandResult.Outside, $"Out-of-bounds gate accepted for {directions[i]}");
    }

    private static void TestFriendlyPassage()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        var point = new Vector2(40.5f, 10.5f);
        var ally = world.Spawn(2, point);
        world.Enqueue(new HoldCommand(2, 1, [ally.Id]));
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tower, (Vector2I)point));
        world.Step();
        var tower = world.Buildings.Values.Single();
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Pause, BuildingId: tower.Id));
        var walker = world.Spawn(1, new Vector2(38.5f, 10.5f));
        var goal = new Vector2(41.5f, 10.5f);
        world.Enqueue(new MoveCommand(1, 3, [walker.Id], goal, Kind: UnitOrderKind.ForceMove));
        Step(world, 80);
        Check(ally.Holding && ally.Position == point && tower.Paused && tower.ProgressTicks == 1 &&
            !tower.Clearing && walker.Position == goal && walker.Destination == null,
            "A paused tower displaced a holding ally or prevented moving onto the site");
        world.Enqueue(new BuildCommand(1, 4, BuildAction.Resume, BuildingId: tower.Id));
        Step(world, tower.Definition.BuildTicks);
        Check(tower.Complete && ally.Position == point && walker.Position == goal &&
            map.IsWalkable((Vector2I)goal, true) && !map.IsWalkable((Vector2I)goal),
            "Tower completion changed friendly or enemy passage");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private void TestControls()
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        game.Sandbox = true; // M4 placement includes building a new headquarters.
        AddChild(game);
        var camera = game.GetNode<MapCamera>("Camera");
        var viewport = GetViewport();
        var size = viewport.GetVisibleRect().Size;
        Vector2 Screen(Vector2 logical) => viewport.CanvasTransform * camera.Projection.ToWorld(logical);
        void Click(Vector2 pos, MouseButton button = MouseButton.Left)
        {
            foreach (bool pressed in new[] { true, false })
                viewport.PushInput(new InputEventMouseButton
                    { Position = pos, ButtonIndex = button, Pressed = pressed }, true);
        }
        void Press(Key key) => viewport.PushInput(new InputEventKey { Keycode = key, Pressed = true }, true);

        camera.ZoomAt(size / 2, 0.75f);
        var soldier = game.World.Units.Values.First();
        Click(Screen(soldier.Position));
        Press(Key.B);
        Click(new Vector2(size.X / 2 - 80, size.Y - 98));
        Click(Screen(new Vector2(68.5f, 60.5f)));
        Click(Screen(new Vector2(65.5f, 65.5f)), MouseButton.Right);
        game.World.Step();
        var hq = game.World.Buildings.Values.Single();
        Check(hq.Definition.Kind == BuildingKind.Headquarters && hq.Origin == new Vector2I(68, 60),
            "Build bar placement");
        Check(game.Orders.Selected.Contains(soldier.Id) && !soldier.Destination.HasValue, "Tool lost selection or issued move");
        Press(Key.B);
        Press(Key.Key3);
        Click(Screen(new Vector2(60.5f, 60.5f)));
        Press(Key.Escape);
        game.World.Step();
        var reserved = game.World.Buildings.Values.Single(b => b.Origin == new Vector2I(60, 60));
        Check(!reserved.Clearing && reserved.ProgressTicks > 0,
            "Tower did not permit friendly passage during construction");
        Step(game.World, 30);
        Check(reserved.ProgressTicks > 0, "Tower construction stopped while friendly units occupied its footprint");
        Press(Key.Tab);
        Press(Key.B);
        Press(Key.Key3);
        Click(Screen(new Vector2(62.5f, 68.5f)));
        Press(Key.Escape);
        Click(Screen(new Vector2(63.5f, 57.5f)), MouseButton.Right);
        game.World.Step();
        Check(game.World.Buildings.Values.Any(b => b.Definition.Kind == BuildingKind.Tower &&
            b.Origin == new Vector2I(62, 68)) && soldier.Destination.HasValue, "Top-down build or return to move");
        Press(Key.Tab);
        camera.PanBy(new Vector2(0, 10000));
        var last = Screen(new Vector2(127.5f, 127.5f));
        Press(Key.B);
        Press(Key.Key2);
        Click(last);
        game.World.Step();
        Check(viewport.GetVisibleRect().HasPoint(last) && game.World.Buildings.Values.Any(b => b.Origin == new Vector2I(127, 127)),
            $"Cannot build at far corner under HUD at {last}");
        game.QueueFree();
    }

    private static void Step(UnitWorld world, int ticks)
    {
        for (int i = 0; i < ticks; i++) world.Step();
    }

    private static void TestPlacement()
    {
        var s = new Scenario();
        var changes = new List<BuildingChange>();
        s.Map.BuildingChanged += changes.Add;
        int version = s.Map.Version;
        int points = s.World.Points(1);
        int sequence = 0;
        foreach (var (kind, size, origin) in new[]
        {
            (BuildingKind.Headquarters, 4, new Vector2I(64, 80)),
            (BuildingKind.Tower, 2, new Vector2I(70, 80)),
            (BuildingKind.Wall, 1, new Vector2I(74, 80))
        })
        {
            s.Place(1, ++sequence, kind, origin);
            var building = s.World.Buildings.Values.Single(b => b.Origin == origin);
            var definition = building.Definition;
            Check(definition.Kind == kind && definition.Size == size && building.OwnerId == 1 &&
                building.Health == definition.MaxHealth, "Building definition or health");
            points -= definition.Cost;
            Check(s.World.Points(1) == points, "Placement cost");
            for (int y = 0; y < definition.Size; y++)
            for (int x = 0; x < definition.Size; x++)
            {
                var cell = origin + new Vector2I(x, y);
                Check(s.Map.BuildingAt(cell) == building.Id && !s.Map.IsWalkable(cell), "Incomplete footprint");
            }
            Check(s.Map.Version == ++version && changes.Count == sequence, "Placement version");
        }

        var occupied = new Vector2I(82, 80);
        s.World.SpawnZombie((Vector2)occupied + Vector2.One * 0.5f);
        foreach (var (origin, error) in new[]
        {
            (new Vector2I(126, 126), CommandResult.Outside),
            (new Vector2I(-1, 7), CommandResult.Outside),
            (new Vector2I(69, 52), CommandResult.BadTerrain),
            (new Vector2I(47, 64), CommandResult.BadTerrain),
            (new Vector2I(63, 79), CommandResult.Occupied),
            (new Vector2I(79, 78), CommandResult.Occupied)
        })
        {
            int before = s.World.Buildings.Count;
            Check(s.World.CheckPlacement(1, BuildingKind.Headquarters, origin) == error, "Preview mismatch");
            s.Place(1, ++sequence, BuildingKind.Headquarters, origin, error);
            Check(s.World.Buildings.Count == before && s.World.Points(1) == points &&
                s.Map.Version == version && changes.Count == 3, "Rejected placement changed state");
        }
        Check(s.Map.BuildingAt(new Vector2I(63, 79)) == 0 &&
            s.Map.BuildingAt(new Vector2I(79, 78)) == 0, "Partial footprint");
        s.World.EnqueueEdit(new Vector2I(64, 80), TerrainEdit.PlaceRock);
        s.World.Step();
        Check(s.Map[new Vector2I(64, 80)] == Terrain.Grass && s.Map.Version == version, "Edited building terrain");
    }

    private static bool Inside(Unit unit, Vector2I origin, int size)
    {
        Vector2 p = unit.Position;
        return p.X >= origin.X && p.Y >= origin.Y &&
            p.X < origin.X + size && p.Y < origin.Y + size;
    }

    private static void TestEvacuation()
    {
        foreach (var kind in new[] { BuildingKind.Wall, BuildingKind.Headquarters })
        {
            var s = new Scenario();
            var definition = BuildingDefinition.For(kind);
            var origin = new Vector2I(66, 82);
            var center = (Vector2)origin + Vector2.One * 0.5f;
            var own = s.World.Spawn(1, center);
            // The other player is an ally and can also move out of the footprint.
            var ally = definition.Size > 1
                ? s.World.Spawn(2, center + Vector2.One) : s.World.Spawn(2, center + new Vector2(0.25f, 0.25f));
            int points = s.World.Points(1);
            int version = s.Map.Version;
            var a = own.Position;
            var b = ally.Position;
            Check(s.World.CheckPlacement(1, kind, origin) == CommandResult.Success,
                "Preview rejected an evacuable footprint");
            Check(s.World.Tick == 0 && s.Map.Version == version && s.World.Points(1) == points &&
                s.World.Buildings.Count == 0 && own.Position == a && ally.Position == b,
                "Preview changed world state");
            var command = new BuildCommand(1, 1, BuildAction.Place, kind, origin);
            s.World.Enqueue(command);
            s.World.Enqueue(command);
            s.World.Step();
            Check(s.Results.SequenceEqual([CommandResult.Success, CommandResult.Duplicate]),
                "Duplicate placement was accepted");
            var building = s.World.Buildings.Values.Single();
            Check(s.World.Points(1) == points - definition.Cost && s.World.Points(2) == 500,
                "Evacuation charged twice or charged the ally");
            Check(building.Clearing && building.ProgressTicks == 0,
                "Construction started before the footprint cleared");
            Check(own.Position.DistanceTo(a) <= own.Definition.MoveSpeed / UnitWorld.TicksPerSecond + 0.001f &&
                ally.Position.DistanceTo(b) <= ally.Definition.MoveSpeed / UnitWorld.TicksPerSecond + 0.001f,
                "Evacuation teleported a unit");
            for (int i = 0; i < 160 && building.Clearing; i++)
            {
                s.World.Step();
                if (building.Clearing)
                {
                    Check(building.ProgressTicks == 0, "Clearing advanced construction");
                    Check(!s.World.Events.Any(e => e.Kind == CombatEventKind.Noise && e.SourceId == building.Id),
                        "Clearing emitted construction noise");
                }
            }
            Check(!building.Clearing && !Inside(own, origin, definition.Size) &&
                !Inside(ally, origin, definition.Size) && building.ProgressTicks > 0,
                "Units did not clear the footprint and start construction");
            Check(s.World.Events.Count(e => e.Kind == CombatEventKind.Noise && e.SourceId == building.Id) == 1,
                "Construction did not emit one noise on starting");
            Check(s.World.Points(1) == points - definition.Cost, "Construction charged again");
        }

        var queued = new Scenario();
        var walker = queued.World.Spawn(1, new Vector2(66.5f, 82.5f));
        var holder = queued.World.Spawn(2, new Vector2(67.5f, 83.5f));
        var first = new Vector2(74.5f, 82.5f);
        var second = new Vector2(78.5f, 85.5f);
        queued.World.Enqueue(new MoveCommand(1, 1, [walker.Id], first));
        queued.World.Enqueue(new MoveCommand(1, 2, [walker.Id], second, Append: true));
        queued.World.Enqueue(new HoldCommand(2, 1, [holder.Id]));
        queued.World.Step();
        var origin2 = new Vector2I(66, 82);
        queued.Place(1, 3, BuildingKind.Headquarters, origin2);
        bool reachedFirst = false;
        for (int i = 0; i < 400; i++)
        {
            queued.World.Step();
            if (walker.Destination == second) reachedFirst = true;
        }
        Check(reachedFirst && walker.Destination == null && walker.Position.DistanceTo(second) < 0.1f,
            "Evacuation discarded the original move queue");
        Check(holder.Holding && !Inside(holder, origin2, 4), "Evacuation discarded allied hold");
    }

    private static void TestReservation()
    {
        var s = new Scenario();
        var cell = new Vector2I(66, 82);
        var exit = cell + Vector2I.Right;
        var a = s.World.Spawn(1, new Vector2(66.25f, 82.25f));
        var b = s.World.Spawn(2, new Vector2(66.75f, 82.75f));
        var outside = s.World.Spawn(2, (Vector2)exit + Vector2.One / 2);
        foreach (var direction in new[] { Vector2I.Up, Vector2I.Down, Vector2I.Left })
            s.World.EnqueueEdit(cell + direction, TerrainEdit.PlaceRock);
        s.World.Step();
        s.Place(1, 1, BuildingKind.Wall, cell);
        var site = s.World.Buildings.Values.Single();
        Check(site.Clearing && s.Map.BuildingAt(cell) == site.Id, "Site was not reserved");
        s.World.EnqueueEdit(exit, TerrainEdit.PlaceRock);
        s.Place(2, 1, BuildingKind.Wall, exit, CommandResult.NoExit);
        Check(s.Map.IsWalkable(exit) && s.World.Points(2) == 500, "Last exit was sealed");
        var before = a.Position;
        s.Send(new BuildCommand(1, 2, BuildAction.Cancel, BuildingId: site.Id), CommandResult.Success);
        Step(s.World, 10);
        Check(s.World.Points(1) == 500 && s.Map.IsWalkable(cell) && a.Position == before &&
            s.World.CheckPlacement(2, BuildingKind.Wall, exit) == CommandResult.Success,
            "Cancellation did not refund, release exit and stop evacuation");

        s.Place(1, 3, BuildingKind.Wall, cell);
        site = s.World.Buildings.Values.Single();
        s.Send(new BuildCommand(1, 4, BuildAction.Pause, BuildingId: site.Id), CommandResult.Success);
        Step(s.World, 20);
        Check((Vector2I)a.Position == exit && (Vector2I)b.Position == exit && a.Position != b.Position &&
            a.Position != outside.Position && b.Position != outside.Position &&
            !site.Clearing && site.ProgressTicks == 0, "Paused site blocked evacuation or advanced construction");
        s.Send(new BuildCommand(1, 5, BuildAction.Resume, BuildingId: site.Id), CommandResult.Success);
        Check(site.ProgressTicks == 1, "Cleared site did not resume");
    }

    private static void TestFormationEvacuation()
    {
        var s = new Scenario();
        var squad = Enumerable.Range(0, 10).Select(i =>
            s.World.Spawn(1, new Vector2(66.5f, 82.5f + i))).ToArray();
        var target = new Vector2(78.5f, 84.5f);
        s.World.Enqueue(new MoveCommand(1, 1, squad.Select(u => u.Id).ToArray(), target,
            Kind: UnitOrderKind.AttackMove));
        s.World.Step();
        s.Place(2, 1, BuildingKind.Headquarters, new Vector2I(66, 82));
        Check(squad.All(u => u.CurrentOrder == UnitOrderKind.AttackMove), "Lost group order during evacuation");
        Step(s.World, 250);
        Check(squad.All(u => u.Destination == null && u.Position.DistanceTo(target) < 2) &&
            squad.Select(u => u.Position).Distinct().Count() == squad.Length, "Evacuating members failed to rejoin formation");
    }

    private static void TestBlockedEvacuation()
    {
        var s = new Scenario();
        var origin = new Vector2I(82, 82);
        var unit = s.World.Spawn(1, (Vector2)origin + Vector2.One * 0.5f);
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
            if (x != 0 || y != 0)
                s.World.EnqueueEdit(origin + new Vector2I(x, y), TerrainEdit.PlaceRock);
        s.World.Step();
        int points = s.World.Points(1), version = s.Map.Version;
        var position = unit.Position;
        Check(s.World.CheckPlacement(1, BuildingKind.Wall, origin) == CommandResult.NoExit,
            "Sealed unit did not report no exit");
        s.Send(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, origin), CommandResult.NoExit);
        Check(s.World.Buildings.Count == 0 && s.World.Points(1) == points &&
            s.Map.Version == version && unit.Position == position, "Failed evacuation changed state");

        var mixed = new Scenario();
        mixed.World.Spawn(1, new Vector2(66.5f, 82.5f));
        mixed.World.SpawnZombie(new Vector2(67.5f, 83.5f));
        var tower = new Vector2I(66, 82);
        var preview = mixed.World.CheckPlacement(1, BuildingKind.Tower, tower);
        Check(preview != CommandResult.Success, "Preview allowed a zombie in the footprint");
        mixed.Send(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tower, tower), preview);
        Check(mixed.World.Buildings.Count == 0 && mixed.World.Points(1) == 500,
            "Zombie-blocked placement charged or reserved");
    }

    private static void TestOwnershipAndLifecycle()
    {
        var s = new Scenario();
        var cell = new Vector2I(65, 80);
        int initial = s.World.Points(1);
        int other = s.World.Points(2);
        s.World.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, cell));
        s.World.Enqueue(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Wall, cell));
        s.World.Step();
        Check(s.Results.Count == 2 && s.Results[0] == CommandResult.Success &&
            s.Results[1] == CommandResult.Occupied, "Contested placement");
        var b = s.World.Buildings.Values.Single();
        int cost = b.Definition.Cost;
        Check(b.OwnerId == 1 && s.World.Points(1) == initial - cost &&
            s.World.Points(2) == other, "Independent balances");
        s.Send(new BuildCommand(2, 2, BuildAction.Pause, BuildingId: b.Id), CommandResult.Forbidden);
        s.Send(new BuildCommand(2, 3, BuildAction.Cancel, BuildingId: b.Id), CommandResult.Forbidden);
        s.Send(new BuildCommand(2, 4, BuildAction.Demolish, BuildingId: b.Id), CommandResult.Forbidden);
        int version = s.Map.Version;
        s.Send(new BuildCommand(1, 2, BuildAction.Pause, BuildingId: b.Id), CommandResult.Success);
        int progress = b.ProgressTicks;
        Step(s.World, 5);
        Check(b.Paused && b.ProgressTicks == progress && s.Map.BuildingAt(cell) == b.Id &&
            s.Map.Version == version && s.World.Points(1) == initial - cost, "Pause changed reservation");
        s.Send(new BuildCommand(1, 3, BuildAction.Resume, BuildingId: b.Id), CommandResult.Success);
        Check(!b.Paused && b.ProgressTicks > progress && s.Map.Version == version &&
            s.World.Points(1) == initial - cost, "Resume changed reservation");
        Step(s.World, b.Definition.BuildTicks);
        Check(b.Complete, "Construction did not finish");
        s.Send(new BuildCommand(2, 5, BuildAction.Demolish, BuildingId: b.Id), CommandResult.Forbidden);
        s.Send(new BuildCommand(1, 4, BuildAction.Cancel, BuildingId: b.Id), CommandResult.Invalid);
        s.Send(new BuildCommand(1, 5, BuildAction.Demolish, BuildingId: b.Id), CommandResult.Success);
        Check(s.World.Buildings.Count == 0 && s.Map.BuildingAt(cell) == 0 &&
            s.Map.Version == version + 1 && s.World.Points(1) == initial - cost, "Demolition");
        s.Place(1, 6, BuildingKind.Tower, cell);
        var tower = s.World.Buildings.Values.Single();
        s.Send(new BuildCommand(1, 7, BuildAction.Cancel, BuildingId: b.Id), CommandResult.Invalid);
        s.Send(new BuildCommand(1, 8, BuildAction.Cancel, BuildingId: tower.Id), CommandResult.Success);
        s.Send(new BuildCommand(1, 9, BuildAction.Cancel, BuildingId: tower.Id), CommandResult.Invalid);
        Check(s.World.Buildings.Count == 0 && s.Map.BuildingAt(cell) == 0 && s.Map.BuildingAt(cell + Vector2I.One) == 0 &&
            s.World.Points(1) == initial - cost, "Cancellation refund");
    }

    private static void TestBudget()
    {
        var s = new Scenario();
        int initial = s.World.Points(1);
        int cost = BuildingDefinition.Headquarters.Cost;
        int count = initial / cost;
        for (int i = 0; i < count; i++)
            s.Place(1, i + 1, BuildingKind.Headquarters, new Vector2I(60 + i * 5, 85));
        int version = s.Map.Version;
        s.Place(1, count + 1, BuildingKind.Headquarters, new Vector2I(60 + count * 5, 85),
            CommandResult.InsufficientPoints);
        Check(s.World.Points(1) == initial - count * cost && s.Map.Version == version &&
            s.World.Buildings.Count == count, "Insufficient points changed state");
        s.Place(3, 1, BuildingKind.Wall, new Vector2I(85, 80), CommandResult.Forbidden);
        s.Place(2, 1, (BuildingKind)999, new Vector2I(85, 80), CommandResult.Invalid);
    }

    private static void TestSequences()
    {
        var s = new Scenario();
        var unit = s.World.Spawn(1, new Vector2(64.5f, 80.5f));
        var accepted = new List<bool>();
        s.World.CommandResolved += (_, ok) => accepted.Add(ok);
        s.World.Enqueue(new MoveCommand(1, 1, new[] { unit.Id }, new Vector2(66.5f, 80.5f)));
        s.World.Step();
        s.Place(1, 1, BuildingKind.Wall, new Vector2I(70, 80), CommandResult.Duplicate);
        s.Place(1, 2, BuildingKind.Wall, new Vector2I(70, 80));
        s.World.Enqueue(new MoveCommand(1, 2, new[] { unit.Id }, new Vector2(68.5f, 80.5f)));
        s.World.Step();
        Check(accepted.SequenceEqual(new[] { true, false }), "Move/build sequence not shared");
    }

    private static void TestReopening()
    {
        var s = new Scenario();
        var gate = new Vector2I(90, 95);
        s.World.EnqueueEdit(gate, TerrainEdit.Dig);
        s.World.EnqueueEdit(gate + Vector2I.Right, TerrainEdit.Dig);
        s.World.Step();
        var unit = s.World.Spawn(1, new Vector2(75.5f, 95.5f));
        var target = new Vector2(97.5f, 95.5f);
        s.World.Enqueue(new MoveCommand(1, 1, [unit.Id], target));
        Step(s.World, 5);
        s.Place(2, 1, BuildingKind.Wall, gate);
        var wall = s.World.Buildings.Values.Single();
        Step(s.World, wall.Definition.BuildTicks + 160);
        Check(unit.Waiting && unit.Destination == target &&
            unit.Position.DistanceTo(new Vector2(89.5f, 95.5f)) < 0.8f,
            "Unit did not approach sealed gate");
        int searches = s.World.SearchCount;
        Step(s.World, 40);
        Check(s.World.SearchCount == searches, "Repeated search while sealed");
        s.Send(new BuildCommand(2, 2, BuildAction.Demolish, BuildingId: wall.Id), CommandResult.Success);
        Check(unit.Position != unit.PreviousPosition, "Opening did not resume movement in the same tick");
        Step(s.World, 160);
        Check(unit.Position == target, "Original order did not survive construction");
    }

    private static void TestBuildingTarget()
    {
        var s = new Scenario();
        s.Place(1, 1, BuildingKind.Headquarters, new Vector2I(70, 80));
        var headquarters = s.World.Buildings.Values.Single();
        var unit = s.World.Spawn(1, new Vector2(66.5f, 80.5f));
        var target = new Vector2(70.5f, 80.5f);
        s.World.Enqueue(new MoveCommand(1, 2, [unit.Id], target));
        Step(s.World, 80);
        Check(unit.Waiting && unit.Destination == target &&
            unit.Position.DistanceTo(new Vector2(69.5f, 80.5f)) < 0.8f, "Building target not approached");
        int searches = s.World.SearchCount;
        Step(s.World, headquarters.Definition.BuildTicks - 80);
        Check(s.World.SearchCount == searches, "Building target repeatedly searched");
        s.Send(new BuildCommand(1, 3, BuildAction.Demolish, BuildingId: headquarters.Id), CommandResult.Success);
        Step(s.World, 80);
        Check(unit.Position == target && unit.Destination == null, "Demolition did not restore target");
    }

    private static void TestRerouting(int count)
    {
        var s = new Scenario();
        var grid = new GridNavigation(s.Map);
        var units = new List<Unit>();
        for (int i = 0; i < count; i++)
            units.Add(s.World.Spawn(1, new Vector2(64.5f + (i % 3) * 0.8f, 80.5f + (i / 3) * 0.8f)));
        var wall = new Vector2I(69, 80);
        var target = new Vector2(76.5f, 80.5f);
        s.World.Enqueue(new MoveCommand(1, 1, units.Select(u => u.Id).ToArray(), target));
        s.World.Step();
        s.Place(1, 2, BuildingKind.Wall, wall);
        var building = s.World.Buildings.Values.Single();
        Check(!s.Map.IsWalkable(wall) && !grid.Clear(new Vector2(68.5f, 80.5f), new Vector2(70.5f, 80.5f)),
            "Wall did not block immediately");
        bool detoured = false;
        for (int i = 0; i < 200; i++)
        {
            s.World.Step();
            foreach (var unit in units)
            {
                Check(grid.Clear(unit.PreviousPosition, unit.Position), "Unit crossed wall");
                if (Math.Abs(unit.Position.X - 69.5f) < 0.6f && Math.Abs(unit.Position.Y - 80.5f) > 0.5f)
                    detoured = true;
            }
        }
        Check(units.All(u => u.Destination == null), "Units failed to arrive around wall");
        // A single unit's direct path runs through the wall cell.
        if (count == 1) Check(detoured, "Unit did not detour");
        s.Send(new BuildCommand(1, 3, BuildAction.Demolish, BuildingId: building.Id), CommandResult.Success);
        Check(s.Map.IsWalkable(wall), "Demolished wall still blocks");
        var path = grid.FindPath(new Vector2I(68, 80), new Vector2I(70, 80));
        Check(path != null && path.Contains(wall), "New path did not use cleared cell");
        s.World.Enqueue(new MoveCommand(1, 4, units.Select(u => u.Id).ToArray(), new Vector2(64.5f, 80.5f)));
        Step(s.World, 200);
        Check(units.All(u => u.Destination == null && u.Position.X < 66), "Return movement failed");
    }
}
