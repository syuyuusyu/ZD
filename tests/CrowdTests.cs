using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

public partial class CrowdTests : Node
{
    public override void _Ready()
    {
        try
        {
            TestAvoidance();
            TestPassage();
            TestAlternateEntrance();
            TestDistantBridge();
            TestSplitOrder(2);
            TestSplitOrder(3);
            TestWaypointStagger();
            TestBlockedWaypoint();
            Benchmark();
            GD.Print("ZD_CROWD_OK");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_CROWD_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestAlternateEntrance()
    {
        var map = new TestMap();
        var grid = new GridNavigation(map);
        var world = new UnitWorld(map);
        var entrance = new Vector2I(90, 92);
        world.EnqueueEdit(entrance, TerrainEdit.Dig);
        world.EnqueueEdit(entrance + Vector2I.Right, TerrainEdit.Dig);
        world.Step();
        March(world, new Vector2(65, 92), 4, 3, new Vector2(97.5f, 95.5f));
        for (int i = 0; i < 10; i++) world.Step();
        Check(world.Units.Values.All(u => u.Position.X > 66), "Did not approach first entrance");
        world.EnqueueEdit(entrance, TerrainEdit.PlaceRock);
        for (int i = 0; i < 300; i++)
        {
            world.Step();
            foreach (var unit in world.Units.Values)
                Check(grid.Clear(unit.PreviousPosition, unit.Position), "Crossed closed entrance");
        }
        Check(world.Units.Values.All(u => u.Waiting) && world.FlowBuilds <= 4, "Closed entrance");
        int searches = world.SearchCount;
        for (int i = 0; i < 40; i++) world.Step();
        Check(world.SearchCount == searches, "Repeated closed entrance search");

        var alternate = new Vector2I(98, 102);
        world.EnqueueEdit(alternate, TerrainEdit.Dig);
        world.EnqueueEdit(alternate + Vector2I.Up, TerrainEdit.Dig);
        var crossed = new HashSet<int>();
        for (int i = 0; i < 500; i++)
        {
            world.Step();
            foreach (var unit in world.Units.Values)
            {
                Check(grid.Clear(unit.PreviousPosition, unit.Position), "Crossed enclosure wall");
                if ((Vector2I)unit.Position == alternate) crossed.Add(unit.Id);
            }
        }
        Check(crossed.Count == 12 && world.FlowBuilds <= 6 && world.Units.Values.All(u => u.Destination == null),
            "Failed to reroute through alternate entrance");
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private static void TestAvoidance()
    {
        var world = new UnitWorld(new TestMap());
        var a = world.Spawn(1, new Vector2(10, 16));
        world.Spawn(1, new Vector2(10.45f, 16));
        world.Enqueue(new MoveCommand(1, 1, [a.Id], new Vector2(14, 16)));
        world.Step();
        Check(a.Position.Y != 16 && a.Position.X > 10, "No sideways separation");
        for (int i = 0; i < 50; i++) world.Step();
        Check(a.Position == new Vector2(14, 16), "Avoidance prevented arrival");
    }

    private static void March(UnitWorld world, Vector2 origin, int width, int height, Vector2 goal)
    {
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
            world.Spawn(1, origin + new Vector2(x, y) * 0.8f);
        world.Enqueue(new MoveCommand(1, 1, world.Units.Keys.ToArray(), goal));
    }

    private static void TestPassage()
    {
        var map = new TestMap();
        var grid = new GridNavigation(map);
        var world = new UnitWorld(map);
        March(world, new Vector2(10, 30), 6, 5, new Vector2(50.5f, 32.5f));
        var passed = new HashSet<int>();
        for (int i = 0; i < 700; i++)
        {
            world.Step();
            foreach (var u in world.Units.Values)
            {
                Check(grid.Clear(u.PreviousPosition, u.Position), "Crossed a ridge");
                if ((Vector2I)u.Position == new Vector2I(30, 32)) passed.Add(u.Id);
            }
            if (world.Units.Values.All(u => u.Destination == null)) break;
        }
        Check(passed.Count == 30 && world.Units.Values.All(u => u.Destination == null && u.Position.X > 44),
            $"Passage throughput {passed.Count}/30");
        GD.Print($"ZD_PASSAGE passed={passed.Count} ticks={world.Tick}");
    }

    private static void TestDistantBridge()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        // Only the eastern end of this pier connects to land.
        for (int x = 53; x <= 59; x++)
        for (int y = 64; y <= 66; y++)
            if (x <= 55 || y == 65) world.EnqueueEdit(new Vector2I(x, y), TerrainEdit.BuildBridge);
        world.Step();
        March(world, new Vector2(100, 64), 4, 3, new Vector2(54.5f, 65.5f));
        world.Step();
        Check(world.FlowBuilds == 1 && world.Units.Values.All(u => u.Position != u.PreviousPosition), "Initial flow");
        var link = new Vector2I(58, 65);
        world.EnqueueEdit(link, TerrainEdit.RemoveBridge);
        world.Step();
        var grid = new GridNavigation(map);
        for (int i = 0; i < 1000; i++)
        {
            foreach (var u in world.Units.Values)
                Check(grid.Clear(u.PreviousPosition, u.Position), "Crossed removed bridge");
            world.Step();
        }
        // The north-west shore (51,62) is closer to the pier than its eastern entrance.
        var shore = new Vector2I(51, 62);
        Check(world.Units.Values.Any(u => (Vector2I)u.Position == shore) &&
            world.Units.Values.All(u => u.Waiting && u.Destination == new Vector2(54.5f, 65.5f) &&
                u.Position.DistanceTo((Vector2)shore + Vector2.One / 2) < 3), "Group did not approach nearest shore");
        var positions = world.Units.Values.Select(u => u.Position).ToArray();
        for (int i = 0; i < positions.Length; i++)
        for (int j = 0; j < i; j++)
            Check(positions[i].DistanceTo(positions[j]) > 0.1f, "Waiting group overlap");
        int searches = world.SearchCount;
        int flows = world.FlowBuilds;
        for (int i = 0; i < 100; i++) world.Step();
        Check(world.SearchCount == searches && world.FlowBuilds == flows && flows <= 4,
            "Repeated unreachable group search");
        world.EnqueueEdit(link, TerrainEdit.BuildBridge);
        for (int i = 0; i < 700; i++) world.Step();
        Check(world.FlowBuilds <= 6 && world.Units.Values.All(u => u.Destination == null && u.Position.X < 56),
            "Group did not cross restored bridge");
        var occupied = (Vector2I)world.Units.Values.First().Position;
        world.EnqueueEdit(occupied, TerrainEdit.RemoveBridge);
        world.Step();
        Check(map[occupied] == Terrain.Bridge, "Removed occupied bridge");
    }

    private static void TestSplitOrder(int count)
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        // One soldier can reach the target already. The others share an isolated tile.
        var cell = new Vector2I(12, 12);
        foreach (var offset in new[] { Vector2I.Left, Vector2I.Right, Vector2I.Up, Vector2I.Down })
            world.EnqueueEdit(cell + offset, TerrainEdit.PlaceRock);
        world.Step();
        var free = world.Spawn(1, new Vector2(20.5f, 12.5f));
        var trapped = Enumerable.Range(0, count)
            .Select(i => world.Spawn(1, new Vector2(12.1f, 12.2f + i * 0.3f))).ToArray();
        var goal = new Vector2(18.5f, 12.5f);
        world.Enqueue(new MoveCommand(1, 1, world.Units.Keys.ToArray(), goal));
        for (int i = 0; i < 80; i++) world.Step();
        Check(free.Position == goal && free.Destination == null, "Reachable order member held back");
        Check(trapped.All(u => u.Waiting && u.Position.X > 12.1f && (Vector2I)u.Position == cell) &&
            trapped.Select(u => u.Position).Distinct().Count() == count, "Trapped soldiers failed to spread out");
        var redirect = new Vector2(12.2f, 12.5f);
        world.Enqueue(new MoveCommand(1, 2, [trapped[0].Id], redirect));
        world.EnqueueEdit(cell + Vector2I.Right, TerrainEdit.Dig);
        for (int i = 0; i < 100; i++) world.Step();
        Check(trapped[0].Position == redirect && free.Position == goal &&
            trapped.Skip(1).All(u => u.Destination == null && u.Position.DistanceTo(goal) < 1) &&
            world.Units.Values.Select(u => u.Position).Distinct().Count() == count + 1, "Regrouping after partial arrival");
    }

    private static void TestWaypointStagger()
    {
        var world = new UnitWorld(new TestMap());
        var slow = world.Spawn(1, new Vector2(10.5f, 16.5f));
        var fast = world.Spawn(1, new Vector2(20.5f, 16.5f));
        var waypoint = new Vector2(25.5f, 16.5f);
        var goal = new Vector2(29.5f, 16.5f);
        int[] ids = [slow.Id, fast.Id];
        world.Enqueue(new MoveCommand(1, 1, ids, waypoint));
        world.Enqueue(new MoveCommand(1, 2, ids, goal, true));
        bool staggered = false;
        for (int i = 0; i < 200; i++)
        {
            world.Step();
            if (slow.Destination == waypoint && fast.Destination == goal)
                staggered = true;
        }
        Check(staggered, "Early arrival waited for the whole group at the waypoint");
        Check(slow.Destination == null && fast.Destination == null &&
            slow.Position.DistanceTo(goal) < 1 && fast.Position.DistanceTo(goal) < 1 &&
            slow.Position.DistanceTo(fast.Position) > 0.1f, "Waypoint group landing");
    }

    private static void TestBlockedWaypoint()
    {
        var world = new UnitWorld(new TestMap());
        var first = new Vector2(79.5f, 95.5f);
        var enclosed = new Vector2(97.5f, 95.5f);
        var last = new Vector2(78.5f, 84.5f);
        var gate = new Vector2I(90, 95);
        world.EnqueueEdit(gate, TerrainEdit.Dig);
        world.EnqueueEdit(gate + Vector2I.Right, TerrainEdit.Dig);
        world.Step();
        March(world, new Vector2(69, 94), 4, 3, first);
        int[] ids = world.Units.Keys.ToArray();
        world.Enqueue(new MoveCommand(1, 2, ids, enclosed, Append: true));
        world.Enqueue(new MoveCommand(1, 3, ids, last, Append: true));
        var approached = new HashSet<int>();
        for (int i = 0; i < 500; i++)
        {
            if (i == 15) world.EnqueueEdit(gate, TerrainEdit.PlaceRock);
            world.Step();
            foreach (var u in world.Units.Values)
            {
                if (u.Position.X > 87 && u.Position.X < 90 && Math.Abs(u.Position.Y - 95.5f) < 3)
                    approached.Add(u.Id);
                if (u.Destination == last)
                    Check(approached.Contains(u.Id), "Skipped newly blocked waypoint");
            }
        }
        Check(approached.Count == ids.Length && world.Units.Values.All(u =>
            u.Destination == null && u.Position.DistanceTo(last) < 2), "Group stalled at intermediate wall");
        Check(world.FlowBuilds == 4, $"Expected shared flow for each leg and one replan, got {world.FlowBuilds}");
    }

    private static void Benchmark()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        var grid = new GridNavigation(map);
        March(world, new Vector2(4, 55), 40, 25, new Vector2(100.5f, 65.5f));
        var times = new List<double>();
        for (int i = 0; i < 1500; i++)
        {
            if (i == 80) world.EnqueueEdit(new Vector2I(70, 68), TerrainEdit.PlaceRock);
            long start = Stopwatch.GetTimestamp();
            world.Step();
            times.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            foreach (var u in world.Units.Values)
                Check(grid.Clear(u.PreviousPosition, u.Position), "Crossed blocked terrain");
            if (world.Units.Values.All(u => u.Destination == null)) break;
        }
        int arrived = world.Units.Values.Count(u => u.Destination == null && u.Position.X > 86);
        Check(arrived == 1000 && world.SearchCount == 2 && world.FlowBuilds == 2, $"Mass movement: {arrived} arrived, {world.SearchCount} searches, {world.FlowBuilds} flows");
        GD.Print($"ZD_BENCH units=1000 arrived={arrived} ticks={world.Tick} flows={world.FlowBuilds} " +
            $"planning_ms={world.PlanningMs:F2} order_ms={times[0]:F2} edit_ms={times[80]:F2} " +
            $"total_ms={times.Sum():F2} avg_ms={times.Average():F3} p95_ms={times.Order().ElementAt(times.Count * 95 / 100):F3}");
    }
}
