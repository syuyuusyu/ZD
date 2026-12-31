using Godot;
using System;
using System.Collections.Generic;

public sealed partial class UnitWorld
{
    private readonly record struct WideGoal(Vector2 Origin, int Size, float Reach, bool Attack = false,
        Vector2I GateAxis = default)
    {
        public Vector2 ClosestPoint(Vector2 from)
        {
            if (Size == 0) return Origin;
            return GateAxis != Vector2I.Zero ? GateEdge(from, Origin, GateAxis) :
                from.Clamp(Origin, Origin + Vector2.One * Size);
        }

        public static WideGoal ForBuilding(Building building, float reach) =>
            new(building.Origin, building.Definition.Size, reach, Attack: true,
                GateAxis: building.Definition.IsGate ? building.Definition.GateAxis : Vector2I.Zero);
    }

    private WideNavigation _wideWalk;
    private WideNavigation _wideTerrain;
    private WideNavigation WideWalk => _wideWalk ??= new(_map, _planner.Grid, terrainOnly: false);
    private WideNavigation WideTerrain => _wideTerrain ??= new(_map, _planner.Grid, terrainOnly: true);

    private void ResetWideFields()
    {
        _wideWalk?.Invalidate();
        _wideTerrain?.Invalidate();
    }

    // An integer coordinate is exactly between its two adjacent cells. At a
    // fractional coordinate the footprint overlaps three cells along that axis.
    private static Vector2I WideMin(Vector2 point) =>
        new(Mathf.FloorToInt(point.X) - 1, Mathf.FloorToInt(point.Y) - 1);

    private static Vector2I WideMax(Vector2 point) =>
        new(Mathf.CeilToInt(point.X), Mathf.CeilToInt(point.Y));

    private bool WideInBounds(Vector2 p) =>
        p.X >= 1 && p.Y >= 1 && p.X <= _map.Extent - 1 && p.Y <= _map.Extent - 1;

    internal bool CanStandWide(Vector2 position)
    {
        if (!WideInBounds(position)) return false;
        var min = WideMin(position);
        var max = WideMax(position);
        for (int y = min.Y; y <= max.Y; y++)
        for (int x = min.X; x <= max.X; x++)
            if (!_map.IsWalkable(new Vector2I(x, y))) return false;
        return true;
    }

    private bool WideUnitOverlaps(Vector2I cell)
    {
        if (!_map.InBounds(cell)) return false;
        var min = (cell - Vector2I.One).Max(Vector2I.Zero);
        var max = (cell + Vector2I.One).Min(Vector2I.One * (_map.Extent - 1));
        for (int y = min.Y; y <= max.Y; y++)
        for (int x = min.X; x <= max.X; x++)
        {
            if (x == cell.X && y == cell.Y) continue; // Callers already check the center cell.
            foreach (var unit in _index.At(new Vector2I(x, y)))
            {
                var p = unit.Position;
                if (unit.Definition.NeedsWidePath && p.X > cell.X - 1 && p.X < cell.X + 2 &&
                    p.Y > cell.Y - 1 && p.Y < cell.Y + 2) return true;
            }
        }
        return false;
    }

    // The moving square intersects a cell exactly when its center enters the
    // cell expanded by one tile. Open boundaries permit touching a wall.
    private bool WideClear(Vector2 from, Vector2 to, out Vector2I blocked)
    {
        blocked = new Vector2I(-1, -1);
        if (!WideInBounds(from) || !WideInBounds(to)) return false;
        var min = WideMin(from.Min(to));
        var max = WideMax(from.Max(to));
        double first = double.PositiveInfinity;
        for (int y = min.Y; y <= max.Y; y++)
        for (int x = min.X; x <= max.X; x++)
        {
            var cell = new Vector2I(x, y);
            if (_map.IsWalkable(cell) || !AxisInterval(from.X, to.X, x, out double xEnter, out double xExit) ||
                !AxisInterval(from.Y, to.Y, y, out double yEnter, out double yExit)) continue;
            double enter = Math.Max(xEnter, yEnter);
            if (enter >= first || enter >= Math.Min(xExit, yExit)) continue;
            first = enter;
            blocked = cell;
        }
        return blocked.X == -1;
    }

