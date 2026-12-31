using Godot;

public enum Terrain
{
    Grass,
    Water,
    Rock,
    Bridge,
    Forest,
    Stone,
    Iron,
    Dirt,
    Gold,
    Oil
}

public enum TerrainEdit { Dig, PlaceRock, BuildBridge, RemoveBridge }

public readonly record struct TerrainChange(int Tick, int Version, Vector2I Cell, Terrain Before, Terrain After);
public readonly record struct BuildingChange(int Tick, int Version, Vector2I Origin, int Size, int Before, int After,
    Vector2I GateAxis = default);

public sealed partial class TestMap
{
    // Default for the original fixed scenarios. Generated maps use Extent.
    public const int Size = 128;
    public int Extent { get; }
    public Rect2I BuildArea { get; }
    internal bool RandomEconomy => BattleLayout?.BuildMargin > 0;
    internal MapLayout BattleLayout { get; }

    private static readonly Terrain[,] Layout = new Terrain[Size, Size];
    private readonly Terrain[,] _cells;
    private readonly bool[,] _bridges;
    private readonly int[,] _buildings;
    private enum BuildingPassage : byte { None, Friendly, All }
    private readonly BuildingPassage[,] _buildingPassage;
    private int _trapCells;

    public int Version { get; private set; }
    public int TerrainVersion { get; private set; }
    public event System.Action<TerrainChange> Changed;
    public event System.Action<BuildingChange> BuildingChanged;

    public TestMap() : this(null) { }

    internal TestMap(MapLayout battleLayout)
    {
        BattleLayout = battleLayout;
        Extent = battleLayout?.Extent ?? Size;
        BuildArea = new Rect2I(0, 0, Extent, Extent).Grow(-(battleLayout?.BuildMargin ?? 0));
        _cells = battleLayout?.CopyCells() ?? (Terrain[,])Layout.Clone();
        _bridges = new bool[Extent, Extent];
        _buildings = new int[Extent, Extent];
        _buildingPassage = new BuildingPassage[Extent, Extent];
    }

    static TestMap()
    {
        // Lake west of the central clearing.
        Fill(54, 60, 56, 60, Terrain.Water);
        Fill(52, 61, 58, 62, Terrain.Water);
        Fill(50, 63, 59, 66, Terrain.Water);
        Fill(50, 67, 58, 68, Terrain.Water);
        Fill(51, 69, 57, 70, Terrain.Water);
        Fill(53, 71, 56, 72, Terrain.Water);
        Fill(54, 73, 55, 73, Terrain.Water);

        // Rocky outcrops east of the clearing.
        Fill(70, 52, 72, 54, Terrain.Rock);
        Fill(69, 55, 75, 57, Terrain.Rock);
        Fill(70, 58, 74, 59, Terrain.Rock);
        Fill(76, 59, 78, 63, Terrain.Rock);
        Fill(77, 61, 79, 62, Terrain.Rock);
        Fill(74, 64, 76, 65, Terrain.Rock);
        Fill(75, 66, 76, 66, Terrain.Rock);

        // Two ridges leave a one-cell-wide passage along y=32.
        Fill(18, 23, 43, 31, Terrain.Rock);
        Fill(18, 33, 43, 41, Terrain.Rock);
        Fill(22, 21, 32, 22, Terrain.Rock);
        Fill(30, 42, 39, 44, Terrain.Rock);

        // A continuous rock wall encloses a separate grass clearing.
        Fill(90, 88, 104, 102, Terrain.Rock);
        Fill(92, 90, 102, 100, Terrain.Grass);
    }

    public Terrain this[Vector2I cell] => _bridges[cell.X, cell.Y] ? Terrain.Bridge : _cells[cell.X, cell.Y];

    public static bool Contains(Vector2I cell) =>
        cell.X >= 0 && cell.X < Size && cell.Y >= 0 && cell.Y < Size;

    public bool InBounds(Vector2I cell) =>
        (uint)cell.X < Extent && (uint)cell.Y < Extent;

    public int BuildingAt(Vector2I cell) => InBounds(cell) ? _buildings[cell.X, cell.Y] : 0;

    internal int BuildingAt(Vector2I cell, bool includeTraps)
    {
        int id = BuildingAt(cell);
        return id != 0 && !includeTraps && _buildingPassage[cell.X, cell.Y] == BuildingPassage.All ? 0 : id;
    }

