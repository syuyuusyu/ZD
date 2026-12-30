using Godot;
using System;
using System.IO;

public readonly record struct Harvest(int Wood = 0, int Stone = 0, int Iron = 0, int Food = 0, int Gold = 0, int Oil = 0);

public static class ResourceCollection
{
    private sealed record Area(BuildingKind Kind, int Radius)
    {
        public int Size { get; } = EconomyRules.Building(Kind).Definition.Size;
        public int Width => Size + 2 * Radius;
    }

    private static readonly Area[] Areas =
    [
        new(BuildingKind.Sawmill, 3),
        new(BuildingKind.Hunter, 3),
        new(BuildingKind.Quarry, 2),
        new(BuildingKind.Farm, 2),
        new(BuildingKind.Fisher, 3)
    ];

    internal static int Slot(BuildingKind kind) => kind switch
    {
        BuildingKind.Sawmill => 0,
        BuildingKind.Hunter => 1,
        BuildingKind.Quarry or BuildingKind.AdvancedQuarry => 2,
        BuildingKind.Farm or BuildingKind.AdvancedFarm => 3,
        BuildingKind.Fisher => 4,
        _ => -1
    };

    internal static int Count => Areas.Length;

    public static bool IsFarm(BuildingKind kind) => kind is BuildingKind.Farm or BuildingKind.AdvancedFarm;

    public static int FarmFoodPerCell(BuildingKind kind) => kind switch
    {
        BuildingKind.Farm => 2,
        BuildingKind.AdvancedFarm => 4,
        _ => 0
    };

    public static int Radius(BuildingKind kind)
    {
        int slot = Slot(kind);
        return slot >= 0 ? Areas[slot].Radius : 0;
    }

    public static int Width(BuildingKind kind)
    {
        int slot = Slot(kind);
        return slot >= 0 ? Areas[slot].Width : 0;
    }

    // Expand the footprint by the same number of cells on each side, including corners.
    public static Rect2I Bounds(BuildingKind kind, Vector2I origin, int extent = TestMap.Size)
    {
        int slot = Slot(kind);
        var mapBounds = new Rect2I(0, 0, extent, extent);
        if (slot < 0 || !mapBounds.HasPoint(origin)) return default;
        var area = Areas[slot];
        var square = new Rect2I(origin - Vector2I.One * area.Radius, Vector2I.One * area.Width);
        return square.Intersection(mapBounds);
    }

    public static bool Contains(BuildingKind kind, Vector2I origin, Vector2I cell, int extent = TestMap.Size) =>
        Bounds(kind, origin, extent).HasPoint(cell);
}

public sealed partial class UnitWorld
{
    private int[,,] _collectionClaims;

    public int CollectorAt(BuildingKind kind, Vector2I cell)
    {
        int slot = ResourceCollection.Slot(kind);
        return EconomyEnabled && _collectionClaims != null && slot >= 0 && _map.InBounds(cell)
            ? _collectionClaims[slot, cell.X, cell.Y] : 0;
    }

    public bool IsFarmGrass(Vector2I origin, Vector2I cell)
    {
        // Exclude the farmhouse even in the preview, before it occupies the map.
        int size = EconomyRules.Building(BuildingKind.Farm).Definition.Size;
        return ResourceCollection.Contains(BuildingKind.Farm, origin, cell, _map.Extent) &&
            !new Rect2I(origin, Vector2I.One * size).HasPoint(cell) &&
            _map[cell] == Terrain.Grass && _map.BuildingAt(cell) == 0;
    }

    public int FarmFoodLost(Vector2I origin, int size) => CoveredFoodLoss(BuildingKind.Farm, origin, size);

    private int HunterFoodAt(Vector2I cell)
    {
        if (_map.BuildingAt(cell) != 0) return 0;
        return _map[cell] switch
        {
            Terrain.Dirt => 16,
            Terrain.Grass => 24,
            Terrain.Forest => 48,
            _ => 0
        };
    }

    public bool IsHunterSource(Vector2I origin, Vector2I cell) =>
        cell != origin && ResourceCollection.Contains(BuildingKind.Hunter, origin, cell, _map.Extent) && HunterFoodAt(cell) != 0;

    private int HunterHarvest(Vector2I origin, ReadOnlySpan<Vector2I> covered = default)
    {
        var bounds = ResourceCollection.Bounds(BuildingKind.Hunter, origin, _map.Extent);
        int food = 0;
        for (int y = bounds.Position.Y; y < bounds.End.Y; y++)
        for (int x = bounds.Position.X; x < bounds.End.X; x++)
        {
            var cell = new Vector2I(x, y);
            if (cell != origin && !covered.Contains(cell)) food += HunterFoodAt(cell);
        }
        return RoundHarvest(food);
    }