    private static bool AxisInterval(double from, double to, int cell, out double enter, out double exit)
    {
        enter = 0;
        exit = 1;
        double delta = to - from;
        if (delta == 0) return from > cell - 1 && from < cell + 2;
        double a = (cell - 1 - from) / delta;
        double b = (cell + 2 - from) / delta;
        enter = Math.Max(0, Math.Min(a, b));
        exit = Math.Min(1, Math.Max(a, b));
        return enter < exit;
    }

    private WideGoal WideAttackGoal(int targetId, Vector2 point, float reach) =>
        _buildings.TryGetValue(targetId, out var building) ?
            WideGoal.ForBuilding(building, reach) :
            new(point, 0, reach, Attack: true);

    private Vector2 MoveWideZombie(Unit unit)
    {
        unit.InvestigationEnded = false;
        var from = unit.Position;
        float speedMultiplier = TrapSpeedMultiplier(unit);
        float step = unit.Definition.MoveSpeed / TicksPerSecond * 10 / _map.Cost((Vector2I)from) * speedMultiplier;
        switch (unit.State)
        {
            case ZombieState.Chase:
                if (unit.AggroSourceId != 0 && unit.TargetId == unit.AggroSourceId && Tick >= unit.AggroUntilTick)
                    return from;
                if (!_units.ContainsKey(unit.TargetId) && !_buildings.ContainsKey(unit.TargetId)) return from;
                var chase = WideAttackGoal(unit.TargetId, unit.Approach, unit.Definition.Weapon.AttackRange);
                if (WideApproach(from, chase, out var next) || WideTerrain.TryNext(from, chase, out next, out _))
                    return AdvanceWide(from, next, step);
                return from;
            case ZombieState.Assault:
                if (!TryWideAssault(unit, out next))
                {
                    AssaultBlocked = true;
                    return from;
                }
                return AdvanceWide(from, next, step);
            case ZombieState.Investigate:
                var goal = new WideGoal(unit.Investigation.Value, 0, 0);
                if (!WideApproach(from, goal, out next) || from.DistanceSquaredTo(next) < 0.15f * 0.15f)
                {
                    unit.InvestigationEnded = true;
                    return from;
                }
                return AdvanceWide(from, next, step);
            case ZombieState.Wander:
                if (Tick >= unit.NextWanderTick || !WideClear(from, unit.Approach, out _))
                {
                    unit.NextWanderTick = Tick + 60 + unit.Id % 37;
                    float angle = (unit.Id * 137 + Tick * 17) % 360 * Mathf.Pi / 180;
                    unit.Approach = from;
                    for (int i = 0; i < 8; i++)
                    {
                        var point = from + Vector2.FromAngle(angle + i * Mathf.Pi / 4) * 2;
                        if (!WideClear(from, point, out _)) continue;
                        unit.Approach = point;
                        break;
                    }
                }
                // The entire remaining segment was either checked above or selected clear.
                return from.MoveToward(unit.Approach, unit.Definition.WalkSpeed / TicksPerSecond * speedMultiplier);
            default:
                return from;
        }
    }

    private Vector2 AdvanceWide(Vector2 from, Vector2 target, float step)
    {
        var next = from.MoveToward(target, step);
        return WideClear(from, next, out _) ? next : from;
    }

    private bool WideApproach(Vector2 from, WideGoal goal, out Vector2 next)
    {
        var point = goal.ClosestPoint(from);
        if (!goal.Attack)
        {
            next = point;
            if (WideClear(from, next, out _)) return true;
        }
        else
        {
            // Aim just within reach when clearance allows. At a minimum-range
            // wall face the square can stop at exactly one tile from the wall.
            next = point.MoveToward(from, Math.Max(0, goal.Reach - 0.001f));
            if (WideClear(from, next, out _) && WideAttackLine(next, goal)) return true;
            next = point.MoveToward(from, goal.Reach);
            if (WideClear(from, next, out _) && WideAttackLine(next, goal)) return true;
        }
        return WideWalk.TryNext(from, goal, out next, out _);
    }

