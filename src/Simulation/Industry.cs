using System;

public sealed partial class UnitWorld
{
    private CommandResult CheckSiteTechnology(int player, EconomyBuilding rule, EconomyStatus balance)
    {
        if (rule.Requires is not Product tech) return CommandResult.Success;
        if (!balance.Unlocked(tech)) return CommandResult.Locked;
        return tech switch
        {
            Product.Cottages when !HasOperatingFacility(player, BuildingKind.Workshop) =>
                CommandResult.NeedWorkshop,
            Product.StoneHouses or Product.PowerPlants when !HasOperatingFacility(player, BuildingKind.StoneWorkshop) =>
                CommandResult.NeedStoneWorkshop,
            Product.AdvancedMills or Product.AdvancedFarms or Product.AdvancedQuarries or Product.OilPlatforms
                or Product.EngineeringCenters when !HasOperatingFacility(player, BuildingKind.Foundry) =>
                CommandResult.NeedFoundry,
            _ => CommandResult.Success
        };
    }

    private static EconomyBuilding UpgradeRule(Building building) =>
        EconomyRules.UpgradeTarget(building.Definition.Kind) is BuildingKind next ? EconomyRules.Building(next) : null;

    public Price UpgradeCost(Building building)
    {
        if (UpgradeRule(building) is not { } target) return default;
        var old = PlacementCost(building.OwnerId, EconomyRules.Building(building.Definition.Kind), building.Origin);
        var next = PlacementCost(building.OwnerId, target, building.Origin);
        return new Price(Math.Max(0, next.Gold - old.Gold), Math.Max(0, next.Wood - old.Wood),
            Math.Max(0, next.Stone - old.Stone), Math.Max(0, next.Iron - old.Iron),
            Math.Max(0, next.Workers - old.Workers), Math.Max(0, next.Food - old.Food),
            Math.Max(0, next.Energy - old.Energy), Math.Max(0, next.Oil - old.Oil));
    }

    private CommandResult CheckUpgrade(Building building)
    {
        if (UpgradeRule(building) is not { } target) return CommandResult.Invalid;
        if (building.Upgrading) return CommandResult.Upgrading;
        if (building.Infected) return CommandResult.Infected;
        if (!building.Powered) return CommandResult.NoCoverage;
        if (FreeBuild) return CommandResult.Success;
        var balance = Economy(building.OwnerId);
        var requirement = CheckSiteTechnology(building.OwnerId, target, balance);
        return requirement == CommandResult.Success ? CheckCost(balance, UpgradeCost(building)) : requirement;
    }

    private void AdvanceUpgrade(Building building)
    {
        var next = UpgradeRule(building).Definition;
        if (++building.UpgradeTicks < next.BuildTicks && !InstantProduction) return;
        // The footprint, collection slot, harvest clock and entity ID stay unchanged.
        // Preserve accumulated damage so an upgrade cannot wipe out a recent hit.
        building.Health += next.MaxHealth - building.Definition.MaxHealth;
        building.Definition = next;
        building.ProgressTicks = next.BuildTicks;
        building.UpgradeTicks = -1;
        building.FreeConstruction |= building.FreeUpgrade;
        building.FreeUpgrade = false;
        if (ResourceCollection.Slot(next.Kind) >= 0)
            building.Harvest = HarvestAt(next.Kind, building.Origin);
    }

    // Charge upkeep against output, never against stock. Assign each operating
    // producer a share in ID order, independent of its local delivery tick.
    public Harvest NetDelivery(Building source)
    {
        var batch = EffectiveHarvest(source);
        if (batch.Wood == 0 && batch.Oil == 0) return batch;
        int player = source.OwnerId;
        bool wood = batch.Wood > 0;
        int demand = 0;
        if (!wood)
            foreach (var product in TrainedUnits)
                demand += _economyUnits[player, (int)product] * EconomyRules.Item(product).OilUpkeep;
        foreach (var building in _buildings.Values)
        {
            if (building.OwnerId != player || !Operating(building)) continue;
            if (wood && building.Definition.Kind == BuildingKind.PowerPlant) demand += EconomyRules.PowerPlantWood;
            if (building.Id >= source.Id || building.Definition.Kind != source.Definition.Kind) continue;
            var earlier = EffectiveHarvest(building);
            demand -= wood ? earlier.Wood : earlier.Oil;
        }
        if (demand <= 0) return batch;
        return wood ? batch with { Wood = Math.Max(0, batch.Wood - demand) }
            : batch with { Oil = Math.Max(0, batch.Oil - demand) };
    }
}