    public int HunterFoodLost(Vector2I origin, int size) => CoveredFoodLoss(BuildingKind.Hunter, origin, size);

    internal int CoveredFoodLoss(BuildingKind kind, Vector2I origin, int size, BuildingDefinition site = null)
    {
        if (!EconomyEnabled || _collectionClaims == null || size <= 0) return 0;
        var square = new Rect2I(origin, Vector2I.One * size)
            .Intersection(new Rect2I(0, 0, _map.Extent, _map.Extent));
        int count = site?.CellCount ?? square.Area;
        if (count <= 0) return 0;
        Span<Vector2I> cells = count <= 16 ? stackalloc Vector2I[count] : new Vector2I[count];
        for (int i = 0; i < count; i++)
            cells[i] = site?.CellAt(origin, i) ?? square.Position + new Vector2I(i % square.Size.X, i / square.Size.X);

        int food = 0;
        for (int i = 0; i < count; i++)
        {
            int id = CollectorAt(kind, cells[i]);
            if (id == 0) continue;
            var source = _buildings[id];
            // Round once per affected collector, including gates that cover multiple cells.
            var bounds = ResourceCollection.Bounds(kind, source.Origin, _map.Extent);
            bool seen = false;
            for (int j = 0; j < i; j++)
                if (bounds.HasPoint(cells[j])) { seen = true; break; }
            if (seen) continue;
            if (kind == BuildingKind.Hunter)
            {
                food += FoodLoss(source, HunterHarvest(source.Origin, cells));
                continue;
            }
            int after = source.Harvest.Food;
            int foodPerCell = ResourceCollection.FarmFoodPerCell(source.Definition.Kind);
            foreach (var cell in cells)
                if (IsFarmGrass(source.Origin, cell)) after -= foodPerCell;
            food += FoodLoss(source, after);
        }
        return food;
    }

    // A single footprint can cover several farms and hunters, including a teammate's.
    private void RefreshCoveredFoodSources(Building site)
    {
        if (_collectionClaims == null) return;
        RefreshCoveredFoodSource(BuildingKind.Farm, site);
        RefreshCoveredFoodSource(BuildingKind.Hunter, site);
    }

    private void RefreshCoveredFoodSource(BuildingKind kind, Building site)
    {
        // A farm's own central footprint was already excluded from its harvest.
        if (ResourceCollection.Slot(site.Definition.Kind) == ResourceCollection.Slot(kind)) return;
        Span<int> refreshed = stackalloc int[site.Definition.CellCount];
        int count = 0;
        for (int i = 0; i < site.Definition.CellCount; i++)
        {
            int id = CollectorAt(kind, site.Definition.CellAt(site.Origin, i));
            if (id == 0 || refreshed[..count].Contains(id)) continue;
            refreshed[count++] = id;
            var collector = _buildings[id];
            collector.Harvest = HarvestAt(collector.Definition.Kind, collector.Origin);
        }
    }

    private static int RoundHarvest(int hundredths) =>
        hundredths == 0 ? 0 : Math.Max(1, (hundredths + 50) / 100);

    public Harvest HarvestAt(BuildingKind kind, Vector2I origin)
    {
        if (kind == BuildingKind.Hunter) return new Harvest(Food: HunterHarvest(origin));
        if (kind == BuildingKind.OilPlatform) return OilHarvest(origin);
        var bounds = ResourceCollection.Bounds(kind, origin, _map.Extent);
        if (!bounds.HasArea()) return default;
        var footprint = new Rect2I(origin, Vector2I.One * EconomyRules.Building(kind).Definition.Size);
        int wood = 0, stone = 0, iron = 0, food = 0, gold = 0;
        int foodPerCell = ResourceCollection.FarmFoodPerCell(kind);
        int mineFactor = kind == BuildingKind.AdvancedQuarry ? 2 : 1;
        for (int y = bounds.Position.Y; y < bounds.End.Y; y++)
        for (int x = bounds.Position.X; x < bounds.End.X; x++)
        {
            var cell = new Vector2I(x, y);
            if (footprint.HasPoint(cell)) continue;
            if (foodPerCell != 0)
            {
                if (_map[cell] == Terrain.Grass && _map.BuildingAt(cell) == 0) food += foodPerCell * 100;
                continue;
            }

            // Other collectors use the underlying terrain regardless of nearby buildings.
            switch ((kind, _map[cell]))
            {
                case (BuildingKind.Sawmill, Terrain.Forest): wood += 50; break;
                case (BuildingKind.Quarry or BuildingKind.AdvancedQuarry, Terrain.Stone): stone += 50 * mineFactor; break;
                case (BuildingKind.Quarry or BuildingKind.AdvancedQuarry, Terrain.Iron): iron += 50 * mineFactor; break;
                case (BuildingKind.Quarry or BuildingKind.AdvancedQuarry, Terrain.Gold): gold += 10 * mineFactor; break;
                case (BuildingKind.Fisher, Terrain.Water): food += 66; break;
            }
        }

        return new Harvest(RoundHarvest(wood), RoundHarvest(stone), RoundHarvest(iron), RoundHarvest(food), gold);
    }