    internal bool HasTraps => _trapCells != 0;

    internal int TrapAt(Vector2I cell) =>
        HasTraps && InBounds(cell) && _buildingPassage[cell.X, cell.Y] == BuildingPassage.All
            ? _buildings[cell.X, cell.Y] : 0;

    public int Cost(Vector2I cell) => Cost(cell, friendly: false);

    public int Cost(Vector2I cell, bool friendly)
    {
        if (BuildingAt(cell) != 0)
        {
            var passage = _buildingPassage[cell.X, cell.Y];
            if (passage != BuildingPassage.All && !(friendly && passage == BuildingPassage.Friendly))
                return int.MaxValue;
        }
        return TerrainCost(cell);
    }

    public static bool IsBuildable(Terrain terrain) => terrain is Terrain.Grass or Terrain.Dirt;

    internal int TerrainCost(Vector2I cell) => !InBounds(cell) || _doomCells?[cell.X, cell.Y] != null ? int.MaxValue : this[cell] switch
    {
        Terrain.Grass or Terrain.Dirt or Terrain.Stone or Terrain.Iron or Terrain.Gold or Terrain.Oil => 10,
        Terrain.Bridge => 14,
        _ => int.MaxValue
    };

    public bool IsWalkable(Vector2I cell) => Cost(cell) != int.MaxValue;
    public bool IsWalkable(Vector2I cell, bool friendly) => Cost(cell, friendly) != int.MaxValue;

    internal void SetBuilding(Vector2I origin, BuildingDefinition definition, int buildingId, int tick)
    {
        // The caller validates the entire footprint, including its current owner.
        int before = _buildings[origin.X, origin.Y];
        if (before == buildingId) return;
        StampBuilding(origin, definition, buildingId);
        // Traps reserve construction space without invalidating paths or sight.
        if (!definition.IsTrap) Version++;
        BuildingChanged?.Invoke(new BuildingChange(tick, Version, origin, definition.Size, before, buildingId,
            definition.IsGate ? definition.GateAxis : default));
    }

    private void StampBuilding(Vector2I origin, BuildingDefinition definition, int id)
    {
        var passage = id == 0 ? BuildingPassage.None :
            definition.IsTrap ? BuildingPassage.All :
            definition.AllowsFriendlyPassage ? BuildingPassage.Friendly : BuildingPassage.None;
        if (definition.IsTrap) _trapCells += id == 0 ? -definition.CellCount : definition.CellCount;
        for (int i = 0; i < definition.CellCount; i++)
        {
            var cell = definition.CellAt(origin, i);
            _buildings[cell.X, cell.Y] = id;
            _buildingPassage[cell.X, cell.Y] = passage;
        }
    }

    internal bool TryEdit(Vector2I cell, TerrainEdit edit, int tick, bool occupied)
    {
        if (!InBounds(cell) || _buildings[cell.X, cell.Y] != 0) return false;
        var before = this[cell];
        var after = (before, edit) switch
        {
            (Terrain.Rock, TerrainEdit.Dig) when BattleLayout?.Sites.IsBlocked(cell.X, cell.Y) != true &&
                (!BuildingTrial || !BuildingTestMap.Ruins.IsBlocked(cell.X, cell.Y)) => Terrain.Grass,
            (Terrain.Grass, TerrainEdit.PlaceRock) when !occupied => Terrain.Rock,
            (Terrain.Water, TerrainEdit.BuildBridge) => Terrain.Bridge,
            (Terrain.Bridge, TerrainEdit.RemoveBridge) when !occupied => Terrain.Water,
            _ => before
        };
        if (after == before) return false;
        if (after == Terrain.Bridge || before == Terrain.Bridge)
            _bridges[cell.X, cell.Y] = after == Terrain.Bridge;
        else
            _cells[cell.X, cell.Y] = after;
        Version++;
        TerrainVersion++;
        Changed?.Invoke(new TerrainChange(tick, Version, cell, before, after));
        return true;
    }

    private static void Fill(int xMin, int yMin, int xMax, int yMax, Terrain terrain)
    {
        for (int y = yMin; y <= yMax; y++)
        {
            for (int x = xMin; x <= xMax; x++)
                Layout[x, y] = terrain;
        }
    }
}
