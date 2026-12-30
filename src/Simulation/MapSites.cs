using System;
using System.Collections.Generic;

internal sealed class MapSites
{
    private readonly int _size;
    private const int RoadHalfLength = 11;
    // Reserve the three-cell road and its two shoulders.
    private const int RoadHalfWidth = 2;
    private static readonly (int X, int Y) Missing = (-1, -1);

    private readonly bool[,] _reserved;
    private readonly bool[,] _blocked;
    private readonly List<Area> _footprints = new();

    internal static MapSites Empty { get; } = new();
    // Each footprint covers only solid cells. Reservations also include walkable margins.
    internal IReadOnlyList<Area> Footprints { get; }
    internal readonly record struct Wreck(Area Footprint, bool Container);
    internal IReadOnlyList<Wreck> Wrecks { get; private set; }
    internal int BlockedCount { get; private set; }
    internal (int X, int Y) RoadStart { get; private set; } = Missing;
    internal (int X, int Y) RoadEnd { get; private set; } = Missing;
    internal (int X, int Y) Waterfront { get; private set; } = Missing;
    internal (int X, int Y) SmallRoadside { get; private set; } = Missing;
    internal (int X, int Y) LargeRoadside { get; private set; } = Missing;
    internal (int X, int Y) VergeStart { get; private set; } = Missing;
    internal (int X, int Y) VergeEnd { get; private set; } = Missing;
    internal bool WaterfrontAlongX { get; private set; }

    private MapSites(int size = TestMap.Size)
    {
        _size = size;
        _reserved = new bool[size, size];
        _blocked = new bool[size, size];
        Footprints = _footprints.AsReadOnly();
    }

    internal bool IsBlocked(int x, int y) => _blocked[x, y];
    internal bool IsReserved(int x, int y) => _reserved[x, y];

    // All four bounds are inclusive map-cell coordinates.
    internal readonly record struct Area(int Left, int Top, int Right, int Bottom)
    {
        internal int Width => Right - Left + 1;
        internal int Height => Bottom - Top + 1;
        internal (int X, int Y) Center => ((Left + Right) / 2, (Top + Bottom) / 2);
        internal bool Fits(int size) => Left >= 0 && Top >= 0 && Right < size && Bottom < size;
        internal static Area Around(int x, int y, int halfX, int halfY) =>
            new(x - halfX, y - halfY, x + halfX, y + halfY);
        internal Area Grow(int amount) => new(Left - amount, Top - amount, Right + amount, Bottom + amount);
        internal bool Overlaps(Area other) =>
            Left <= other.Right && Right >= other.Left && Top <= other.Bottom && Bottom >= other.Top;
    }

    private readonly record struct Roadside(Area Road, Area SmallLot, Area LargeLot, Area FirstVerge, Area SecondVerge, int Score)
    {
        internal bool Overlaps(Area area) => Road.Overlaps(area) || SmallLot.Overlaps(area)
            || LargeLot.Overlaps(area) || FirstVerge.Overlaps(area) || SecondVerge.Overlaps(area);
    }

    private readonly record struct WaterfrontSite(Area Lot, bool AlongX, int Score);

    // Keep the fixed trial coordinates compatible with existing saves.
    internal static MapSites Trial()
    {
        var result = new MapSites();
        result.PlaceRoad(new Roadside(Area.Around(50, 19, RoadHalfLength, RoadHalfWidth),
            Area.Around(44, 14, 2, 2), Area.Around(56, 13, 3, 3),
            Area.Around(53, 23, 0, 0), Area.Around(47, 23, 1, 1), 0));
        result.WaterfrontAlongX = true;
        result.Waterfront = result.Reserve(Area.Around(51, 30, 6, 2), solid: true);
        return result;
    }

    internal void Stamp(Terrain[,] cells)
    {
        for (int x = 0; x < _size; x++)
        for (int y = 0; y < _size; y++)
            if (_blocked[x, y]) cells[x, y] = Terrain.Rock;
    }

