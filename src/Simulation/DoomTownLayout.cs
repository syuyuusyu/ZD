using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct DoomLot(DoomKind Kind, Vector2I Origin);

internal sealed record DoomTownLayout(DoomLot[] Lots, Vector2I[] Streets)
{
    internal Rect2I Area { get; init; }
    internal Vector2I[] Outskirts { get; init; } = [];

    // Expand from all four streets along walkable routes, not through a ridge
    // or across a lake. Keep the standard population intact on both settings.
    internal Vector2I[] PlaceOutskirts(Rect2I inner, Terrain[,] cells, MapSites sites,
        bool[,] reached, WildSpawn[] wild, CooperativeCamps? camps = null)
    {
        int target = inner.Size.X switch { < 160 => 150, < 240 => 600, _ => 1200 };
        var result = new Vector2I[target];
        int count = 0;
        var center = inner.GetCenter();
        var queue = new Queue<Vector2I>();
        var seen = new bool[cells.GetLength(0), cells.GetLength(1)];
        var standard = new HashSet<Vector2I>();
        foreach (var spawn in wild)
            if (spawn.InStandard) standard.Add(spawn.Cell);

        void Visit(Vector2I p)
        {
            if (!inner.HasPoint(p) || seen[p.X, p.Y] || Area.HasPoint(p)) return;
            seen[p.X, p.Y] = true;
            if (reached[p.X, p.Y] && TestMap.IsBuildable(cells[p.X, p.Y])) queue.Enqueue(p);
        }
        for (int x = Area.Position.X; x < Area.End.X; x++)
        {
            Visit(new(x, Area.Position.Y - 1));
            Visit(new(x, Area.End.Y));
        }
        for (int y = Area.Position.Y; y < Area.End.Y; y++)
        {
            Visit(new(Area.Position.X - 1, y));
            Visit(new(Area.End.X, y));
        }
        while (queue.TryDequeue(out var cell))
        {
            int distance = camps?.DistanceSquaredFromCell(cell) ?? ((cell - center) * 2 + Vector2I.One).LengthSquared();
            if (!sites.IsReserved(cell.X, cell.Y) && !standard.Contains(cell) &&
                distance >= 4 * CooperativeCamps.SafeRadius * CooperativeCamps.SafeRadius)
            {
                result[count++] = cell;
                if (count == target) return result;
            }
            Visit(cell + Vector2I.Left);
            Visit(cell + Vector2I.Right);
            Visit(cell + Vector2I.Up);
            Visit(cell + Vector2I.Down);
        }
        return null;
    }

    // Each street plan leaves a walkable perimeter around every building. The
    // larger plans place the town hall at the back of an open central plaza.
    private static readonly DoomLot[] Small =
    [
        new(DoomKind.House, new(2, 3)), new(DoomKind.House, new(5, 8)),
        new(DoomKind.House, new(11, 8)), new(DoomKind.House, new(14, 7)),
        new(DoomKind.Shop, new(5, 3)), new(DoomKind.WaterTower, new(11, 2))
    ];

    private static readonly DoomLot[] Medium =
    [
        new(DoomKind.House, new(1, 8)), new(DoomKind.House, new(3, 14)),
        new(DoomKind.House, new(7, 15)), new(DoomKind.House, new(3, 19)),
        new(DoomKind.House, new(8, 20)), new(DoomKind.House, new(17, 16)),
        new(DoomKind.House, new(21, 15)), new(DoomKind.House, new(24, 19)),
        new(DoomKind.Shop, new(5, 9)), new(DoomKind.Shop, new(18, 9)),
        new(DoomKind.WaterTower, new(24, 3)), new(DoomKind.Factory, new(3, 2)),
        new(DoomKind.TownHall, new(11, 3)), new(DoomKind.Hospital, new(19, 2))
    ];

    private static readonly DoomLot[] Large =
    [
        new(DoomKind.House, new(2, 10)), new(DoomKind.House, new(3, 15)),
        new(DoomKind.House, new(5, 19)), new(DoomKind.House, new(2, 24)),
        new(DoomKind.House, new(4, 28)), new(DoomKind.House, new(9, 28)),
        new(DoomKind.House, new(13, 26)), new(DoomKind.House, new(14, 2)),
        new(DoomKind.House, new(21, 3)), new(DoomKind.House, new(23, 28)),
        new(DoomKind.House, new(28, 27)), new(DoomKind.House, new(31, 25)),
        new(DoomKind.House, new(28, 21)), new(DoomKind.House, new(32, 19)),
        new(DoomKind.House, new(30, 16)), new(DoomKind.House, new(32, 7)),
        new(DoomKind.Shop, new(8, 16)), new(DoomKind.Shop, new(24, 16)),
        new(DoomKind.Shop, new(9, 24)), new(DoomKind.Shop, new(24, 23)),
        new(DoomKind.WaterTower, new(11, 3)), new(DoomKind.WaterTower, new(31, 12)),
        new(DoomKind.Factory, new(3, 3)), new(DoomKind.Factory, new(27, 3)),
        new(DoomKind.TownHall, new(15, 7)),
        new(DoomKind.Hospital, new(7, 10)), new(DoomKind.Hospital, new(24, 9))
    ];

