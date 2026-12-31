using System;
using System.Collections.Generic;

public sealed partial class UnitWorld
{
    private CommandResult CheckSiteTechnology(int player, EconomyBuilding rule, EconomyStatus balance)
    {
        if (rule.Requires is not Product tech) return CommandResult.Success;
        if (!balance.Unlocked(tech)) return CommandResult.Locked;
        return tech switch
        {
            Product.Cottages or Product.CrystalPalace or Product.LookoutTowers or Product.WoodenTraps
                when !HasOperatingFacility(player, BuildingKind.Workshop) =>
                CommandResult.NeedWorkshop,
            Product.StoneHouses or Product.PowerPlants or Product.ImmortalsAcademy or Product.VictoryMemorial
                when !HasOperatingFacility(player, BuildingKind.StoneWorkshop) =>
                CommandResult.NeedStoneWorkshop,
            Product.AdvancedMills or Product.AdvancedFarms or Product.AdvancedQuarries or Product.OilPlatforms
                or Product.EngineeringCenters or Product.SolarAirship or Product.AtlasConverter
                or Product.RadarTowers or Product.IronTraps
                when !HasOperatingFacility(player, BuildingKind.Foundry) =>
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

    // Read-only preview. Compact the caller's sorted list in place. A group shares
    // technology requirements, but market coverage can change the food cost per home.
    internal CommandResult FilterAffordableUpgrades(int player, BuildingKind kind, List<int> ids, out Price total)
    {
        total = default;
        if (!EconomyEnabled || !HasEconomyAccount(player) || EconomyRules.UpgradeTarget(kind) is not BuildingKind target)
        {
            ids.Clear();
            return CommandResult.Invalid;
        }
        var balance = FreeBuild ? default : Economy(player);
        var requirement = FreeBuild ? CommandResult.Success : CheckSiteTechnology(player, EconomyRules.Building(target), balance);
        if (requirement != CommandResult.Success)
        {
            ids.Clear();
            return requirement;
        }
        int count = 0;
        CommandResult reason = CommandResult.Invalid;
        for (int i = 0; i < ids.Count; i++)
        {
            if (!_buildings.TryGetValue(ids[i], out var site) || site.OwnerId != player ||
                site.Definition.Kind != kind || !site.Complete) continue;
            var state = UpgradeState(site);
            if (state != CommandResult.Success)
            {
                if (reason == CommandResult.Invalid) reason = state;
                continue;
            }
            if (!FreeBuild)
            {
                var cost = UpgradeCost(site);
                var next = new Price(total.Gold + cost.Gold, total.Wood + cost.Wood,
                    total.Stone + cost.Stone, total.Iron + cost.Iron, total.Workers + cost.Workers,
                    total.Food + cost.Food, total.Energy + cost.Energy, total.Oil + cost.Oil);
                reason = CheckCost(balance, next);
                if (reason != CommandResult.Success) continue;
                total = next;
            }
            ids[count++] = site.Id;
        }
        ids.RemoveRange(count, ids.Count - count);
        return count > 0 ? CommandResult.Success : reason;
    }

    private static CommandResult UpgradeState(Building building)
    {
        if (building.Upgrading) return CommandResult.Upgrading;
        if (building.Infected) return CommandResult.Infected;
        if (!building.Powered) return CommandResult.NoCoverage;
        return CommandResult.Success;
    }

    private CommandResult CheckUpgrade(Building building)
    {
        if (UpgradeRule(building) is not { } target) return CommandResult.Invalid;
        var state = UpgradeState(building);
        if (state != CommandResult.Success || FreeBuild) return state;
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
        building.Definition = next.IsGate ? next with { Direction = building.Definition.Direction } : next;
        building.ProgressTicks = next.BuildTicks;
        building.UpgradeTicks = -1;
        building.FreeConstruction |= building.FreeUpgrade;
        building.FreeUpgrade = false;
        if (ResourceCollection.Slot(next.Kind) >= 0)
            building.Harvest = HarvestAt(next.Kind, building.Origin);
    }

    // Charge upkeep against output, never against stock. Assign each operating
    // producer a share in ID order, independent of its local delivery tick.
    public Harvest NetDelivery(Building source) => NetDelivery(source, AtlasReady);

    private Harvest NetDelivery(Building source, bool atlasReady)
    {
        Harvest Delivery(Building building) => building.Definition.Kind == BuildingKind.AtlasConverter
            ? new Harvest(Oil: atlasReady ? EconomyRules.AtlasOil : 0) : EffectiveHarvest(building);

        var batch = Delivery(source);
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
            var kind = building.Definition.Kind;
            if (wood && kind == BuildingKind.PowerPlant) demand += EconomyRules.PowerPlantWood;
            if (!wood && kind == BuildingKind.VictoryMemorial) demand += EconomyRules.VictoryOilUpkeep;
            if (building.Id >= source.Id) continue;
            if (wood ? kind != BuildingKind.Sawmill : kind is not (BuildingKind.OilPlatform or BuildingKind.AtlasConverter))
                continue;
            var earlier = Delivery(building);
            demand -= wood ? earlier.Wood : earlier.Oil;
        }
        if (demand <= 0) return batch;
        return wood ? batch with { Wood = Math.Max(0, batch.Wood - demand) }
            : batch with { Oil = Math.Max(0, batch.Oil - demand) };
    }
}