    private bool WideAttackLine(Vector2 from, WideGoal goal)
    {
        var point = goal.ClosestPoint(from);
        return from.DistanceSquaredTo(point) <= goal.Reach * goal.Reach &&
            _planner.Grid.Clear(from, point.MoveToward(from, 0.01f));
    }

    private ZombieTarget ResolveWideTarget(Unit unit, ZombieTarget target)
    {
        var from = unit.Position;
        float reach = unit.Definition.Weapon.AttackRange;
        if (target.Id == 0 && TryGetAggroSource(unit, out var attacker, out var tower))
        {
            target = attacker != null ? WideDefenderTarget(from, attacker) : WideBuildingTarget(from, tower);
        }
        else if (target.Id == 0 && unit.State == ZombieState.Chase)
        {
            // Steering around a corner can briefly hide a previously seen target.
            // Retain it within sight distance, or through the ordinary aggro window.
            int id = unit.TargetId;
            if (_units.TryGetValue(id, out var defender) && !defender.IsZombie)
                target = WideDefenderTarget(from, defender);
            else if (_buildings.TryGetValue(id, out var building) && !building.Definition.IsTrap)
                target = WideBuildingTarget(from, building);
            float sight = unit.Definition.SightRange;
            if (target.DistanceSquared > sight * sight && (id != unit.AggroSourceId || Tick >= unit.AggroUntilTick))
                target = default;
        }

        if (target.Id != 0)
        {
            var goal = WideAttackGoal(target.Id, target.Point, reach);
            bool seen = _planner.Grid.Clear(from, target.Point.MoveToward(from, 0.01f));
            if ((seen && target.DistanceSquared <= reach * reach) || WideApproach(from, goal, out _)) return target;
            if (WideTerrain.TryNext(from, goal, out var next, out _))
            {
                var blocker = WideBlockingTarget(from, next, reach);
                if (blocker.Id != 0) return blocker;
                if (from != next) return target;
            }
        }

        if (unit.Assailant && _buildings.TryGetValue(unit.AssaultBaseId, out var hq) &&
            WideTerrain.TryNext(from, new(hq.Center, 0, 0), out var march, out _))
            return WideBlockingTarget(from, march, reach);
        return default;
    }

    private ZombieTarget WideBlockingTarget(Vector2 from, Vector2 next, float reach)
    {
        if (WideClear(from, next, out var blocked) ||
            !_buildings.TryGetValue(_map.BuildingAt(blocked), out var building) ||
            building.Definition.IsTrap ||
            !WideApproach(from, WideGoal.ForBuilding(building, reach), out _)) return default;
        return WideBuildingTarget(from, building);
    }

    private static ZombieTarget WideBuildingTarget(Vector2 from, Building building)
    {
        var point = BuildingEdge(from, building);
        return new(building.Id, point, from.DistanceSquaredTo(point), building.Definition.Attraction);
    }

    private static ZombieTarget WideDefenderTarget(Vector2 from, Unit defender) =>
        new(defender.Id, defender.Position, from.DistanceSquaredTo(defender.Position), defender.Definition.Attraction);

    private sealed class WideNavigation(TestMap map, GridNavigation grid, bool terrainOnly)
    {
        private const int Capacity = 16;
        private static readonly Vector2I[] Directions =
        [
            Vector2I.Up, Vector2I.Right, Vector2I.Down, Vector2I.Left,
            new(1, -1), new(1, 1), new(-1, 1), new(-1, -1)
        ];
        private readonly int[] _costs = new int[map.Extent * map.Extent];
        private readonly int[] _regions = new int[map.Extent * map.Extent];
        private readonly Queue<int> _flood = new();
        private readonly WideFlow[] _slots = new WideFlow[Capacity];
        private readonly Dictionary<(WideGoal Goal, int Region), WideFlow> _fields = new();
        private int _slot;
        private int _version = -1;