    internal static MapSites Generate(Terrain[,] cells, int seed, int extraRuins, int? hubRadius = null)
    {
        int size = cells.GetLength(0);
        // Summed areas make terrain and cliff checks independent of footprint size.
        var blocked = new int[size + 1, size + 1];
        var water = new int[size + 1, size + 1];
        var cliff = new int[size + 1, size + 1];
        bool Rock(int x, int y) => x < size && y < size && cells[x, y] == Terrain.Rock;
        for (int x = 0; x < size; x++)
        for (int y = 0; y < size; y++)
        {
            bool dirt = cells[x, y] == Terrain.Dirt;
            Add(blocked, x, y, !dirt);
            Add(water, x, y, cells[x, y] == Terrain.Water);
            Add(cliff, x, y, dirt && (Rock(x + 1, y) || Rock(x, y + 1)
                || Rock(x + 1, y + 1) || Rock(x + 2, y + 2)));
        }

        bool Clear(Area area) => area.Fits(size) && Count(blocked, area) == 0;
        int Exposure(Area area) => 6 * Count(cliff, area);
        bool NearWater(Area area, int distance)
        {
            // The expanding rectangles together measure grid distance, including at the corners.
            for (int dx = 0; dx <= distance; dx++)
            {
                int dy = distance - dx;
                if (Count(water, new Area(area.Left - dx, area.Top - dy, area.Right + dx, area.Bottom + dy)) > 0)
                    return true;
            }
            return false;
        }

        var roads = new List<Roadside>();
        var waterfronts = new List<WaterfrontSite>();
        // Limit the road/shore pair search on large maps. Outlying ruins still use the full map.
        int inset = hubRadius.HasValue ? Math.Max(0, size / 2 - hubRadius.Value) : 0;
        for (int x = inset; x < size - inset; x++)
        for (int y = inset; y < size - inset; y++)
        for (int direction = 0; direction < 2; direction++)
        {
            bool alongX = direction == 0;
            uint variation = unchecked((uint)seed * 2654435761u + (uint)x * 73856093u
                + (uint)y * 19349663u + (uint)direction * 83492791u);
            int tie = (int)((variation ^ (variation >> 13)) % 5);
            var lot = alongX ? Area.Around(x, y, 6, 2) : Area.Around(x, y, 2, 6);
            if (Clear(lot) && Count(water, lot.Grow(5)) > 0)
            {
                int shore = 1;
                while (shore <= 5 && !NearWater(lot, shore)) shore++;
                if (shore <= 5)
                {
                    var banks = alongX ? new Area(lot.Left, lot.Top - 3, lot.Right, lot.Bottom + 3)
                        : new Area(lot.Left - 3, lot.Top, lot.Right + 3, lot.Bottom);
                    int shorePenalty = shore == 1 ? 8 : 8 * Math.Max(0, shore - 3);
                    int sidePenalty = Math.Max(0, 12 - Count(water, banks)) / 2;
                    waterfronts.Add(new WaterfrontSite(lot, alongX, Exposure(lot) + shorePenalty + sidePenalty + tie));
                }
            }

            var road = alongX ? Area.Around(x, y, RoadHalfLength, RoadHalfWidth)
                : Area.Around(x, y, RoadHalfWidth, RoadHalfLength);
            if (!Clear(road)) continue;

            Area AlongRoad(int along, int across, int half) => alongX
                ? Area.Around(x + along, y + across, half, half)
                : Area.Around(x + across, y + along, half, half);

            int roadScore = Distance((x, y), (size / 2, size / 2)) + Exposure(road) + tie;
            Roadside? bestRoad = null;
            for (int order = -1; order <= 1; order += 2)
            for (int smallSide = -1; smallSide <= 1; smallSide += 2)
            {
                var smallLot = AlongRoad(6 * order, (RoadHalfWidth + 3) * smallSide, 2);
                if (!Clear(smallLot)) continue;
                for (int largeSide = -1; largeSide <= 1; largeSide += 2)
                {
                    var largeLot = AlongRoad(-6 * order, (RoadHalfWidth + 4) * largeSide, 3);
                    if (!Clear(largeLot)) continue;
                    for (int vergeSide = -1; vergeSide <= 1; vergeSide += 2)
                    {
                        var firstVerge = AlongRoad(-3 * order, (RoadHalfWidth + 2) * vergeSide, 0);
                        var secondVerge = AlongRoad(3 * order, (RoadHalfWidth + 2) * vergeSide, 1);
                        if (firstVerge.Overlaps(smallLot) || firstVerge.Overlaps(largeLot)
                            || secondVerge.Overlaps(smallLot) || secondVerge.Overlaps(largeLot)
                            || !Clear(firstVerge) || !Clear(secondVerge)) continue;
                        int score = roadScore + Exposure(smallLot) + Exposure(largeLot) + Exposure(firstVerge) + Exposure(secondVerge);
                        if (!Clear(firstVerge.Grow(1)) || !Clear(secondVerge.Grow(1))) score += 5;
                        if (!bestRoad.HasValue || score < bestRoad.Value.Score)
                            bestRoad = new Roadside(road, smallLot, largeLot, firstVerge, secondVerge, score);
                    }
                }
            }
            if (bestRoad.HasValue) roads.Add(bestRoad.Value);
        }

        var result = new MapSites(size);
        roads.Sort((a, b) => a.Score.CompareTo(b.Score));
        Roadside? chosenRoad = roads.Count > 0 ? roads[0] : null;
        WaterfrontSite? chosenWaterfront = null;
        int pairScore = int.MaxValue;
        foreach (var road in roads)
        {
            // Shore quality and road-to-waterfront distance can only increase this score.
            if (road.Score >= pairScore) break;
            foreach (var waterfront in waterfronts)
            {
                int score = road.Score + waterfront.Score + 2 * Distance(road.Road.Center, waterfront.Lot.Center);
                if (score >= pairScore || road.Overlaps(waterfront.Lot)) continue;
                // Leave clearance between the waterfront site and the roadside verge.
                var span = new Area(Math.Min(road.FirstVerge.Left, road.SecondVerge.Left), Math.Min(road.FirstVerge.Top, road.SecondVerge.Top),
                    Math.Max(road.FirstVerge.Right, road.SecondVerge.Right), Math.Max(road.FirstVerge.Bottom, road.SecondVerge.Bottom));
                if (waterfront.Lot.Grow(3).Overlaps(span)) score += 15;
                if (waterfront.Lot.Grow(2).Overlaps(road.LargeLot) || waterfront.Lot.Grow(2).Overlaps(road.SmallLot)) score += 12;
                if (score >= pairScore) continue;
                pairScore = score;
                chosenRoad = road;
                chosenWaterfront = waterfront;
            }
        }
        if (!chosenRoad.HasValue)
        {
            int best = int.MaxValue;
            foreach (var waterfront in waterfronts)
            {
                int score = waterfront.Score + Distance(waterfront.Lot.Center, (size / 2, size / 2));
                if (score >= best) continue;
                best = score;
                chosenWaterfront = waterfront;
            }
        }

        if (chosenRoad is Roadside sites) result.PlaceRoad(sites);
        if (chosenWaterfront is WaterfrontSite shoreSite)
        {
            result.Waterfront = result.Reserve(shoreSite.Lot, solid: true);
            result.WaterfrontAlongX = shoreSite.AlongX;
        }
        // Keep extra sites independent of waterways and resource placement.
        var random = new Random(seed ^ 0x4D51);
        for (int i = 0; i < extraRuins; i++)
        {
            int half = random.Next(2) == 0 ? 3 : 2;
            for (int attempt = 0; attempt < 240; attempt++)
            {
                var area = Area.Around(random.Next(7, size - 7), random.Next(7, size - 7), half, half);
                // Prefer wider gaps between sites, with a smaller margin after repeated attempts.
                if (!Clear(area.Grow(1)) || !result.Vacant(area.Grow(attempt < 100 ? 15 : 7))) continue;
                result.Reserve(area, solid: true);
                break;
            }
        }
        return result;
    }

