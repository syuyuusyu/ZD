using Godot;

internal enum CoopLayout : byte { Shared, Separate }

// A completed layout owns its cells. Renderers only see terrain and logical footprints.
internal sealed class MapLayout
{
    private readonly Terrain[,] _cells;
    private readonly bool[,] _trialLots;

    internal int Extent => _cells.GetLength(0);
    internal int BuildMargin { get; }
    internal Terrain[,] CopyCells() => (Terrain[,])_cells.Clone();
    internal int Seed { get; }
    internal CoopLayout? Layout { get; init; }
    internal Vector2I FirstCenter { get; init; }
    internal Vector2I SecondCenter { get; init; }
    internal MapSites Sites { get; }
    internal DoomTownLayout DoomTown { get; }
    internal WildSpawn[] WildZombies { get; init; } = [];
    internal int ObstacleCount { get; }
    internal bool IsBuildingTrial => _trialLots != null;
    internal Terrain this[int x, int y] => _cells[x, y];

    internal MapLayout(int seed, Terrain[,] cells, MapSites sites, bool[,] trialLots = null, int buildMargin = 0,
        DoomTownLayout doomTown = null)
    {
        BuildMargin = buildMargin;
        Seed = seed;
        _cells = cells;
        Sites = sites;
        DoomTown = doomTown;
        _trialLots = trialLots;
        foreach (var cell in cells)
            if (cell == Terrain.Rock) ObstacleCount++;
    }

    internal bool IsOpenLot(int x, int y) =>
        DoomTown?.Area.HasPoint(new(x, y)) != true && !Sites.IsReserved(x, y) &&
        (_trialLots?[x, y] ?? _cells[x, y] == Terrain.Dirt);
}
