using Godot;
using System;
using System.Collections.Generic;

public sealed class GridNavigation
{
    private static readonly Vector2I[] Directions =
    {
        new(0, -1), new(1, 0), new(0, 1), new(-1, 0),
        new(1, -1), new(1, 1), new(-1, 1), new(-1, -1)
    };

    private readonly TestMap _map;
    private readonly bool _friendly;
    private readonly int[] _regions;
    private int _regionVersion = -1;
    private readonly int[] _entryCosts;
    private int _costVersion = -1;
    private bool _terrainOnly;

    public GridNavigation(TestMap map, bool friendly = false)
    {
        _map = map;
        _friendly = friendly;
        int cellCount = map.Extent * map.Extent;
        _regions = new int[cellCount];
        _entryCosts = new int[cellCount];
    }

    // With corner cutting forbidden, every legal diagonal also has a cardinal route.
    public int Region(Vector2I cell)
    {
        if (!_map.IsWalkable(cell, _friendly)) return 0;
        if (_regionVersion != _map.Version)
        {
            Array.Clear(_regions);
            _regionVersion = _map.Version;
        }
        int index = CellIndex(cell);
        if (_regions[index] != 0) return _regions[index];

        int region = index + 1;
        var queue = new Queue<Vector2I>();
        _regions[index] = region;
        queue.Enqueue(cell);
        while (queue.TryDequeue(out var current))
        {
            for (int i = 0; i < 4; i++)
            {
                var next = current + Directions[i];
                if (!_map.IsWalkable(next, _friendly) || _regions[CellIndex(next)] != 0) continue;
                _regions[CellIndex(next)] = region;
                queue.Enqueue(next);
            }
        }
        return region;
    }

    public Vector2 ClosestReachable(Vector2 from, Vector2 target)
    {
        int region = Region((Vector2I)from);
        if (Region((Vector2I)target) == region) return target;

        // Keep the stop inside the walkable cell, even along a blocked edge.
        var best = from;
        float distance = from.DistanceSquaredTo(target);
        for (int i = 0; i < _regions.Length; i++)
        {
            if (_regions[i] != region) continue;
            Vector2 cell = IndexCell(i);
            var point = target.Clamp(cell + Vector2.One * 0.25f, cell + Vector2.One * 0.75f);
            float d = point.DistanceSquaredTo(target);
            if (d < distance || (d == distance && point.DistanceSquaredTo(from) < best.DistanceSquaredTo(from)))
            {
                distance = d;
                best = point;
            }
        }
        return best;
    }

    public List<Vector2I> FindPath(Vector2I start, Vector2I goal)
    {
        if (!_map.IsWalkable(start, _friendly) || !_map.IsWalkable(goal, _friendly))
            return null;
        if (start == goal)
            return new();

        var costs = new int[_regions.Length];
        Array.Fill(costs, int.MaxValue);
        var parents = new int[_regions.Length];
        var frontier = new PriorityQueue<Vector2I, (int Total, int Remaining, int Index)>();
        int startIndex = CellIndex(start);
        int goalIndex = CellIndex(goal);
        int heuristic = Estimate(start, goal);
        costs[startIndex] = 0;
        frontier.Enqueue(start, (heuristic, heuristic, startIndex));

        while (frontier.TryDequeue(out var current, out var priority))
        {
            int index = CellIndex(current);
            if (priority.Total != costs[index] + priority.Remaining)
                continue;

            if (current == goal)
            {
                var path = new List<Vector2I>();
                for (int i = goalIndex; i != startIndex; i = parents[i])
                    path.Add(IndexCell(i));
                path.Reverse();
                return path;
            }

            foreach (var direction in Directions)
            {
                if (!CanStep(current, direction, out _))
                    continue;

                var next = current + direction;
                int nextIndex = CellIndex(next);
                int cost = costs[index] + StepCost(_map.Cost(next, _friendly), direction);
                if (cost >= costs[nextIndex])
                    continue;

                costs[nextIndex] = cost;
                parents[nextIndex] = index;
                heuristic = Estimate(next, goal);
                frontier.Enqueue(next, (cost + heuristic, heuristic, nextIndex));
            }
        }

        return null;
    }

    public FlowField BuildFlow(Vector2I goal, bool assault = false)
    {
        int cellCount = _entryCosts.Length;
        int extent = _map.Extent;
        var nextCells = new int[cellCount];
        Array.Fill(nextCells, -1);
        if (!Passable(goal, false, assault)) return new FlowField(_map, nextCells);

        // A reverse search touches the same terrain repeatedly. Share the read-only
        // cell costs between goals until the appropriate walkability version changes.
        int version = assault ? _map.TerrainVersion : _map.Version;
        if (_costVersion != version || _terrainOnly != assault)
        {
            for (int i = 0; i < cellCount; i++)
                _entryCosts[i] = assault ? _map.TerrainCost(IndexCell(i)) : _map.Cost(IndexCell(i), _friendly);
            _terrainOnly = assault;
            _costVersion = version;
        }
        var costs = new int[cellCount];
        Array.Fill(costs, int.MaxValue);
        // A scalar priority preserves the original lexicographic (cost, index) tie-break.
        var frontier = new PriorityQueue<int, long>();
        int goalIndex = CellIndex(goal);
        costs[goalIndex] = 0;
        nextCells[goalIndex] = goalIndex;
        frontier.Enqueue(goalIndex, goalIndex);

        while (frontier.TryDequeue(out int index, out long priority))
        {
            if (priority != (long)costs[index] * cellCount + index) continue;
            var current = IndexCell(index);
            foreach (var direction in Directions)
            {
                var predecessor = current + direction;
                if (!_map.InBounds(predecessor)) continue;
                int predecessorIndex = CellIndex(predecessor);
                if (_entryCosts[predecessorIndex] == int.MaxValue) continue;
                if (direction.X != 0 && direction.Y != 0 &&
                    (_entryCosts[index + direction.X] == int.MaxValue ||
                     _entryCosts[index + direction.Y * extent] == int.MaxValue)) continue;
                // A reverse edge charges the terrain entered by the forward move.
                int cost = costs[index] + StepCost(_entryCosts[index], direction);
                if (cost >= costs[predecessorIndex])
                    continue;

                costs[predecessorIndex] = cost;
                nextCells[predecessorIndex] = index;
                frontier.Enqueue(predecessorIndex, (long)cost * cellCount + predecessorIndex);
            }
        }

        return new FlowField(_map, nextCells, assault ? costs : null);
    }