    // Battle debris needs a solid base and a clear path around it. Other maps keep
    // the original cosmetic scatter so their saved terrain and budgets stay intact.
    internal void PlaceBattleWrecks(Terrain[,] cells, int seed)
    {
        if (VergeStart != Missing)
        {
            Block(Area.Around(VergeStart.X, VergeStart.Y, 0, 0));
            Block(Area.Around(VergeEnd.X, VergeEnd.Y, 1, 1));
        }
        var random = new Random(seed ^ 357);
        var wrecks = new List<Wreck>();
        for (int attempt = 0; attempt < 300 && wrecks.Count < 55; attempt++)
        {
            int x = random.Next(2, _size - 3), y = random.Next(2, _size - 3);
            bool alongX = random.Next(2) == 0;
            var area = new Area(x, y, alongX ? x + 1 : x, alongX ? y : y + 1);
            var margin = area.Grow(1);
            if (!Vacant(margin)) continue;
            bool clear = true;
            for (int j = margin.Top; clear && j <= margin.Bottom; j++)
            for (int i = margin.Left; i <= margin.Right; i++)
                if (cells[i, j] != Terrain.Dirt) { clear = false; break; }
            if (!clear) continue;
            Reserve(margin);
            Block(area);
            wrecks.Add(new Wreck(area, random.Next(2) == 0));
        }
        Wrecks = wrecks.AsReadOnly();
    }