    private Harvest OilHarvest(Vector2I origin)
    {
        // The deposit is the footprint. It has no separate collection claim.
        int size = EconomyRules.Building(BuildingKind.OilPlatform).Definition.Size;
        if (!_map.InBounds(origin) || !_map.InBounds(origin + Vector2I.One * (size - 1)))
            return default;
        for (int y = origin.Y; y < origin.Y + size; y++)
        for (int x = origin.X; x < origin.X + size; x++)
            if (_map[new(x, y)] != Terrain.Oil) return default;
        return new Harvest(Oil: 10);
    }

    private CommandResult CheckCollection(BuildingKind kind, Vector2I origin, out Harvest harvest, bool existing = false)
    {
        harvest = default;
        if (kind == BuildingKind.OilPlatform)
        {
            harvest = OilHarvest(origin);
            return harvest == default ? CommandResult.NoYield : CommandResult.Success;
        }
        int slot = ResourceCollection.Slot(kind);
        if (slot < 0) return CommandResult.Success;
        var adjacentRequired = kind switch
        {
            BuildingKind.Fisher => CommandResult.NeedsWater,
            BuildingKind.Sawmill => CommandResult.NeedsWood,
            BuildingKind.Quarry or BuildingKind.AdvancedQuarry => CommandResult.NeedsMineral,
            _ => CommandResult.Success
        };
        if (adjacentRequired != CommandResult.Success && !BordersResource(kind, origin))
            return adjacentRequired;

        if (_collectionClaims != null)
        {
            var bounds = ResourceCollection.Bounds(kind, origin, _map.Extent);
            for (int y = bounds.Position.Y; y < bounds.End.Y; y++)
            for (int x = bounds.Position.X; x < bounds.End.X; x++)
                if (_collectionClaims[slot, x, y] != 0) return CommandResult.CollectionOverlap;
        }
        harvest = HarvestAt(kind, origin);
        // A farm may be planted at zero yield. An existing hunter can lose all available cells.
        return harvest == default && !ResourceCollection.IsFarm(kind) && !(existing && kind == BuildingKind.Hunter)
            ? CommandResult.NoYield : CommandResult.Success;
    }

    private bool BordersResource(BuildingKind kind, Vector2I origin)
    {
        bool IsResource(Vector2I cell)
        {
            if (!_map.InBounds(cell)) return false;
            return kind switch
            {
                BuildingKind.Fisher => _map[cell] == Terrain.Water,
                BuildingKind.Sawmill => _map[cell] == Terrain.Forest,
                BuildingKind.Quarry or BuildingKind.AdvancedQuarry => _map[cell] is Terrain.Stone or Terrain.Iron or Terrain.Gold,
                _ => false
            };
        }
        int size = EconomyRules.Building(kind).Definition.Size;
        for (int i = 0; i < size; i++)
            if (IsResource(origin + new Vector2I(i, -1)) || IsResource(origin + new Vector2I(i, size)) ||
                IsResource(origin + new Vector2I(-1, i)) || IsResource(origin + new Vector2I(size, i)))
                return true;
        return false;
    }

    private void SetCollectionClaims(Building building, bool reserve)
    {
        int slot = ResourceCollection.Slot(building.Definition.Kind);
        if (slot < 0) return;
        if (reserve) _collectionClaims ??= new int[ResourceCollection.Count, _map.Extent, _map.Extent];
        if (_collectionClaims == null) return;

        var bounds = ResourceCollection.Bounds(building.Definition.Kind, building.Origin, _map.Extent);
        for (int y = bounds.Position.Y; y < bounds.End.Y; y++)
        for (int x = bounds.Position.X; x < bounds.End.X; x++)
        {
            if (reserve) _collectionClaims[slot, x, y] = building.Id;
            else if (_collectionClaims[slot, x, y] == building.Id) _collectionClaims[slot, x, y] = 0;
        }
    }

    internal void RebuildCollections()
    {
        if (_collectionClaims != null) Array.Clear(_collectionClaims);
        if (!EconomyEnabled) return;

        foreach (var building in _buildings.Values)
        {
            if (CheckCollection(building.Definition.Kind, building.Origin, out var harvest, existing: true) != CommandResult.Success)
                throw new InvalidDataException("Invalid resource collection area.");
            building.Harvest = harvest;
            SetCollectionClaims(building, reserve: true);
        }
    }
}