        public void Invalidate() => _version = -1;

        public bool TryNext(Vector2 from, WideGoal goal, out Vector2 next, out int distance)
        {
            next = from;
            distance = int.MaxValue;
            Refresh();
            var min = (Vector2I)from;
            var max = WideMax(from);
            int extent = map.Extent;
            int region = Region(GridNavigation.CellIndex(min, extent));
            if (region == 0) return false;
            var field = Field(goal, region);
            int entry = 0;
            for (int y = min.Y; y <= max.Y; y++)
            for (int x = min.X; x <= max.X; x++)
                entry = Math.Max(entry, _costs[y * extent + x]);
            float best = float.PositiveInfinity;
            // A valid center can reach every corner of its current fractional
            // cell. Include the partial leg so units finish crossing each edge.
            for (int y = min.Y; y <= max.Y; y++)
            for (int x = min.X; x <= max.X; x++)
            {
                var vertex = new Vector2I(x, y);
                int index = GridNavigation.CellIndex(vertex, extent);
                int cost = field.CostTo(index);
                if (cost == int.MaxValue) continue;
                float dx = Math.Abs(from.X - x);
                float dy = Math.Abs(from.Y - y);
                float total = cost + Math.Abs(dx - dy) * entry + Math.Min(dx, dy) * DiagonalCost(entry);
                if (total >= best) continue;
                best = total;
                next = (Vector2)(from == (Vector2)vertex ? GridNavigation.IndexCell(field.Next[index], extent) : vertex);
            }
            if (float.IsPositiveInfinity(best)) return false;
            distance = Mathf.CeilToInt(best);
            return true;
        }

        private static int DiagonalCost(int cost) => (cost * 14 + 5) / 10;

        private void Refresh()
        {
            int version = terrainOnly ? map.TerrainVersion : map.Version;
            if (_version == version) return;
            _version = version;
            _fields.Clear();
            _slot = 0;
            Array.Clear(_regions);
            Array.Fill(_costs, int.MaxValue);
            int extent = map.Extent;
            for (int y = 1; y < extent; y++)
            for (int x = 1; x < extent; x++)
            {
                int cost = 0;
                for (int dy = -1; dy <= 0; dy++)
                for (int dx = -1; dx <= 0; dx++)
                {
                    var cell = new Vector2I(x + dx, y + dy);
                    cost = Math.Max(cost, terrainOnly ? map.TerrainCost(cell) : map.Cost(cell));
                }
                _costs[y * extent + x] = cost;
            }
        }

        private int Region(int start)
        {
            if (_costs[start] == int.MaxValue) return 0;
            if (_regions[start] != 0) return _regions[start];
            int region = start + 1;
            _regions[start] = region;
            _flood.Enqueue(start);
            int extent = map.Extent;
            while (_flood.TryDequeue(out int current))
            {
                var vertex = GridNavigation.IndexCell(current, extent);
                for (int i = 0; i < 4; i++)
                {
                    var next = vertex + Directions[i];
                    if (!map.InBounds(next)) continue;
                    int index = GridNavigation.CellIndex(next, extent);
                    if (_costs[index] == int.MaxValue || _regions[index] != 0) continue;
                    _regions[index] = region;
                    _flood.Enqueue(index);
                }
            }
            return region;
        }