    internal static DoomTownLayout Place(int seed, Rect2I inner, Terrain[,] cells, MapSites sites,
        bool[,] pads, bool[,] reached, CooperativeCamps? camps = null)
    {
        int side = inner.Size.X;
        var (plan, dimensions, roamerCount) = side switch
        {
            < 160 => (Small, new Vector2I(18, 14), 150),
            < 240 => (Medium, new Vector2I(28, 24), 400),
            _ => (Large, new Vector2I(36, 32), 800)
        };
        var center = camps?.First ?? inner.GetCenter();
        int minimumDistance = Math.Max(36, side / 5);
        var region = inner.Grow(-4);
        int extent = cells.GetLength(0);
        var blocked = new int[extent + 1, extent + 1];
        for (int y = 0; y < extent; y++)
        {
            int row = 0;
            for (int x = 0; x < extent; x++)
            {
                if (!reached[x, y] || pads[x, y] || sites.IsReserved(x, y) || !TestMap.IsBuildable(cells[x, y])) row++;
                blocked[x + 1, y + 1] = blocked[x + 1, y] + row;
            }
        }

        // Keep the town's samples independent from the terrain and resource RNG.
        var random = new Random(unchecked(seed * 601 + 811));
        int firstTurn = random.Next(4);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            int turn = (firstTurn + attempt) % 4;
            var size = turn % 2 == 0 ? dimensions : new Vector2I(dimensions.Y, dimensions.X);
            int matches = 0;
            Vector2I corner = default;
            for (int y = region.Position.Y; y + size.Y <= region.End.Y; y++)
            for (int x = region.Position.X; x + size.X <= region.End.X; x++)
            {
                int right = x + size.X, bottom = y + size.Y;
                int minimumDistanceSquared = minimumDistance * minimumDistance;
                if (DistanceSquared(center, x, y, right, bottom) < minimumDistanceSquared ||
                    camps is { } both && DistanceSquared(both.Second, x, y, right, bottom) < minimumDistanceSquared)
                    continue;
                if (blocked[right, bottom] - blocked[x, bottom] - blocked[right, y] + blocked[x, y] != 0) continue;
                if (random.Next(++matches) == 0) corner = new(x, y);
            }
            if (matches == 0) continue;

            var occupied = new bool[size.X, size.Y];
            var lots = new DoomLot[plan.Length];
            for (int i = 0; i < plan.Length; i++)
            {
                var (kind, offset) = plan[i];
                int footprint = DoomRules.Size(kind);
                var span = dimensions;
                for (int j = 0; j < turn; j++)
                {
                    offset = new(span.Y - offset.Y - footprint, offset.X);
                    span = new(span.Y, span.X);
                }
                lots[i] = new(kind, corner + offset);
                for (int y = offset.Y; y < offset.Y + footprint; y++)
                for (int x = offset.X; x < offset.X + footprint; x++)
                    occupied[x, y] = true;
            }

            var streetCells = new List<Vector2I>(size.X * size.Y);
            for (int y = 0; y < size.Y; y++)
            for (int x = 0; x < size.X; x++)
                if (!occupied[x, y]) streetCells.Add(corner + new Vector2I(x, y));

            var roamers = new Vector2I[roamerCount];
            for (int i = 0; i < roamers.Length; i++)
            {
                int pick = random.Next(i, streetCells.Count);
                roamers[i] = streetCells[pick];
                streetCells[pick] = streetCells[i];
            }
            return new DoomTownLayout(lots, roamers) { Area = new(corner, size) };
        }
        return null;
    }

    private static int DistanceSquared(Vector2I center, int left, int top, int right, int bottom)
    {
        int dx = Math.Max(0, Math.Max(left - center.X, center.X - (right - 1)));
        int dy = Math.Max(0, Math.Max(top - center.Y, center.Y - (bottom - 1)));
        return dx * dx + dy * dy;
    }
}
