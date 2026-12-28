using Godot;
using System;
using System.Collections.Generic;

public partial class NavigationTests : Node
{
    private static readonly Vector2I[] Directions =
    {
        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
        new(1, 1), new(1, -1), new(-1, 1), new(-1, -1)
    };

    public override void _Ready()
    {
        try
        {
            TestEdits();
            TestNavigation();
            TestFlowVersions();
            TestSpatialIndex();
            TestBridgeRecovery();
            TestUnreachableRecovery();
            TestBlockedTargets();
            GD.Print("ZD_NAVIGATION_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_NAVIGATION_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static void TestEdits()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        var grass = new Vector2I(65, 80);
        var water = new Vector2I(59, 65);
        var occupied = new Vector2I(64, 80);
        var unit = world.Spawn(1, (Vector2)occupied + Vector2.One * 0.5f);
        var changes = new List<TerrainChange>();
        map.Changed += changes.Add;
        int version = map.Version;
        world.EnqueueEdit(occupied, TerrainEdit.PlaceRock);
        world.EnqueueEdit(new Vector2I(-1, 0), TerrainEdit.Dig);
        world.EnqueueEdit(water, TerrainEdit.PlaceRock);
        world.Step();
        Check(map[occupied] == Terrain.Grass && map.Version == version && changes.Count == 0, "Invalid edit accepted");
        world.EnqueueEdit(grass, TerrainEdit.PlaceRock);
        world.Step();
        Check(map[grass] == Terrain.Rock && map.Version > version, "Rock placement failed");
        version = map.Version;
        world.EnqueueEdit(grass, TerrainEdit.Dig);
        world.Step();
        Check(map[grass] == Terrain.Grass && map.Version > version, "Rock digging failed");
        Check(map.Cost(grass) == 10 && map.Cost(water) == int.MaxValue, "Terrain costs");
        world.EnqueueEdit(water, TerrainEdit.BuildBridge);
        world.Step();
        Check(map[water] == Terrain.Bridge && map.Cost(water) == 14, "Bridge placement and cost");
        world.EnqueueEdit(water, TerrainEdit.RemoveBridge);
        world.Step();
        Check(map[water] == Terrain.Water && !map.IsWalkable(water), "Bridge removal");
        Check(changes.Count == 4 && changes[^1] == new TerrainChange(world.Tick, 4, water, Terrain.Bridge, Terrain.Water),
            "Terrain commit metadata");
        Check(world.Units.ContainsKey(unit.Id), "Occupied unit lost");
    }

    private static bool CanStep(TestMap map, Vector2I from, Vector2I to)
    {
        if (!map.IsWalkable(from) || !map.IsWalkable(to))
            return false;
        var d = to - from;
        if (Math.Abs(d.X) > 1 || Math.Abs(d.Y) > 1 || d == Vector2I.Zero)
            return false;
        return d.X == 0 || d.Y == 0 ||
            (map.IsWalkable(from + new Vector2I(d.X, 0)) && map.IsWalkable(from + new Vector2I(0, d.Y)));
    }

    private static int StepCost(TestMap map, Vector2I from, Vector2I to)
    {
        int cost = map.Cost(to);
        return from.X != to.X && from.Y != to.Y ? (cost == 14 ? 20 : 14) : cost;
    }

    // Independent reverse Dijkstra computes the optimal cost of reaching the goal.
    private static Dictionary<Vector2I, int> Distances(TestMap map, Vector2I goal)
    {
        var distances = new Dictionary<Vector2I, int> { [goal] = 0 };
        var queue = new PriorityQueue<Vector2I, int>();
        queue.Enqueue(goal, 0);
        while (queue.TryDequeue(out var cell, out int distance))
        {
            if (distances[cell] != distance)
                continue;
            foreach (var direction in Directions)
            {
                var previous = cell + direction;
                if (!CanStep(map, previous, cell))
                    continue;
                int candidate = distance + StepCost(map, previous, cell);
                if (!distances.TryGetValue(previous, out int old) || candidate < old)
                {
                    distances[previous] = candidate;
                    queue.Enqueue(previous, candidate);
                }
            }
        }
        return distances;
    }

    private static HashSet<Vector2I> Reachable(TestMap map, Vector2I goal)
    {
        var visited = new HashSet<Vector2I> { goal };
        var queue = new Queue<Vector2I>();
        queue.Enqueue(goal);
        while (queue.TryDequeue(out var cell))
            foreach (var direction in Directions)
            {
                var next = cell + direction;
                if (CanStep(map, cell, next) && visited.Add(next))
                    queue.Enqueue(next);
            }
        return visited;
    }

    private static void TestNavigation()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        world.EnqueueEdit(new Vector2I(59, 65), TerrainEdit.BuildBridge);
        world.Step();
        world.EnqueueEdit(new Vector2I(65, 80), TerrainEdit.PlaceRock);
        world.Step();
        var navigation = new GridNavigation(map);

        Check(!navigation.Clear(new Vector2(64.5f, 80.5f), new Vector2(66.5f, 80.5f)),
            "Long segment crossed rock");
        Check(!navigation.Clear(new Vector2(64.5f, 80.5f), new Vector2(65.5f, 81.5f), out var blocked) &&
            blocked == new Vector2I(65, 80),
            "Diagonal cut through rock corner");
        Check(navigation.Clear(new Vector2(63.5f, 81.5f), new Vector2(67.5f, 81.5f)),
            "Clear segment rejected");
        Check(!navigation.Clear(new Vector2(-0.5f, 81.5f), new Vector2(1.5f, 81.5f)),
            "Outside segment accepted");

        foreach (var goal in new[] { new Vector2I(66, 81), new Vector2I(97, 95), new Vector2I(59, 65) })
        {
            var distances = Distances(map, goal);
            var reachable = Reachable(map, goal);
            var flow = navigation.BuildFlow(goal);
            Check(reachable.Count == distances.Count, "Reference reachability disagrees");
            for (int y = 0; y < TestMap.Size; y++)
            for (int x = 0; x < TestMap.Size; x++)
            {
                var cell = new Vector2I(x, y);
                bool canReach = reachable.Contains(cell);
                Check(flow.Reachable(cell) == canReach, $"Flow reachability at {cell} to {goal}");
                var next = flow.Next(cell);
                if (!canReach)
                    Check(next == null, $"Unreachable flow at {cell}");
                else if (cell == goal)
                    Check(next == goal, "Flow goal");
                else
                    Check(next is Vector2I n && CanStep(map, cell, n) &&
                        distances.TryGetValue(n, out int remaining) &&
                        distances[cell] == StepCost(map, cell, n) + remaining, $"Nonoptimal flow at {cell} to {goal}");
            }

            foreach (var start in new[] { new Vector2I(64, 80), new Vector2I(55, 75),
                         new Vector2I(97, 95), new Vector2I(20, 32), goal })
            {
                var path = navigation.FindPath(start, goal);
                if (!reachable.Contains(start))
                {
                    Check(path == null, $"Unreachable path {start} to {goal}");
                    continue;
                }
                Check(path != null, $"Missing path {start} to {goal}");
                int cost = 0;
                var previous = start;
                foreach (var cell in path)
                {
                    Check(CanStep(map, previous, cell), $"Illegal path step {previous} to {cell}");
                    cost += StepCost(map, previous, cell);
                    previous = cell;
                }
                Check(previous == goal && cost == distances[start], $"Nonoptimal path {start} to {goal}");
            }
        }
    }

    private static void TestFlowVersions()
    {
        var map = new TestMap();
        var grid = new GridNavigation(map);
        var goal = new Vector2I(67, 80);
        var cell = goal + Vector2I.Left;
        var friendly = new GridNavigation(map, friendly: true);
        var gate = EconomyRules.Building(BuildingKind.WoodGate).Definition with { Direction = GateDirection.AlongY };
        map.SetBuilding(cell, gate, 1, 0);
        Check(friendly.BuildFlow(goal).Next(cell) == goal && !grid.BuildFlow(goal).Reachable(cell) &&
            friendly.FindPath(cell, goal) != null && grid.FindPath(cell, goal) == null,
            "Friendly and enemy navigation shared gate costs");
        map.SetBuilding(cell, gate, 0, 0);
        map.SetBuilding(cell, BuildingDefinition.Wall, 1, 0);
        Check(!friendly.BuildFlow(goal).Reachable(cell), "Wall inherited demolished gate passage");
        Check(!grid.BuildFlow(goal).Reachable(cell), "Normal field crossed building");
        Check(grid.BuildFlow(goal, assault: true).Next(cell) == goal, "Siege inherited building cost");
        Check(!grid.BuildFlow(goal).Reachable(cell), "Siege leaked into normal field");
        map.SetBuilding(cell, BuildingDefinition.Wall, 0, 1);
        Check(grid.BuildFlow(goal).Next(cell) == goal, "Stale building cost after removal");
        map.TryEdit(cell, TerrainEdit.PlaceRock, 2, false);
        Check(!grid.BuildFlow(goal, assault: true).Reachable(cell), "Siege crossed rock");
        map.TryEdit(cell, TerrainEdit.Dig, 3, false);
        Check(grid.BuildFlow(goal, assault: true).Next(cell) == goal, "Stale terrain cost after digging");
    }

    private static void TestSpatialIndex()
    {
        var world = new UnitWorld(new TestMap());
        var first = world.Spawn(1, new Vector2(64.5f, 80.5f));
        var second = world.Spawn(1, new Vector2(70.5f, 80.5f));
        var near = world.QueryRadius(first.Position, 1);
        Check(near.Count == 1 && near[0].Id == first.Id, "Spawn spatial index");
        world.Enqueue(new MoveCommand(1, 1, new[] { first.Id }, new Vector2(68.5f, 80.5f)));
        for (int i = 0; i < 30; i++)
            world.Step();
        Check(world.QueryRadius(new Vector2(64.5f, 80.5f), 0.5f).Count == 0, "Old bucket retained");
        near = world.QueryRadius(first.Position, 0.5f);
        Check(near.Count == 1 && near[0].Id == first.Id, "Moved unit missing");
        world.Destroy(first.Id);
        world.Destroy(second.Id);
        Check(world.QueryRadius(new Vector2(68.5f, 80.5f), 10).Count == 0, "Destroyed units indexed");
    }

    private static void TestBridgeRecovery()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        var entry = new Vector2I(59, 65);
        var inner = new Vector2I(58, 65);
        world.EnqueueEdit(inner, TerrainEdit.BuildBridge);
        world.EnqueueEdit(entry, TerrainEdit.BuildBridge);
        world.Step();
        var unit = world.Spawn(1, new Vector2(58.5f, 65.5f));
        var target = new Vector2(61.5f, 65.5f);
        world.Enqueue(new MoveCommand(1, 1, new[] { unit.Id }, target));
        world.Step();
        world.EnqueueEdit(entry, TerrainEdit.RemoveBridge);
        world.Step();
        Check(map[entry] == Terrain.Water, "Bridge removal while approaching");
        for (int i = 0; i < 60; i++)
            world.Step();
        Check(unit.Position.X < 59 && unit.Position.DistanceTo(target) > 1, "Unit crossed broken bridge");
        int searches = world.SearchCount;
        for (int i = 0; i < 60; i++)
            world.Step();
        Check(world.SearchCount == searches, "Repeated searches while bridge missing");
        world.EnqueueEdit(entry, TerrainEdit.BuildBridge);
        for (int i = 0; i < 100; i++)
            world.Step();
        Check(unit.Position.DistanceTo(target) < 0.01f, "Unit failed to cross restored bridge");
    }