        private WideFlow Field(WideGoal goal, int region)
        {
            var key = (goal, region);
            if (_fields.TryGetValue(key, out var flow)) return flow;
            flow = _slots[_slot] ??= new(map, _costs);
            if (_fields.Count == Capacity) _fields.Remove(flow.Key);
            _slot = (_slot + 1) % Capacity;
            flow.Reset(key);
            _fields.Add(key, flow);
            int extent = map.Extent;
            if (!goal.Attack)
            {
                if (terrainOnly)
                {
                    int index = GridNavigation.CellIndex((Vector2I)goal.Origin, extent);
                    if (_regions[index] == region) flow.Seed(index);
                }
                else
                {
                    int nearest = -1;
                    float distance = float.PositiveInfinity;
                    for (int i = 0; i < _regions.Length; i++)
                    {
                        if (_regions[i] != region) continue;
                        float candidate = ((Vector2)GridNavigation.IndexCell(i, extent)).DistanceSquaredTo(goal.Origin);
                        if (candidate >= distance) continue;
                        (nearest, distance) = (i, candidate);
                    }
                    if (nearest >= 0) flow.Seed(nearest);
                }
                return flow;
            }

            var gateExtent = goal.GateAxis.Abs();
            int minX = Math.Max(1, Mathf.CeilToInt(goal.Origin.X - gateExtent.X - goal.Reach));
            int minY = Math.Max(1, Mathf.CeilToInt(goal.Origin.Y - gateExtent.Y - goal.Reach));
            int maxX = Math.Min(extent - 1, Mathf.FloorToInt(goal.Origin.X + gateExtent.X + goal.Size + goal.Reach));
            int maxY = Math.Min(extent - 1, Mathf.FloorToInt(goal.Origin.Y + gateExtent.Y + goal.Size + goal.Reach));
            for (int y = minY; y <= maxY; y++)
            for (int x = minX; x <= maxX; x++)
            {
                int index = y * extent + x;
                if (_regions[index] != region) continue;
                var from = new Vector2(x, y);
                var point = goal.ClosestPoint(from);
                if (from.DistanceSquaredTo(point) > goal.Reach * goal.Reach ||
                    !(terrainOnly ? grid.ClearTerrain(from, point.MoveToward(from, 0.01f)) :
                        grid.Clear(from, point.MoveToward(from, 0.01f)))) continue;
                flow.Seed(index);
            }
            return flow;
        }

        private sealed class WideFlow(TestMap map, int[] entryCosts)
        {
            private readonly int[] _distance = new int[entryCosts.Length];
            private readonly bool[] _settled = new bool[entryCosts.Length];
            private readonly PriorityQueue<int, long> _frontier = new();
            public readonly int[] Next = new int[entryCosts.Length];
            public (WideGoal Goal, int Region) Key { get; private set; }

            public void Reset((WideGoal Goal, int Region) key)
            {
                Key = key;
                _frontier.Clear();
                Array.Fill(_distance, int.MaxValue);
                Array.Clear(_settled);
            }

            public void Seed(int index)
            {
                _distance[index] = 0;
                Next[index] = index;
                _frontier.Enqueue(index, index);
            }

            // Continue a single reverse search only as far as the current query.
            // Heap priority fixes equal-cost ordering independently of lookup order.
            public int CostTo(int goal)
            {
                int count = _distance.Length;
                int extent = map.Extent;
                while (!_settled[goal] && _frontier.TryDequeue(out int index, out long priority))
                {
                    if (priority != (long)_distance[index] * count + index) continue;
                    _settled[index] = true;
                    var from = GridNavigation.IndexCell(index, extent);
                    foreach (var direction in Directions)
                    {
                        var end = from + direction;
                        if (!map.InBounds(end)) continue;
                        int next = GridNavigation.CellIndex(end, extent);
                        if (entryCosts[next] == int.MaxValue || _settled[next]) continue;
                        int edge = Math.Max(entryCosts[index], entryCosts[next]);
                        bool diagonal = direction.X != 0 && direction.Y != 0;
                        if (diagonal)
                        {
                            edge = Math.Max(edge, Math.Max(entryCosts[index + direction.X],
                                entryCosts[index + direction.Y * extent]));
                            if (edge == int.MaxValue) continue;
                            edge = DiagonalCost(edge);
                        }
                        int cost = _distance[index] + edge;
                        if (cost >= _distance[next]) continue;
                        _distance[next] = cost;
                        Next[next] = index;
                        _frontier.Enqueue(next, (long)cost * count + next);
                    }
                }
                return _distance[goal];
            }
        }
    }
}
