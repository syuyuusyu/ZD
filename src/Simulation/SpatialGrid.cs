using Godot;
using System.Collections.Generic;

// Buckets hold live units only. Updating these does not invalidate terrain routes.
internal sealed class SpatialGrid
{
    private readonly List<Unit>[,] _cells = new List<Unit>[TestMap.Size, TestMap.Size];
    // Keep the same cell and insertion order for targeting, without inspecting the horde itself.
    private readonly List<Unit>[,] _soldiers = new List<Unit>[TestMap.Size, TestMap.Size];
    private readonly int[] _soldiersInRow = new int[TestMap.Size];

    // Only map zombies with enhanced hearing need a wider search. Use coarse
    // buckets so long-range noise across mostly empty space stays cheap.
    // Each noise is processed in emission order, so listener order is irrelevant.
    private const int HearingBucketSize = 8;
    private const int HearingBucketCount = (TestMap.Size + HearingBucketSize - 1) / HearingBucketSize;
    private readonly int _maxZombieHearingMultiplier;
    private HashSet<Unit>[,] _enhancedListeners;
    private int _enhancedListenerCount;
    public long Candidates { get; private set; }

    public SpatialGrid(UnitRules rules = null) =>
        _maxZombieHearingMultiplier = (rules ?? UnitRules.Default).MaxZombieHearingMultiplier;

    public void Add(Unit unit)
    {
        var p = (Vector2I)unit.Position;
        (_cells[p.X, p.Y] ??= new List<Unit>()).Add(unit);
        if (unit.IsZombie)
        {
            if (!unit.Assailant && unit.Definition.HearingMultiplier > 1)
            {
                _enhancedListeners ??= new HashSet<Unit>[HearingBucketCount, HearingBucketCount];
                (_enhancedListeners[p.X / HearingBucketSize, p.Y / HearingBucketSize] ??= new()).Add(unit);
                _enhancedListenerCount++;
            }
            return;
        }
        (_soldiers[p.X, p.Y] ??= new List<Unit>()).Add(unit);
        _soldiersInRow[p.Y]++;
    }

    public void Remove(Unit unit, Vector2 position)
    {
        var p = (Vector2I)position;
        _cells[p.X, p.Y].Remove(unit);
        if (unit.IsZombie)
        {
            if (!unit.Assailant && unit.Definition.HearingMultiplier > 1)
            {
                _enhancedListeners[p.X / HearingBucketSize, p.Y / HearingBucketSize].Remove(unit);
                _enhancedListenerCount--;
            }
            return;
        }
        _soldiers[p.X, p.Y].Remove(unit);
        _soldiersInRow[p.Y]--;
    }

    public bool Occupied(Vector2I cell) =>
        TestMap.Contains(cell) && _cells[cell.X, cell.Y] is { Count: > 0 };

    public bool HasDefenderAt(Vector2I cell) =>
        TestMap.Contains(cell) && _soldiers[cell.X, cell.Y] is { Count: > 0 };

    public IReadOnlyList<Unit> At(Vector2I cell) =>
        _cells[cell.X, cell.Y] ?? (IReadOnlyList<Unit>)System.Array.Empty<Unit>();

    public void QueryHearing(Vector2 position, float radius, List<Unit> results)
    {
        results.Clear();
        var (min, max) = QueryBounds(position, radius);
        float radiusSquared = radius * radius;
        for (int y = min.Y; y <= max.Y; y++)
        for (int x = min.X; x <= max.X; x++)
        {
            if (_cells[x, y] is not { } bucket) continue;
            Candidates += bucket.Count;
            foreach (var unit in bucket)
                if (unit.IsZombie && !unit.Assailant && unit.Definition.HearingMultiplier == 1 &&
                    unit.Position.DistanceSquaredTo(position) <= radiusSquared)
                    results.Add(unit);
        }

        if (_enhancedListenerCount == 0) return;
        (min, max) = QueryBounds(position, radius * _maxZombieHearingMultiplier);
        for (int y = min.Y / HearingBucketSize; y <= max.Y / HearingBucketSize; y++)
        for (int x = min.X / HearingBucketSize; x <= max.X / HearingBucketSize; x++)
        {
            if (_enhancedListeners[x, y] is not { } bucket) continue;
            Candidates += bucket.Count;
            foreach (var unit in bucket)
            {
                float hearingRadius = radius * unit.Definition.HearingMultiplier;
                if (unit.Position.DistanceSquaredTo(position) <= hearingRadius * hearingRadius)
                    results.Add(unit);
            }
        }
    }

    private static (Vector2I Min, Vector2I Max) QueryBounds(Vector2 position, float radius) =>
        (((Vector2I)(position - Vector2.One * radius)).Max(Vector2I.Zero),
            ((Vector2I)(position + Vector2.One * radius)).Min(Vector2I.One * (TestMap.Size - 1)));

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
