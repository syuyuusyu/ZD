// A completed layout owns its cells. Renderers only see terrain and logical footprints.
internal sealed class MapLayout
{
    private readonly Terrain[,] _cells;
    private readonly bool[,] _trialLots;

    internal int Seed { get; }
    internal MapSites Sites { get; }
    internal int ObstacleCount { get; }
    internal bool IsBuildingTrial => _trialLots != null;
    internal Terrain this[int x, int y] => _cells[x, y];

    internal MapLayout(int seed, Terrain[,] cells, MapSites sites, bool[,] trialLots = null)
    {
        Seed = seed;
        _cells = cells;
        Sites = sites;
        _trialLots = trialLots;
        foreach (var cell in cells)
            if (cell == Terrain.Rock) ObstacleCount++;
    }

    internal bool IsOpenLot(int x, int y) =>
        !Sites.IsReserved(x, y) && (_trialLots?[x, y] ?? _cells[x, y] == Terrain.Dirt);
}