    private static void TestUnreachableRecovery()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        var unit = world.Spawn(1, new Vector2(88.5f, 95.5f));
        var target = new Vector2(97.5f, 95.5f);
        world.Enqueue(new MoveCommand(1, 1, new[] { unit.Id }, target));
        for (int i = 0; i < 30; i++)
            world.Step();
        var stopped = unit.Position;
        int searches = world.SearchCount;
        for (int i = 0; i < 60; i++)
            world.Step();
        Check(unit.Waiting && unit.Destination == target && unit.Position == stopped &&
            stopped.DistanceTo(new Vector2(89.5f, 95.5f)) < 0.8f && world.SearchCount == searches,
            "Unreachable order did not approach the closest reachable cell or repeatedly searched");
        world.EnqueueEdit(new Vector2I(90, 95), TerrainEdit.Dig);
        world.EnqueueEdit(new Vector2I(91, 95), TerrainEdit.Dig);
        for (int i = 0; i < 200; i++)
            world.Step();
        Check(unit.Position.DistanceTo(target) < 0.01f, "Opened enclosure did not restore order");
    }

    private static void TestBlockedTargets()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        var unit = world.Spawn(1, new Vector2(88.5f, 95.5f));
        var rock = new Vector2(90.5f, 95.5f);
        var results = new List<bool>();
        world.CommandResolved += (_, accepted) => results.Add(accepted);
        world.Enqueue(new MoveCommand(1, 1, [unit.Id], rock));
        for (int i = 0; i < 60; i++) world.Step();
        Check(results.Count == 1 && results[0] && unit.Waiting && unit.Destination == rock &&
            unit.Position.DistanceTo(new Vector2(89.5f, 95.5f)) < 0.8f,
            "Rock target was not approached");
        var replacement = new Vector2(85.5f, 95.5f);
        world.Enqueue(new MoveCommand(1, 2, [unit.Id], replacement));
        for (int i = 0; i < 80; i++) world.Step();
        Check(results.Count == 2 && results[1] && !unit.Waiting && unit.Destination == null &&
            unit.Position.DistanceTo(replacement) < 0.01f, "New order did not replace blocked order");
    }
}
