using Godot;
using System.Collections.Generic;
using System.Diagnostics;

internal sealed class RoutePlanner(TestMap map)
{
    public GridNavigation Grid { get; } = new(map);
    public GridNavigation FriendlyGrid { get; } = new(map, friendly: true);
    public int Searches { get; private set; }
    public int FlowBuilds { get; private set; }
    public double PlanningMs { get; private set; }
    // The world plans sequentially. Smooth copies the result into the unit's own route.
    private readonly List<Vector2I> _head = new(), _tail = new();

    public FlowField Field(Vector2I goal, bool assault = false, bool friendly = false)
    {
        long start = Stopwatch.GetTimestamp();
        var field = (friendly ? FriendlyGrid : Grid).BuildFlow(goal, assault);
        Searches++;
        FlowBuilds++;
        PlanningMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        return field;
    }

    public void Plan(Unit unit, FlowField field)
    {
        unit.RouteVersion = map.Version;
        unit.Route.Clear();
        var target = unit.Slot;
        var start = (Vector2I)unit.Position;
        var end = (Vector2I)target;
        long begin = Stopwatch.GetTimestamp();
        List<Vector2I> cells;
        if (field != null)
        {
            var goal = (Vector2I)unit.FormationCenter;
            cells = _head;
            Follow(field, start, goal, cells);
            // Join the unit's final slot to the same tree, including slots around a corner.
            var tail = _tail;
            Follow(field, end, goal, tail);
            while (cells.Count > 1 && tail.Count > 1 && cells[^2] == tail[^2])
            {
                cells.RemoveAt(cells.Count - 1);
                tail.RemoveAt(tail.Count - 1);
            }
            for (int i = tail.Count - 2; i >= 0; i--) cells.Add(tail[i]);
        }
        else
        {
            Searches++;
            cells = FriendlyGrid.FindPath(start, end);
            cells?.Insert(0, start);
        }

        if (cells != null) Smooth(unit, cells, target);
        PlanningMs += Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
    }

    private static void Follow(FlowField field, Vector2I cell, Vector2I goal, List<Vector2I> path)
    {
        path.Clear();
        path.Add(cell);
        while (cell != goal)
        {
            cell = field.Next(cell).Value;
            path.Add(cell);
        }
    }

    private void Smooth(Unit unit, List<Vector2I> path, Vector2 target)
    {
        // Skip visible grass waypoints only. Never shortcut a cheaper route across a bridge.
        var from = unit.Position;
        int index = 0;
        while (index < path.Count && !FriendlyGrid.Clear(from, target, true))
        {
            // Probe longer spans directly instead of tracing every prefix of a long path.
            int next = index, limit = path.Count;
            while (next + 1 < limit)
            {
                int mid = (next + limit) / 2;
                if (FriendlyGrid.Clear(from, (Vector2)path[mid] + Vector2.One / 2, true))
                    next = mid;
                else
                    limit = mid;
            }
            var point = (Vector2)path[next] + Vector2.One / 2;
            if (point != from) unit.Route.Enqueue(point);
            from = point;
            index = next + 1;
        }
        unit.Route.Enqueue(target);
    }
}
