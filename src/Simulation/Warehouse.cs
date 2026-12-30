using Godot;
using System;
using System.Collections.Generic;

public sealed partial class UnitWorld
{
    // Keep references to sites, including those under construction. Power, completion and
    // infection are read live so a state change never resets a collector's local clock.
    private readonly List<Building> _warehouses = new();

    private int StorageCapacity(int playerId)
    {
        int capacity = EconomyRules.Capacity;
        foreach (var warehouse in _warehouses)
            if (warehouse.OwnerId == playerId && warehouse.Complete && !warehouse.Infected)
                capacity += EconomyRules.WarehouseStorage;
        return capacity;
    }

    public static Rect2I WarehouseBounds(Vector2I origin, int extent = TestMap.Size)
    {
        const int radius = EconomyRules.WarehouseRadius;
        const int width = EconomyRules.WarehouseSize + 2 * radius;
        return new Rect2I(origin - Vector2I.One * radius, Vector2I.One * width)
            .Intersection(new Rect2I(0, 0, extent, extent));
    }

    public bool HasWarehouseBonus(BuildingKind kind, Vector2I origin)
    {
        if (_warehouses.Count == 0 || !_map.InBounds(origin) ||
            (ResourceCollection.Slot(kind) < 0 && kind != BuildingKind.OilPlatform)) return false;
        // Either player can supply the bonus. Centers on all four edges count equally.
        int size = EconomyRules.Building(kind).Definition.Size;
        var center = origin * 2 + Vector2I.One * size;
        const int reach = EconomyRules.WarehouseSize + 2 * EconomyRules.WarehouseRadius;
        foreach (var warehouse in _warehouses)
        {
            if (!warehouse.Complete || warehouse.Infected || !warehouse.Powered) continue;
            var delta = center - (warehouse.Origin * 2 + Vector2I.One * EconomyRules.WarehouseSize);
            if (Math.Abs(delta.X) <= reach && Math.Abs(delta.Y) <= reach) return true;
        }
        return false;
    }

    private static int Boost(int amount) => amount + (amount * EconomyRules.WarehouseBonusPercent + 50) / 100;

    private Harvest ApplyWarehouseBonus(BuildingKind kind, Vector2I origin, Harvest harvest) =>
        harvest == default || !HasWarehouseBonus(kind, origin) ? harvest :
            new Harvest(Boost(harvest.Wood), Boost(harvest.Stone), Boost(harvest.Iron),
                Boost(harvest.Food), Boost(harvest.Gold), Boost(harvest.Oil));

    public Harvest HarvestPreview(BuildingKind kind, Vector2I origin) =>
        ApplyWarehouseBonus(kind, origin, HarvestAt(kind, origin));

    public Harvest EffectiveHarvest(Building building) =>
        building.Definition.Kind == BuildingKind.AtlasConverter
            ? new Harvest(Oil: Operating(building) && AtlasHasFeedstock(building) ? EconomyRules.AtlasOil : 0)
            : ApplyWarehouseBonus(building.Definition.Kind, building.Origin, building.Harvest);

    private int FoodLoss(Building source, int after)
    {
        int before = source.Harvest.Food;
        return HasWarehouseBonus(source.Definition.Kind, source.Origin)
            ? Boost(before) - Boost(after) : before - after;
    }
}
