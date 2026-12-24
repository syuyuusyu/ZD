using Godot;
using System.Collections.Generic;

// Buckets hold live units only. Updating these does not invalidate terrain routes.
internal sealed class SpatialGrid
{
    private readonly List<Unit>[,] _cells = new List<Unit>[TestMap.Size, TestMap.Size];
    // Keep the same cell and insertion order for targeting, without inspecting the horde itself.
    private readonly List<Unit>[,] _soldiers = new List<Unit>[TestMap.Size, TestMap.Size];
    private readonly int[] _soldiersInRow = new int[TestMap.Size];
    public long Candidates { get; private set; }

    public void Add(Unit unit)
    {
        var p = (Vector2I)unit.Position;
        (_cells[p.X, p.Y] ??= new List<Unit>()).Add(unit);
        if (unit.IsZombie) return;
        (_soldiers[p.X, p.Y] ??= new List<Unit>()).Add(unit);
        _soldiersInRow[p.Y]++;
    }

    public void Remove(Unit unit, Vector2 position)
    {
        var p = (Vector2I)position;
        _cells[p.X, p.Y].Remove(unit);
        if (unit.IsZombie) return;
        _soldiers[p.X, p.Y].Remove(unit);
        _soldiersInRow[p.Y]--;
    }

    public bool Occupied(Vector2I cell) =>
        TestMap.Contains(cell) && _cells[cell.X, cell.Y] is { Count: > 0 };

    public IReadOnlyList<Unit> At(Vector2I cell) =>
        _cells[cell.X, cell.Y] ?? (IReadOnlyList<Unit>)System.Array.Empty<Unit>();

    public void Query(Vector2 position, float radius, List<Unit> results, bool soldiersOnly = false)
    {
        results.Clear();
        var min = ((Vector2I)(position - Vector2.One * radius)).Max(Vector2I.Zero);
        var max = ((Vector2I)(position + Vector2.One * radius)).Min(Vector2I.One * (TestMap.Size - 1));
        var cells = soldiersOnly ? _soldiers : _cells;
        for (int y = min.Y; y <= max.Y; y++)
        {
            if (soldiersOnly && _soldiersInRow[y] == 0) continue;
            for (int x = min.X; x <= max.X; x++)
            {
                if (cells[x, y] is not { } bucket) continue;
                Candidates += bucket.Count;
                foreach (var unit in bucket)
                    if (unit.Position.DistanceSquaredTo(position) <= radius * radius)
                        results.Add(unit);
            }
        }
    }
}
