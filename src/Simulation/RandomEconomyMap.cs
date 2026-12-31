using Godot;
using System;
using System.Collections.Generic;

internal static partial class RandomMapGenerator
{
    internal const int MinSide = 128, DefaultSide = 200, MaxSide = 300, Margin = 8;

    internal static MapLayout GenerateEconomy(int seed, int side = DefaultSide)
    {
        if (side is < MinSide or > MaxSide) throw new ArgumentOutOfRangeException(nameof(side));
        var random = new Random(unchecked(seed * 397 + 17));
        // A winding ridge can seal off too much land. Continue the same random
        // sequence without changing the seed's opening type or exit direction.
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var layout = TryGenerateEconomy(seed, side, random);
            if (layout != null) return layout;
        }
        throw new InvalidOperationException($"No suitable economy layout for side {side}, seed {seed}.");
    }

    internal static MapLayout GenerateCooperative(int seed, int side, CoopLayout layout)
    {
        if (side is < MinSide or > MaxSide) throw new ArgumentOutOfRangeException(nameof(side));
        if (layout is not (CoopLayout.Shared or CoopLayout.Separate)) throw new ArgumentOutOfRangeException(nameof(layout));
        var random = new Random(unchecked(seed * 397 + (layout == CoopLayout.Shared ? 173 : 313)));
        var camps = CooperativeCamps.Create(seed, side, layout);
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var map = TryGenerateEconomy(seed, side, random, camps);
            if (map != null) return map;
        }
        throw new InvalidOperationException($"No suitable cooperative layout for side {side}, seed {seed}, layout {layout}.");
    }

    private static MapLayout TryGenerateEconomy(int seed, int side, Random random, CooperativeCamps? camps = null)
    {
        int size = side + 2 * Margin, center = size / 2;
        int area = side * side;
        var inner = new Rect2I(Margin, Margin, side, side);
        var cells = new Terrain[size, size];
        DoomTownLayout doomTown = null;
        // The top three bits select a pocket for one eighth of seeds, the next two its direction.
        uint variant = unchecked((uint)seed * 2654435761u);
        bool pocket = variant >> 29 == 0;
        int direction = (int)(variant >> 27) & 3;
        double phase = random.NextDouble() * Math.Tau;
        var camp = new Rect2I(center - 15, center - 15, 30, 30);
        int water = area * 7 / 100, rock = area * 12 / 100;
        // Grass temporarily reserves the opening, an outward route and the spawn margin
        // from terrain and ruins. Rotate around the center of the 4x4 headquarters.
        for (int y = Margin; y < inner.End.Y; y++)
        for (int x = Margin; x < inner.End.X; x++)
        {
            if (camps is { } both)
            {
                if (!both.ProtectsTerrain(new(x, y), center)) cells[x, y] = Terrain.Dirt;
                continue;
            }
            int u = x - center, v = y - center;
            for (int i = 0; i < direction; i++) (u, v) = (v, -u - 1);
            int bend = (int)(6 * Math.Sin(Math.Max(0, u - 31) * 0.11));
            if (u >= 0 && v - bend is >= -2 and < 2) continue;
            if (!pocket && camp.HasPoint(new(x, y))) continue;
            if (pocket && Math.Abs(u) <= 30 && Math.Abs(v) <= 30)
            {
                double r = Math.Sqrt((u + 0.5) * (u + 0.5) + (v + 0.5) * (v + 0.5));
                double a = Math.Atan2(v + 0.5, u + 0.5);
                // Both banks cover radius 21..23 at every angle except the four-cell pass.
                if (r < Math.Clamp(19 + 2.2 * Math.Sin(3 * a + phase) + 1.8 * Math.Sin(6 * a - phase), 17, 21)) continue;
                if (r < Math.Max(23.5, 26 + 2.8 * Math.Sin(4 * a + phase) + 1.7 * Math.Cos(7 * a - phase)))
                {
                    bool lake = Math.Sin(2 * a + phase) > 0.45;
                    cells[x, y] = lake ? Terrain.Water : Terrain.Rock;
                    if (lake) water--;
                    else rock--;
                    continue;
                }
            }
            cells[x, y] = Terrain.Dirt;
        }

        // Overlapping patches follow a winding ridge or shoreline. Only new cells
        // consume budget, including when a ridge grows out of the side of a lake.
        var lakes = new List<Vector2I>();
        void Scatter(Terrain tile, int remaining, int minLength, int maxLength)
        {
            while (remaining > 0)
            {
                var origin = tile == Terrain.Rock && lakes.Count > 0 && random.Next(3) == 0
                    ? lakes[random.Next(lakes.Count)]
                    : new Vector2I(random.Next(Margin, inner.End.X), random.Next(Margin, inner.End.Y));
                double angle = random.NextDouble() * Math.Tau;
                int steps = random.Next(3, 7);
                for (int step = 0; step < steps && inner.HasPoint(origin); step++)
                {
                    int cx = origin.X, cy = origin.Y;
                    int length = random.Next(minLength, maxLength + 1);
                    double width = length * (0.35 + 0.35 * random.NextDouble());
                    var (sin, cos) = Math.SinCos(angle);
                    for (int y = Math.Max(Margin, cy - length); y <= Math.Min(inner.End.Y - 1, cy + length); y++)
                    for (int x = Math.Max(Margin, cx - length); x <= Math.Min(inner.End.X - 1, cx + length); x++)
                    {
                        if (cells[x, y] != Terrain.Dirt || doomTown?.Area.HasPoint(new(x, y)) == true) continue;
                        double u = ((x - cx) * cos + (y - cy) * sin) / length;
                        double v = ((y - cy) * cos - (x - cx) * sin) / width;
                        if (u * u + v * v > 0.86 + 0.28 * random.NextDouble()) continue;
                        cells[x, y] = tile;
                        if (--remaining == 0) return;
                    }
                    if (tile == Terrain.Water) lakes.Add(origin);
                    origin += new Vector2I((int)(cos * length * 1.2), (int)(sin * length * 1.2));
                    angle += random.NextDouble() * 1.4 - 0.7;
                }
            }
        }

        Scatter(Terrain.Water, water, 6, 12);
        Scatter(Terrain.Rock, rock, 5, 11);
        var sites = MapSites.Generate(cells, seed, extraRuins: area / 2400, hubRadius: 48);
        sites.Stamp(cells);
        var pads = new bool[size, size];
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
            if (cells[x, y] == Terrain.Grass)
            {
                pads[x, y] = true;
                cells[x, y] = Terrain.Dirt;
            }

        if (camps is { } startingCamps) startingCamps.PlaceResources(cells, seed);
        else if (!PlaceOpening(cells, center, random)) return null;

        // Fill land isolated by terrain or landmarks before placing any remote resources.
        var reached = new bool[size, size];
        var queue = new Queue<Vector2I>();
        void Visit(Vector2I cell)
        {
            int x = cell.X, y = cell.Y;
            if ((uint)x >= size || (uint)y >= size || reached[x, y] || !TestMap.IsBuildable(cells[x, y])) return;
            reached[x, y] = true;
            queue.Enqueue(cell);
        }
        Visit(new(center, center));
        while (queue.TryDequeue(out var cell))
        {
            Visit(cell + Vector2I.Left);
            Visit(cell + Vector2I.Right);
            Visit(cell + Vector2I.Up);
            Visit(cell + Vector2I.Down);
        }
        int meadow = random.Next(3, 7);
        for (int y = Margin; y < inner.End.Y; y++)
        for (int x = Margin; x < inner.End.X; x++)
        {
            if (!reached[x, y] && cells[x, y] == Terrain.Dirt) cells[x, y] = Terrain.Rock;
            if (cells[x, y] != Terrain.Dirt) continue;
            int dx = x - center, dy = y - center;
            if (camp.HasPoint(new(x, y)) && dx * dx + dy * dy < meadow * meadow + random.Next(15) ||
                cells[x - 1, y] == Terrain.Water || cells[x + 1, y] == Terrain.Water ||
                cells[x, y - 1] == Terrain.Water || cells[x, y + 1] == Terrain.Water) cells[x, y] = Terrain.Grass;
        }

        doomTown = DoomTownLayout.Place(seed, inner, cells, sites, pads, reached, camps);
        if (doomTown == null) return null;
        var townArea = doomTown.Area;
        for (int y = townArea.Position.Y; y < townArea.End.Y; y++)
        for (int x = townArea.Position.X; x < townArea.End.X; x++)
        {
            cells[x, y] = Terrain.Dirt;
            pads[x, y] = true;
        }

        var counts = new int[Enum.GetValues<Terrain>().Length];
        foreach (var cell in cells) counts[(int)cell]++;
        if (counts[(int)Terrain.Rock] > area * 16 / 100) return null;

        // Grow groves and seams out from a solid bank where possible. The first
        // two cells meet the bank, leaving a walkable detour around the other sides.
        Vector2I[] axes = [Vector2I.Right, Vector2I.Down, Vector2I.Left, Vector2I.Up];
        var banks = new List<(Vector2I start, Vector2I axis)>();
        bool Solid(Vector2I p) => cells[p.X, p.Y] is Terrain.Rock or Terrain.Water && !sites.IsBlocked(p.X, p.Y);
        for (int y = Margin; y < inner.End.Y; y++)
        for (int x = Margin; x < inner.End.X; x++)
        {
            var p = new Vector2I(x, y);
            if (!Solid(p)) continue;
            foreach (var axis in axes)
                if (TestMap.IsBuildable(cells[x + axis.X, y + axis.Y]) && Solid(p + new Vector2I(axis.Y, -axis.X)))
                    banks.Add((p + axis, axis));
        }

        bool Resources(Terrain tile, int perTenThousand)
        {
            bool oil = tile == Terrain.Oil;
            int group = oil ? 4 : 1;
            int budget = (int)Math.Round(area * perTenThousand / (10000.0 * group)) * group - counts[(int)tile];
            int depth = oil ? 1 : tile == Terrain.Forest ? 3 : 2;
            int misses = 0;
            for (int attempt = 0; budget > 0 && attempt < area; attempt++)
            {
                bool attach = !oil && banks.Count > 0 && misses < 50;
                var (start, axis) = attach ? banks[random.Next(banks.Count)] :
                    (new Vector2I(random.Next(Margin, inner.End.X), random.Next(Margin, inner.End.Y)), axes[random.Next(4)]);
                int width = oil ? 2 : random.Next(depth * 2, depth * 4 + 1) * 2;
                if (misses > 100) width = depth * 2;
                misses++;
                // Shift in pairs so each 2x2 collector still shares a straight bank.
                // A one-cell shift keeps neighbouring pairs connected at their tips.
                int slope = oil ? 0 : random.Next(2) * 2 - 1;
                int turn = random.Next(1, width / 2 + 1);
                int after = random.Next(-1, 2);
                var normal = new Vector2I(-axis.Y, axis.X);
                Vector2I At(int u, int v)
                {
                    int pair = Math.Clamp(u, 0, width - 1) / 2;
                    int offset = Math.Min(turn, pair) * slope + Math.Max(0, pair - turn) * after;
                    return start + axis * u + normal * (v + offset);
                }
                int first = attach ? 0 : -1;
                int clearance = oil ? 2 : depth + 2;
                bool clear = true;
                for (int u = first; clear && u <= width; u++)
                for (int v = -clearance; v < clearance; v++)
                {
                    var p = At(u, v);
                    if (!inner.HasPoint(p) || sites.IsReserved(p.X, p.Y) ||
                        !TestMap.IsBuildable(cells[p.X, p.Y]) || pads[p.X, p.Y])
                    {
                        clear = false;
                        break;
                    }
                }
                if (!clear) continue;
                misses = 0;
                // Each half fits the collector radius. Reserve both long edges for
                // 2x2 collectors, including the indentations in the resource outline.
                for (int u = 0; u < width; u++)
                {
                    int limit = Math.Min(u + 1, width - u);
                    int top = oil ? 1 : Math.Clamp(depth - random.Next(2), 1, limit);
                    int bottom = oil ? 1 : Math.Clamp(depth - random.Next(2), 1, limit);
                    // Clip the last column from the outside in.
                    if (budget < top + bottom)
                    {
                        top = Math.Clamp((budget + 1) / 2, budget - bottom, top);
                        bottom = Math.Min(bottom, budget - top);
                    }
                    for (int v = -clearance; v < clearance; v++)
                    {
                        var p = At(u, v);
                        if (v < -top || v >= bottom)
                        {
                            if (!oil) pads[p.X, p.Y] = true;
                            continue;
                        }
                        counts[(int)cells[p.X, p.Y]]--;
                        cells[p.X, p.Y] = tile;
                        budget--;
                    }
                }
            }
            return budget == 0;
        }

        if (!Resources(Terrain.Forest, 500) || !Resources(Terrain.Stone, 110) ||
            !Resources(Terrain.Iron, 80) || !Resources(Terrain.Gold, 45) || !Resources(Terrain.Oil, 15))
            return null;
        Scatter(Terrain.Grass, area * 32 / 100 - counts[(int)Terrain.Grass], 5, 16);
        if (camps is { } finishedCamps && !finishedCamps.CheckConnections(cells, inner, doomTown, reached))
            return null;
        var wild = PlaceWildZombies(seed, inner, cells, reached, townArea, camps);
        var outskirts = doomTown.PlaceOutskirts(inner, cells, sites, reached, wild, camps);
        if (outskirts == null) return null;
        doomTown = doomTown with { Outskirts = outskirts };
        // An already populated cell changes ownership instead of stacking two units.
        var occupied = new HashSet<Vector2I>(outskirts);
        wild = Array.FindAll(wild, spawn => !occupied.Contains(spawn.Cell));
        PlaceWildVaulters(wild, seed, inner, camps);
        return new MapLayout(seed, cells, sites, buildMargin: Margin, doomTown: doomTown)
        {
            Layout = camps?.Layout,
            FirstCenter = camps?.First ?? default,
            SecondCenter = camps?.Second ?? default,
            WildZombies = wild
        };
    }

    // Place each resource independently around HQ. A patch stays inside its
    // collector's reach, with a clear approach to the central 2x2 foundation.
    private static bool PlaceOpening(Terrain[,] cells, int center, Random random)
    {
        var hq = new Vector2I(center, center);
        var reserved = new List<Rect2I> { new(center - 4, center - 4, 8, 8) };
        bool Patch(Terrain tile, int radius, int count, int iron = 0)
        {
            for (int attempt = 0; attempt < 160; attempt++)
            {
                var offset = new Vector2I(random.Next(-10, 11), random.Next(-10, 11));
                if (offset.LengthSquared() > 121) continue;
                var origin = hq + offset;
                var zone = new Rect2I(origin - Vector2I.One * radius, Vector2I.One * (2 * radius));
                // Keep the far corner inside the 17-cell pocket and 30x30 camp,
                // allowing for the half-cell offset of the HQ center.
                var corner = offset.Abs() + Vector2I.One * radius;
                if (corner.X > 14 || corner.Y > 14 ||
                    (corner * 2 - Vector2I.One).LengthSquared() > 33 * 33) continue;
                if (reserved.Exists(other => other.Intersects(zone))) continue;
                reserved.Add(zone.Grow(1));

                bool collector = tile is Terrain.Forest or Terrain.Stone;
                int rotation = random.Next(4);
                var frontier = new List<Vector2I>();
                var patch = new List<Vector2I>();
                void Add(Vector2I p)
                {
                    if (p.X < -radius || p.X >= radius || p.Y < -radius || p.Y >= radius) return;
                    if (collector && p.X >= -1 && p.Y is -1 or 0) return;
                    if (!patch.Contains(p)) frontier.Add(p);
                }
                void Grow(Vector2I p)
                {
                    patch.Add(p);
                    Add(p + Vector2I.Up);
                    Add(p + Vector2I.Down);
                    Add(p + Vector2I.Left);
                    Add(p + Vector2I.Right);
                }
                if (collector) Grow(new(-2, random.Next(-1, 1)));
                else
                {
                    int core = tile == Terrain.Grass ? 3 : 1;
                    for (int y = -core; y < core; y++)
                    for (int x = -core; x < core; x++) Grow(new(x, y));
                }

                // Repeated frontier entries favour compact growth at concave edges.
                while (patch.Count < count)
                {
                    int index = random.Next(frontier.Count);
                    var next = frontier[index];
                    frontier.RemoveAt(index);
                    if (!patch.Contains(next)) Grow(next);
                }
                if (iron > 0) patch.Sort((a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
                for (int i = 0; i < patch.Count; i++)
                {
                    int u = patch[i].X, v = patch[i].Y;
                    for (int j = 0; j < rotation; j++) (u, v) = (-v - 1, u);
                    cells[origin.X + u, origin.Y + v] = i < iron ? Terrain.Iron : tile;
                }
                return true;
            }
            return false;
        }

        int stone = random.Next(4, 12), iron = random.Next(3, 10);
        if (!Patch(Terrain.Grass, 5, random.Next(44, 86)) ||
            !Patch(Terrain.Forest, 4, random.Next(10, 32)) ||
            !Patch(Terrain.Water, 3, random.Next(10, 31)) ||
            !Patch(Terrain.Stone, 3, stone + iron, iron) ||
            !Patch(Terrain.Oil, 1, 4)) return false;

        if (random.Next(3) == 0) Patch(Terrain.Forest, 3, random.Next(6, 16));
        if (random.Next(4) == 0) Patch(Terrain.Oil, 1, 4);
        return true;
    }
}