    private bool Vacant(Area area)
    {
        for (int x = Math.Max(0, area.Left); x <= Math.Min(_size - 1, area.Right); x++)
        for (int y = Math.Max(0, area.Top); y <= Math.Min(_size - 1, area.Bottom); y++)
            if (_reserved[x, y]) return false;
        return true;
    }

    private void PlaceRoad(Roadside sites)
    {
        var (x, y) = sites.Road.Center;
        bool alongX = sites.Road.Right - sites.Road.Left == 2 * RoadHalfLength;
        RoadStart = alongX ? (sites.Road.Left, y) : (x, sites.Road.Top);
        RoadEnd = alongX ? (sites.Road.Right, y) : (x, sites.Road.Bottom);
        Reserve(sites.Road);
        SmallRoadside = Reserve(sites.SmallLot, solid: true);
        LargeRoadside = Reserve(sites.LargeLot, solid: true);
        VergeStart = Reserve(sites.FirstVerge);
        VergeEnd = Reserve(sites.SecondVerge);
    }

    private (int X, int Y) Reserve(Area area, bool solid = false)
    {
        for (int x = area.Left; x <= area.Right; x++)
        for (int y = area.Top; y <= area.Bottom; y++)
            _reserved[x, y] = true;

        if (solid)
        {
            // The one-tile outer margin is reserved and remains walkable.
            Area footprint = area.Grow(-1);
            _footprints.Add(footprint);
            Block(footprint);
        }
        return area.Center;
    }

    private void Block(Area footprint)
    {
        for (int x = footprint.Left; x <= footprint.Right; x++)
        for (int y = footprint.Top; y <= footprint.Bottom; y++)
            _blocked[x, y] = true;
        BlockedCount += footprint.Width * footprint.Height;
    }

    private static int Distance((int X, int Y) from, (int X, int Y) to) =>
        Math.Abs(from.X - to.X) + Math.Abs(from.Y - to.Y);

    private static void Add(int[,] totals, int x, int y, bool marked) =>
        totals[x + 1, y + 1] = totals[x, y + 1] + totals[x + 1, y] - totals[x, y] + (marked ? 1 : 0);

    private static int Count(int[,] totals, Area area)
    {
        int size = totals.GetLength(0) - 1;
        int left = Math.Max(0, area.Left), top = Math.Max(0, area.Top);
        int right = Math.Min(size, area.Right + 1), bottom = Math.Min(size, area.Bottom + 1);
        return totals[right, bottom] - totals[left, bottom] - totals[right, top] + totals[left, top];
    }
}