    public bool Clear(Vector2 from, Vector2 to, bool grassOnly = false) => Clear(from, to, out _, grassOnly);

    internal bool ClearTerrain(Vector2 from, Vector2 to) => Clear(from, to, out _, terrainOnly: true);

    internal bool Clear(Vector2 from, Vector2 to, out Vector2I blocked, bool grassOnly = false, bool terrainOnly = false)
    {
        blocked = new Vector2I(-1, -1);
        if (!InBounds(from) || !InBounds(to))
            return false;

        var cell = new Vector2I(Mathf.FloorToInt(from.X), Mathf.FloorToInt(from.Y));
        var goal = new Vector2I(Mathf.FloorToInt(to.X), Mathf.FloorToInt(to.Y));
        if (!Passable(cell, grassOnly, terrainOnly))
        {
            blocked = cell;
            return false;
        }

        double dx = (double)to.X - from.X;
        double dy = (double)to.Y - from.Y;
        int stepX = Math.Sign(dx);
        int stepY = Math.Sign(dy);
        double absX = Math.Abs(dx);
        double absY = Math.Abs(dy);

        while (cell != goal)
        {
            // Compare the next boundary crossing times by cross multiplication. An axis
            // already in the goal cell must not advance past an endpoint on a grid line.
            double crossX = cell.X == goal.X ? double.PositiveInfinity :
                Math.Abs((double)cell.X + (stepX > 0 ? 1 : 0) - from.X) * absY;
            double crossY = cell.Y == goal.Y ? double.PositiveInfinity :
                Math.Abs((double)cell.Y + (stepY > 0 ? 1 : 0) - from.Y) * absX;
            var direction = new Vector2I(crossX <= crossY ? stepX : 0,
                crossY <= crossX ? stepY : 0);

            if (!CanStep(cell, direction, out blocked, grassOnly, terrainOnly)) return false;
            cell += direction;
        }

        return true;
    }

    private bool CanStep(Vector2I from, Vector2I direction, out Vector2I blocked, bool grassOnly = false,
        bool terrainOnly = false)
    {
        if (direction.X != 0 && direction.Y != 0)
        {
            // Both sides must be free at a corner. Resolve simultaneous obstructions in X/Y order.
            blocked = from + new Vector2I(direction.X, 0);
            if (!Passable(blocked, grassOnly, terrainOnly)) return false;
            blocked = from + new Vector2I(0, direction.Y);
            if (!Passable(blocked, grassOnly, terrainOnly)) return false;
        }
        blocked = from + direction;
        return Passable(blocked, grassOnly, terrainOnly);
    }

    private bool Passable(Vector2I cell, bool grassOnly, bool terrainOnly = false) =>
        (terrainOnly ? _map.TerrainCost(cell) != int.MaxValue : _map.IsWalkable(cell, _friendly)) &&
        (!grassOnly || _map[cell] != Terrain.Bridge);

    private bool InBounds(Vector2 point) =>
        point.X >= 0 && point.X < _map.Extent &&
        point.Y >= 0 && point.Y < _map.Extent;

    private static int StepCost(int terrainCost, Vector2I direction) =>
        direction.X != 0 && direction.Y != 0 ? (terrainCost * 14 + 5) / 10 : terrainCost;

    private static int Estimate(Vector2I from, Vector2I to)
    {
        int dx = Math.Abs(from.X - to.X);
        int dy = Math.Abs(from.Y - to.Y);
        return 10 * Math.Max(dx, dy) + 4 * Math.Min(dx, dy);
    }

    private int CellIndex(Vector2I cell) => CellIndex(cell, _map.Extent);

    private Vector2I IndexCell(int index) => IndexCell(index, _map.Extent);

    internal static int CellIndex(Vector2I cell, int extent) => cell.Y * extent + cell.X;

    internal static Vector2I IndexCell(int index, int extent)
    {
        int y = index / extent;
        return new(index - y * extent, y);
    }
}

public sealed class FlowField
{
    private readonly TestMap _map;
    private readonly int[] _nextCells;

    private readonly int[] _assaultCosts;

    internal FlowField(TestMap map, int[] nextCells, int[] assaultCosts = null)
    {
        _map = map;
        _nextCells = nextCells;
        _assaultCosts = assaultCosts;
    }

    internal int CostToGoal(Vector2I cell) =>
        _assaultCosts != null && Reachable(cell) ? _assaultCosts[GridNavigation.CellIndex(cell, _map.Extent)] : int.MaxValue;

    public Vector2I? Next(Vector2I cell) => Reachable(cell) ?
        GridNavigation.IndexCell(_nextCells[GridNavigation.CellIndex(cell, _map.Extent)], _map.Extent) : null;

    public bool Reachable(Vector2I cell) =>
        _map.InBounds(cell) && _nextCells[GridNavigation.CellIndex(cell, _map.Extent)] >= 0;
}
