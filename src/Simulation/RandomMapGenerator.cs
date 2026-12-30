using System;
using System.Collections.Generic;

internal static partial class RandomMapGenerator
{
    internal const int ObstacleLimit = TestMap.Size * TestMap.Size * 30 / 100;
    internal const int MaxExtraRuins = 8;

    internal static MapLayout Generate(int seed, int? extraRuins = null)
    {
        const int size = TestMap.Size;
        var terrain = new Terrain[size, size];
        var rockDepth = new double[size, size];
        var river = new double[size];
        uint state = unchecked((uint)seed * 2654435761u);
        double Between(double min, double max)
        {
            state = unchecked(state * 1664525u + 1013904223u);
            return min + (max - min) * (state / 4294967296.0);
        }

        double phase = Between(0, Math.Tau);
        double middle = size / 2.0 + Between(-2, 2);
        double meander = Between(3, 4.5);
        double spacing = Between(0.15, 0.21);
        double sweep = Between(9, 17);
        double bankPhase = Between(0, Math.Tau);
        for (int x = 0; x < size; x++)
        {
            double offset = x - size / 2.0;
            double outerBend = 1 - Math.Exp(-offset * offset / 520);
            river[x] = middle + meander * Math.Sin(offset * spacing)
                + sweep * outerBend * Math.Sin(offset * 0.055 + phase);
            for (int y = 0; y < size; y++)
                terrain[x, y] = Terrain.Dirt;
        }

        void Stamp(Terrain material, double centerX, double centerY, double radiusX, double radiusY,
            double angle, bool alongRiver = false)
        {
            double cos = Math.Cos(angle);
            double sin = Math.Sin(angle);
            int first = Math.Max(0, (int)Math.Floor(centerX - 1.2 * Math.Max(radiusX, radiusY)));
            int last = Math.Min(size - 1, (int)Math.Ceiling(centerX + 1.2 * Math.Max(radiusX, radiusY)));
            for (int x = first; x <= last; x++)
            for (int y = 0; y < size; y++)
            {
                double dx = x - centerX;
                double dy = y - centerY - (alongRiver ? river[x] : 0);
                double u = (cos * dx + sin * dy) / radiusX;
                double v = (cos * dy - sin * dx) / radiusY;
                double edge = 1 + 0.13 * Math.Sin(x * 0.72 + y * 0.49 + phase)
                    + 0.07 * Math.Sin(x * 0.28 - y * 0.86 + bankPhase);
                double depth = edge - (u * u + v * v);
                if (depth <= 0) continue;
                terrain[x, y] = material;
                if (material == Terrain.Rock)
                    rockDepth[x, y] = Math.Max(rockDepth[x, y], depth);
            }
        }

        // Keep the preview centered on a cliff that touches the water, a sandy bank and a break in the ridges.
        Stamp(Terrain.Rock, 53 + Between(-2, 2), -7, 12, Between(5, 6), 0.18, alongRiver: true);
        Stamp(Terrain.Rock, 47, -12, 12, 5.5, -0.3, alongRiver: true);
        Stamp(Terrain.Rock, 72 + Between(-1, 1), 9.5, Between(7, 8), 5.4, -0.13, alongRiver: true);
        Stamp(Terrain.Rock, 79, 13, 8.5, 5, 0.35, alongRiver: true);
        Stamp(Terrain.Rock, 56 + Between(-1, 1), 8.7, 4.2, 2.65, -0.16, alongRiver: true);

        Stamp(Terrain.Rock, Between(18, 26), Between(14, 20), 14, 8, -0.35);
        Stamp(Terrain.Rock, Between(31, 39), Between(20, 24), 10, 5.5, 0.5);
        Stamp(Terrain.Rock, Between(20, 28), Between(99, 108), 17, 10, -0.45);
        Stamp(Terrain.Rock, Between(29, 33), Between(89, 93), 13, 6.5, 0.34);
        Stamp(Terrain.Rock, Between(89, 102), Between(19, 26), 20, 8.5, 0.24);
        Stamp(Terrain.Rock, Between(103, 109), Between(29, 33), 13, 6, -0.48);
        Stamp(Terrain.Rock, Between(91, 101), Between(98, 108), 18, 11, 0.42);
        Stamp(Terrain.Rock, Between(106, 118), Between(96, 103), 12, 7, -0.36);
        Stamp(Terrain.Rock, Between(62, 70), Between(105, 114), 1.4, 1, 0.4);
        Stamp(Terrain.Rock, Between(54, 60), Between(34, 40), 1.2, 0.9, -0.3);

        int lakeX = (int)Between(96, 109);
        Stamp(Terrain.Water, lakeX, river[lakeX] + 4, 14, Between(7, 9), -0.25);
        int forkX = (int)Between(22, 32);
        double forkY = river[forkX] + 1;
        double forkLength = Between(22, 29);
        double forkDrift = Between(11, 16);
        var result = new Terrain[size, size];
        var rocks = new List<(double Depth, int X, int Y)>();
        int orientation = (int)Between(0, 8);
        for (int x = 0; x < size; x++)
        for (int y = 0; y < size; y++)
        {
            double width = 2.35 + 0.48 * Math.Sin(x * 0.19 + bankPhase)
                + 0.13 * Math.Sin(x * 0.42 + phase);
            double t = (forkY - y) / forkLength;
            double fork = forkX - forkDrift * t + 3.5 * Math.Sin(Math.PI * t);
            bool water = Math.Abs(y - river[x]) <= width
                || (t >= 0 && t <= 1 && Math.Abs(x - fork) <= 1.9 - 0.55 * t);
            int column = (orientation & 1) == 0 ? x : size - 1 - x;
            int row = (orientation & 2) == 0 ? y : size - 1 - y;
            if ((orientation & 4) != 0)
                (column, row) = (row, column);
            result[column, row] = water ? Terrain.Water : terrain[x, y];
            if (result[column, row] == Terrain.Rock)
                rocks.Add((rockDepth[x, y], column, row));
        }

        bool IsTerrain(int x, int y, Terrain material) =>
            (uint)x < size && (uint)y < size && result[x, y] == material;

        // Check foreground cliffs in the final, rotated map coordinates.
        var clear = new bool[size, size];
        for (int x = 0; x < size; x++)
        for (int y = 0; y < size; y++)
            clear[x, y] = result[x, y] == Terrain.Dirt && !IsTerrain(x + 1, y, Terrain.Rock)
                && !IsTerrain(x, y + 1, Terrain.Rock) && !IsTerrain(x + 1, y + 1, Terrain.Rock)
                && !IsTerrain(x + 2, y + 2, Terrain.Rock);

        bool NearTerrain(int x, int y, Terrain material, int radius)
        {
            for (int dx = -radius; dx <= radius; dx++)
            {
                int reach = radius - Math.Abs(dx);
                for (int dy = -reach; dy <= reach; dy++)
                    if (IsTerrain(x + dx, y + dy, material)) return true;
            }
            return false;
        }

        const int center = size / 2;
        const int viewRadius = 14;
        int DistanceFromCenterSquared(int x, int y) => (x - center) * (x - center) + (y - center) * (y - center);
        var neighbors = new (int X, int Y)[] { (1, 0), (-1, 0), (0, 1), (0, -1) };
        var patch = new (int X, int Y)[24];

        void PlacePatch(Terrain material, int minCount, int maxCount, bool inView)
        {
            int target = (int)Between(minCount, maxCount + 1);
            bool preferHabitat = inView || material == Terrain.Oil || Between(0, 1) < 0.85;
            int first = inView ? center - viewRadius : 1;
            int last = inView ? center + viewRadius + 1 : size - 1;
            for (int attempt = 0; attempt < 200; attempt++)
            {
                int x = (int)Between(first, last);
                int y = (int)Between(first, last);
                int distanceSquared = DistanceFromCenterSquared(x, y);
                if (!clear[x, y] || (inView ? distanceSquared > viewRadius * viewRadius
                    : distanceSquared < (viewRadius + 4) * (viewRadius + 4))) continue;
                if (preferHabitat && attempt < 160)
                {
                    bool suitable = material switch
                    {
                        Terrain.Forest => NearTerrain(x, y, Terrain.Water, 5),
                        Terrain.Oil => !NearTerrain(x, y, Terrain.Water, 7),
                        _ => NearTerrain(x, y, Terrain.Rock, 5),
                    };
                    if (!suitable) continue;
                }

                // Grow from the edge of the patch. Forests are longer and have less regular edges.
                double angle = Between(0, Math.Tau);
                double cos = Math.Cos(angle);
                double sin = Math.Sin(angle);
                double along = material == Terrain.Forest ? Between(0.17, 0.48) : 0.65;
                double variation = material == Terrain.Forest ? 6 : 1.4;
                patch[0] = (x, y);
                clear[x, y] = false;
                int count = 1;
                while (count < target)
                {
                    (int X, int Y) best = (-1, -1);
                    double bestScore = double.PositiveInfinity;
                    for (int i = 0; i < count; i++)
                    foreach (var offset in neighbors)
                    {
                        int nextX = patch[i].X + offset.X;
                        int nextY = patch[i].Y + offset.Y;
                        if ((uint)nextX >= size || (uint)nextY >= size || !clear[nextX, nextY]
                            || (inView && DistanceFromCenterSquared(nextX, nextY) > viewRadius * viewRadius)) continue;
                        double dx = nextX - x;
                        double dy = nextY - y;
                        double u = cos * dx + sin * dy;
                        double v = cos * dy - sin * dx;
                        double score = along * u * u + v * v + Between(0, variation);
                        if (score >= bestScore) continue;
                        best = (nextX, nextY);
                        bestScore = score;
                    }
                    if (best.X < 0) break;
                    patch[count++] = best;
                    clear[best.X, best.Y] = false;
                }

                for (int i = 0; i < count; i++)
                {
                    var (cellX, cellY) = patch[i];
                    if (count < target)
                    {
                        clear[cellX, cellY] = true;
                        continue;
                    }
                    result[cellX, cellY] = material;
                    for (int dx = Math.Max(0, cellX - 1); dx <= Math.Min(size - 1, cellX + 1); dx++)
                    for (int dy = Math.Max(0, cellY - 1); dy <= Math.Min(size - 1, cellY + 1); dy++)
                        clear[dx, dy] = false;
                }
                if (count == target) return;
            }
        }

        PlacePatch(Terrain.Forest, 10, 24, inView: true);
        PlacePatch(Terrain.Forest, 10, 24, inView: true);
        PlacePatch(Terrain.Stone, 3, 6, inView: true);
        PlacePatch(Terrain.Iron, 3, 6, inView: true);
        PlacePatch(Terrain.Gold, 3, 6, inView: true);
        PlacePatch(Terrain.Oil, 2, 4, inView: true);

        for (int i = 0; i < 16; i++)
            PlacePatch(Terrain.Forest, 10, 24, inView: false);
        for (int i = 0; i < 8; i++)
        {
            PlacePatch(Terrain.Stone, 3, 6, inView: false);
            PlacePatch(Terrain.Iron, 3, 6, inView: false);
            PlacePatch(Terrain.Gold, 3, 6, inView: false);
            PlacePatch(Terrain.Oil, 2, 4, inView: false);
        }
        int extra = extraRuins ?? (int)Between(0, MaxExtraRuins + 1);
        var sites = MapSites.Generate(result, seed, Math.Clamp(extra, 0, MaxExtraRuins));
        // Preserve this seed's natural density up to the hard cap. Pay for each actual
        // ruin cell by receding the least deeply embedded edges of the original ridges.
        int budget = Math.Min(ObstacleLimit, rocks.Count);
        int trim = rocks.Count - Math.Max(0, budget - sites.BlockedCount);
        rocks.Sort();
        for (int i = 0; i < trim; i++)
            result[rocks[i].X, rocks[i].Y] = Terrain.Dirt;
        sites.Stamp(result);
        return new MapLayout(seed, result, sites);
    }
}
