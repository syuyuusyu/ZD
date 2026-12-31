using Godot;
using System;
using System.Linq;

internal static class IndustryTests
{
    private static int _sequence = 3_000_000;

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    public static void RunAll()
    {
        TestIndustryRules();
        WonderTests.RunAll();
        TestHousingUpgradeRefund();
        TestDefensiveUpgrades();
        TestPowerPlantReservationAndState();
        TestTrapResearchAndPlacement();
        TestBankHousingRounding();
        TestOilFieldSpacing();
        TestOilDepositAndWarehouseBonus();
        TestIndustryOperations();
    }

    private static void TestIndustryRules()
    {
        Check(EconomyRules.Building(BuildingKind.Cottage) is
            { Definition.Size: 2, Definition.MaxHealth: 200, Cost: var cottageCost, GoldChange: 18,
              Workers: 4, Food: 0, Energy: 0, Population: 8 } &&
            cottageCost == new Price(120, 12, Food: 8, Energy: 3),
            "Cottage cost, income or population differs from the industry table");
        Check(EconomyRules.Building(BuildingKind.StoneHouse) is
            { Definition.Size: 2, Definition.MaxHealth: 500, Cost: var stoneHouseCost, GoldChange: 40,
              Workers: 8, Food: 0, Energy: 0, Population: 16 } &&
            stoneHouseCost == new Price(300, 5, 10, Food: 16, Energy: 10),
            "Stone house rules differ from the industry table");
        Check(EconomyRules.Building(BuildingKind.PowerPlant) is
            { Definition.Size: 3, Cost: var plantCost, GoldChange: -40, Energy: 160 } &&
            plantCost == new Price(800, 50, 30, Workers: 8) && EconomyRules.PowerPlantWood == 10,
            "Power plant construction or wood consumption is wrong");
        Check(EconomyRules.Building(BuildingKind.Foundry) is
            { Definition.Size: 4, Cost: var foundryCost, GoldChange: -100 } &&
            foundryCost == new Price(3000, 30, 50, 50, Workers: 40, Energy: 50),
            "Foundry rules differ from the industry table");
        Check(EconomyRules.Building(BuildingKind.AdvancedMill).Cost == new Price(800, Iron: 20, Workers: 6) &&
            EconomyRules.Building(BuildingKind.AdvancedFarm).Cost ==
                new Price(1200, 30, 20, 20, Energy: 30, Oil: 20) &&
            EconomyRules.Building(BuildingKind.AdvancedQuarry).Cost ==
                new Price(1200, 30, Iron: 20, Workers: 6, Energy: 15, Oil: 20),
            "Advanced extractor construction costs are wrong");
        Check(EconomyRules.Building(BuildingKind.OilPlatform).Cost ==
                new Price(1200, Stone: 20, Iron: 20, Workers: 10, Energy: 30) &&
            EconomyRules.Building(BuildingKind.EngineeringCenter).Cost ==
                new Price(3000, Stone: 40, Iron: 40, Workers: 30, Energy: 50, Oil: 20),
            "Oil platform or engineering center construction cost is wrong");

        Check(EconomyRules.Building(BuildingKind.StoneWall) is
            { Definition.Size: 1, Definition.MaxHealth: 800, Definition.BuildTicks: 15 * UnitWorld.TicksPerSecond,
              Cost: var stoneWallCost } && stoneWallCost == new Price(20, Stone: 3) &&
            EconomyRules.UpgradeTarget(BuildingKind.Wall) == BuildingKind.StoneWall &&
            EconomyRules.UpgradeTarget(BuildingKind.WoodGate) == BuildingKind.StoneGate &&
            EconomyRules.UpgradeTarget(BuildingKind.WoodWatchtower) == BuildingKind.StoneWatchtower,
            "Defensive upgrade targets, stone wall cost, health or construction time differ from the chosen rules");

        Check(EconomyRules.UpgradeTarget(BuildingKind.Tent) == BuildingKind.Cottage &&
            EconomyRules.UpgradeTarget(BuildingKind.Cottage) == BuildingKind.StoneHouse &&
            EconomyRules.UpgradeTarget(BuildingKind.Mill) == BuildingKind.AdvancedMill &&
            EconomyRules.UpgradeTarget(BuildingKind.Farm) == BuildingKind.AdvancedFarm &&
            EconomyRules.UpgradeTarget(BuildingKind.Quarry) == BuildingKind.AdvancedQuarry &&
            EconomyRules.UpgradeTarget(BuildingKind.Bank) == null,
            "The housing and extractor upgrade paths are incomplete");
        Check(EconomyRules.IsHousing(BuildingKind.Tent) && EconomyRules.IsHousing(BuildingKind.Cottage) &&
            EconomyRules.IsHousing(BuildingKind.StoneHouse) && !EconomyRules.IsHousing(BuildingKind.Farm),
            "Housing classification includes the wrong buildings");
        Check(ResourceCollection.FarmFoodPerCell(BuildingKind.Farm) == 2 &&
            ResourceCollection.FarmFoodPerCell(BuildingKind.AdvancedFarm) == 4 &&
            ResourceCollection.Slot(BuildingKind.Quarry) == ResourceCollection.Slot(BuildingKind.AdvancedQuarry) &&
            ResourceCollection.Bounds(BuildingKind.Quarry, new(60, 52)) ==
                ResourceCollection.Bounds(BuildingKind.AdvancedQuarry, new(60, 52)),
            "Advanced resource collection did not preserve the shared range and doubled farm yield");
        Check(EconomyRules.MarketPrice(1, Product.Oil, ProductionAction.Buy) == 800 &&
            EconomyRules.MarketPrice(1, Product.Oil, ProductionAction.Sell) == 40 &&
            EconomyRules.MarketPrice(2, Product.Oil, ProductionAction.Sell) == 56,
            "Oil trading did not use the eight-times wood price");

        Check(Research(Product.Cottages, BuildingKind.Workshop, 350) &&
            Research(Product.StoneHouses, BuildingKind.StoneWorkshop, 600) &&
            Research(Product.PowerPlants, BuildingKind.StoneWorkshop, 800) &&
            Research(Product.Foundries, BuildingKind.StoneWorkshop, 1000) &&
            Research(Product.AdvancedMills, BuildingKind.Foundry, 1400) &&
            Research(Product.AdvancedFarms, BuildingKind.Foundry, 1500) &&
            Research(Product.AdvancedQuarries, BuildingKind.Foundry, 1500) &&
            Research(Product.OilPlatforms, BuildingKind.Foundry, 1200) &&
            Research(Product.EngineeringCenters, BuildingKind.Foundry, 2000),
            "Industry research facilities or prices differ from the rules");

        Check(Training(Product.Flamer, UnitType.Flamer, 600, 24, 12, oil: 15, oilUpkeep: 1) &&
            Training(Product.RocketTrooper, UnitType.RocketTrooper, 600, 26, 16, iron: 10, oil: 20, oilUpkeep: 1) &&
            Training(Product.Mech, UnitType.Mech, 2000, 30, 40, iron: 40, oil: 40, oilUpkeep: 2) &&
            Training(Product.Mutant, UnitType.Mutant, 5000, 30, 80, iron: 20, food: 20, oil: 60, oilUpkeep: 5),
            "Heavy unit costs, oil upkeep or production times differ from the rules");
    }

    private static bool Research(Product product, BuildingKind facility, int gold) =>
        EconomyRules.Item(product) is { Facility: var actualFacility, Cost: var cost,
            Ticks: 50 * UnitWorld.TicksPerSecond, Unit: null } &&
        actualFacility == facility && cost.Gold == gold;

    private static bool Training(Product product, UnitType unit, int gold, int seconds, int upkeep,
        int iron = 0, int food = 2, int oil = 0, int oilUpkeep = 0) =>
        EconomyRules.Item(product) is { Facility: BuildingKind.EngineeringCenter, Cost: var cost,
            Ticks: var ticks, Unit: var actualUnit, Upkeep: var actualUpkeep, OilUpkeep: var actualOilUpkeep } &&
        actualUnit == unit && cost.Gold == gold && cost.Iron == iron && cost.Food == food &&
        ticks == seconds * UnitWorld.TicksPerSecond && actualUpkeep == upkeep &&
        cost.Oil == oil && actualOilUpkeep == oilUpkeep;

    private static void TestTrapResearchAndPlacement()
    {
        Check(EconomyRules.Building(BuildingKind.WoodenTrap) is
                { Definition.IsTrap: true, Definition.TrapDamage: 8, Definition.TrapSlowPercent: 30 } &&
            EconomyRules.Building(BuildingKind.IronTrap) is
                { Definition.IsTrap: true, Definition.TrapDamage: 16, Definition.TrapSlowPercent: 50 } &&
            BuildingDefinition.TrapInterval == 10,
            "Wood and iron trap combat values differ from the rules");
        Check(EconomyRules.Item(Product.WoodenTraps) is
                { Facility: BuildingKind.Workshop, Cost: { Gold: 300, Wood: 10 }, Ticks: 50 * UnitWorld.TicksPerSecond, Unit: null } &&
            EconomyRules.Item(Product.IronTraps) is
                { Facility: BuildingKind.Foundry, Cost: { Gold: 800, Iron: 10 }, Ticks: 50 * UnitWorld.TicksPerSecond, Unit: null } &&
            EconomyRules.Item(Product.IronTraps).Requires == Product.WoodenTraps &&
            EconomyRules.Item(Product.IronTraps).AlsoRequires == Product.Foundries &&
            EconomyRules.ResearchFlag(Product.WoodenTraps) == 1 << 24 &&
            EconomyRules.ResearchFlag(Product.IronTraps) == 1 << 25 &&
            EconomyRules.ProductsFor(BuildingKind.Workshop)[^1] == Product.WoodenTraps &&
            EconomyRules.ProductsFor(BuildingKind.Foundry)[^1] == Product.IronTraps,
            "Trap research cost, time, technology bits or menu order changed");

        var world = BuildingTestMap.CreateEconomy(EconomyMatch.WideGrid, out var map);
        world.SetFreeBuild(true);
        world.FillDeveloperStock();
        world.IndustryTestSetTech(1, Product.StoneWorkshops);
        world.IndustryTestSetTech(1, Product.Foundries);
        var workshop = BuildComplete(world, BuildingKind.Workshop, FindPlaceable(world, BuildingKind.Workshop));
        var foundry = BuildComplete(world, BuildingKind.Foundry, FindPlaceable(world, BuildingKind.Foundry));
        world.SetFreeBuild(false);
        var woodOrigin = new Vector2I(68, 46);
        var ironOrigin = woodOrigin + Vector2I.Right;
        Check(world.CheckPlacement(1, BuildingKind.WoodenTrap, woodOrigin) == CommandResult.Locked &&
            world.CheckPlacement(1, BuildingKind.IronTrap, ironOrigin) == CommandResult.Locked,
            "Trap placement was allowed before research");
        Check(world.CheckProduction(1, foundry.Id, ProductionAction.Queue, Product.IronTraps) == CommandResult.Locked,
            "Foundries technology alone unlocked iron traps without Wooden Traps research");

        var woodResearch = EconomyRules.Item(Product.WoodenTraps);
        Check(world.CheckProduction(1, workshop.Id, ProductionAction.Queue, Product.WoodenTraps) == CommandResult.Success,
            "Wooden trap research did not unlock in the Workshop");
        world.Enqueue(new ProductionCommand(1, ++_sequence, workshop.Id, ProductionAction.Queue, Product.WoodenTraps));
        world.Step();
        workshop.WorkTicks = woodResearch.Ticks - 1;
        world.Step();
        Check(world.Economy(1).Unlocked(Product.WoodenTraps) &&
            world.CheckProduction(1, foundry.Id, ProductionAction.Queue, Product.IronTraps) == CommandResult.Success,
            "Completing wooden trap research did not unlock iron trap research");
        world.Enqueue(new ProductionCommand(1, ++_sequence, foundry.Id, ProductionAction.Queue, Product.IronTraps));
        world.Step();
        foundry.WorkTicks = EconomyRules.Item(Product.IronTraps).Ticks - 1;
        world.Step();
        Check(world.Economy(1).Unlocked(Product.IronTraps), "Iron trap research did not complete");

        int version = map.Version, terrainVersion = map.TerrainVersion;
        var woodTrap = BuildComplete(world, BuildingKind.WoodenTrap, woodOrigin);
        Check(world.CheckPlacement(1, BuildingKind.IronTrap, woodOrigin) == CommandResult.Occupied &&
            world.CheckPlacement(1, BuildingKind.IronTrap, ironOrigin) == CommandResult.Success,
            "Traps must allow adjacent construction but reserve their own cell");
        var ironTrap = BuildComplete(world, BuildingKind.IronTrap, ironOrigin);
        Check(woodTrap.Complete && ironTrap.Complete && map.IsWalkable(woodOrigin) &&
            map.IsWalkable(woodOrigin, friendly: true) && map.IsWalkable(ironOrigin) &&
            map.IsWalkable(ironOrigin, friendly: true) && map.Version == version &&
            map.TerrainVersion == terrainVersion && woodTrap.Powered && ironTrap.Powered,
            "Trap construction changed navigation versions, lost power or blocked passage");
        int mask = world.Economy(1).TechMask;
        Check(EconomyRules.ValidResearch(mask) &&
            !EconomyRules.ValidResearch(mask & ~EconomyRules.ResearchFlag(Product.WoodenTraps)) &&
            !EconomyRules.ValidResearch(mask & ~EconomyRules.ResearchFlag(Product.Foundries)),
            "Snapshot accepted iron trap research without both prerequisites");
        var loaded = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out var restored, buildingTrial: true);
        Check(loaded.Economy(1).TechMask == mask && restored.TrapAt(woodOrigin) == woodTrap.Id &&
            restored.TrapAt(ironOrigin) == ironTrap.Id && restored.IsWalkable(ironOrigin),
            "Trap research, occupancy or passage changed on load");
    }

    private static void TestBankHousingRounding()
    {
        Check(EconomyRules.BankGoldPerHome(BuildingKind.Tent) == 2 &&
            EconomyRules.BankGoldPerHome(BuildingKind.Cottage) == 5 &&
            EconomyRules.BankGoldPerHome(BuildingKind.StoneHouse) == 12 &&
            EconomyRules.BankGoldPerHome(BuildingKind.Farm) == 0,
            "Bank tax bonus did not round separately for each home type");
    }

    private static void TestPowerPlantReservationAndState()
    {
        var world = new UnitWorld(new TestMap(), rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative: true, difficulty: HordeDifficulty.Trial);
        while (world.Tick < ReplayScenarios.BankComplete)
        {
            ReplayScenarios.BankOpening(world, world.Submit);
            world.Step();
        }
        world.IndustryTestSetTech(1, Product.PowerPlants);
        world.IndustryTestSetStock(new Price(1500, 50, 50, 50, Oil: 50));

        var plantOrigin = FindPlaceable(world, BuildingKind.PowerPlant);
        var sawmills = world.Buildings.Values.Where(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Sawmill).ToArray();
        foreach (var sawmill in sawmills) sawmill.Powered = false;
        Check(world.CheckPlacement(1, BuildingKind.PowerPlant, plantOrigin) == CommandResult.WoodShortage,
            "Stored wood must not replace a sustainable fuel supply");
        foreach (var sawmill in sawmills) sawmill.Powered = true;
        var before = world.Economy(1);
        var plant = BuildComplete(world, BuildingKind.PowerPlant, plantOrigin);
        var active = world.Economy(1);
        Check(active.Energy == before.Energy + EconomyRules.Building(BuildingKind.PowerPlant).Energy &&
            active.WoodUpkeep == EconomyRules.PowerPlantWood &&
            active.WoodRate == before.WoodRate - EconomyRules.PowerPlantWood,
            $"Operating power plant did not reserve ten wood and provide power: before={before}, after={active}");

        var mill = world.Buildings.Values.First(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Sawmill);
        Check(world.NetDelivery(mill).Wood == Math.Max(0,
                world.EffectiveHarvest(mill).Wood - EconomyRules.PowerPlantWood),
            "Power plant wood upkeep was not deducted from extraction deliveries");
        plant.Powered = false;
        var disconnected = world.Economy(1);
        Check(disconnected.Energy == before.Energy && disconnected.WoodUpkeep == EconomyRules.PowerPlantWood &&
            world.NetDelivery(mill).Wood == world.EffectiveHarvest(mill).Wood,
            "Disconnected power plant kept supplying power or consuming produced wood");
        plant.Powered = true;
        plant.Infected = true;
        Check(world.Economy(1).Energy == before.Energy &&
            world.NetDelivery(mill).Wood == world.EffectiveHarvest(mill).Wood,
            "Infected power plant kept supplying power or consuming produced wood");
    }

    private static void TestIndustryOperations()
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative: true, difficulty: HordeDifficulty.Trial);
        while (world.Tick < ReplayScenarios.Duration("industry"))
        {
            ReplayScenarios.IndustryOpening(world, world.Submit);
            world.Step();
        }
        Building First(BuildingKind kind) => world.Buildings.Values.First(b => b.OwnerId == 1 && b.Definition.Kind == kind);
        void Order(Building site, ProductionAction action, Product product = default)
        {
            var result = world.CheckProduction(1, site.Id, action, product);
            Check(result == CommandResult.Success, $"{site.Definition.Kind} {action} {product}: {result} {world.Economy(1)}");
            world.Enqueue(new ProductionCommand(1, ++_sequence, site.Id, action, product));
            world.Step();
        }

        var oil = First(BuildingKind.OilPlatform);
        var market = First(BuildingKind.Market);
        var center = First(BuildingKind.EngineeringCenter);
        world.IndustryTestSetStock(new Price(1000, Oil: 98));
        oil.HarvestTicks = EconomyRules.HarvestPeriod - 1;
        world.Step();
        Check(world.Economy(1) is { Oil: 100, Gold: 1056, OilRate: 9, OilUpkeep: 1 },
            $"Expected two oil stored and seven sold after fuel deduction: {world.Economy(1)}");
        Order(market, ProductionAction.Sell, Product.Oil);
        Check(world.Economy(1) is { Oil: 95, Gold: 1096 }, "Manual oil sale did not add 40 gold");
        Order(market, ProductionAction.Buy, Product.Oil);
        Check(world.Economy(1) is { Oil: 100, Gold: 296 }, "Manual oil purchase did not cost 800 gold");

        void Supply() => world.IndustryTestSetStock(new Price(4000, 100, 100, 100, Oil: 100));
        Supply();
        oil.Powered = false;
        Check(world.Economy(1).OilRate == -1 &&
            world.CheckProduction(1, center.Id, ProductionAction.Queue, Product.Flamer) == CommandResult.OilShortage,
            "Full oil stock bypassed the net oil requirement");
        oil.Powered = true;
        foreach (var (kind, tech) in new[] { (BuildingKind.Mill, Product.AdvancedMills),
            (BuildingKind.Farm, Product.AdvancedFarms), (BuildingKind.Quarry, Product.AdvancedQuarries) })
        {
            Supply();
            world.IndustryTestSetTech(1, tech);
            var site = First(kind);
            var next = EconomyRules.UpgradeTarget(kind).Value;
            var original = world.EffectiveHarvest(site);
            int version = map.Version, clock = site.HarvestTicks, energy = world.Economy(1).Energy;
            Order(site, ProductionAction.Upgrade);
            Check(site.Upgrading && site.Definition.Kind == kind && world.EffectiveHarvest(site) == original,
                $"{kind} stopped during upgrade");
            int ticks = site.UpgradeTicks;
            site.Powered = false;
            world.Step();
            Check(site.UpgradeTicks == ticks, $"{kind} upgrade progressed without power");
            site.Powered = true;
            site.UpgradeTicks = EconomyRules.Building(next).Definition.BuildTicks - 1;
            world.Step();
            Check(!site.Upgrading && site.Definition.Kind == next && map.Version == version &&
                world.Buildings[site.Id] == site, $"{kind} upgrade replaced the footprint or entity");
            if (kind == BuildingKind.Mill)
                Check(world.Economy(1).Energy == energy + 30, "Advanced mill did not provide 60 energy");
            else if (kind == BuildingKind.Farm)
                Check(site.Harvest.Food == world.HarvestAt(kind, site.Origin).Food * 2 && site.Harvest.Food > 0,
                    "Advanced farm did not double the harvest");
            else
                Check(site.HarvestTicks == (clock + 2) % EconomyRules.HarvestPeriod &&
                    site.Harvest == world.HarvestAt(next, site.Origin) && site.Harvest != world.HarvestAt(kind, site.Origin),
                    "Advanced quarry reset its clock or retained its old yield");
        }

        world.IndustryTestSetTech(1, Product.StoneHouses);
        Supply();
        BuildComplete(world, BuildingKind.StoneHouse, FindPlaceable(world, BuildingKind.StoneHouse));
        BuildComplete(world, BuildingKind.Cottage, FindPlaceable(world, BuildingKind.Cottage));
        Supply();
        BuildComplete(world, BuildingKind.Warehouse, FindPlaceable(world, BuildingKind.Warehouse));
        foreach (var tech in new[] { Product.Mutants, Product.Mechs, Product.RocketTroopers })
            world.IndustryTestSetTech(1, tech);
        foreach (var product in new[] { Product.Mutant, Product.Mech, Product.RocketTrooper, Product.Flamer })
        {
            world.IndustryTestSetStock(new Price(6000, 100, 100, 100, Oil: 100));
            Order(center, ProductionAction.Queue, product);
        }
        Check(world.Economy(1).OilRate == 0 && world.NetDelivery(oil).Oil == 9 &&
            world.CheckProduction(1, center.Id, ProductionAction.Queue, Product.Flamer) == CommandResult.OilShortage,
            "Queued fuel was consumed prematurely or did not block a fifth job");
        Order(center, ProductionAction.CancelLast);
        Check(world.Economy(1).OilRate == 1, "Cancelling training did not release the fuel reservation");
        oil.Powered = false;
        while (center.Jobs.Count > 0 && world.Tick < ReplayScenarios.Duration("industry") + 2000) world.Step();
        Check(center.Jobs.Count == 0 && world.Economy(1).OilRate == -9,
            "Loss of oil production stopped approved training or cleared active unit upkeep");
    }

    private static Vector2I FindPlaceable(UnitWorld world, BuildingKind kind)
    {
        for (int y = 0; y < TestMap.Size; y++)
        for (int x = 0; x < TestMap.Size; x++)
        {
            var origin = new Vector2I(x, y);
            if (world.CheckPlacement(1, kind, origin) == CommandResult.Success) return origin;
        }
        throw new Exception($"No legal location found for {kind}");
    }

    private static Building BuildComplete(UnitWorld world, BuildingKind kind, Vector2I origin)
    {
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, kind, origin));
        world.Step();
        var building = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Origin == origin &&
            b.Definition.Kind == kind);
        building.ProgressTicks = building.Definition.BuildTicks - 1;
        world.Step();
        Check(building.Complete, $"Fixture failed to complete {kind} at {origin}");
        return building;
    }

    private static void TestHousingUpgradeRefund()
    {
        var world = new UnitWorld(new TestMap(), rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative: true, difficulty: HordeDifficulty.Trial);
        while (world.Tick < ReplayScenarios.BankComplete)
        {
            ReplayScenarios.BankOpening(world, world.Submit);
            world.Step();
        }

        var tent = world.Buildings.Values.First(b => b.OwnerId == 1 &&
            b.Definition.Kind == BuildingKind.Tent && world.HasBankBonus(1, b.Origin) &&
            world.HasMarketBonus(1, b.Origin));
        world.IndustryTestSetTech(1, Product.Cottages);
        // Reserve only one upgrade in the preview, without actually charging for it.
        world.IndustryTestSetStock(new Price(90, 12));
        var homes = world.Buildings.Values.Where(b => b.OwnerId == 1 && b.Complete &&
            b.Definition.Kind == BuildingKind.Tent && world.HasMarketBonus(1, b.Origin))
            .Select(b => b.Id).Order().ToList();
        var first = homes[0];
        var beforePreview = world.Economy(1);
        Check(homes.Count > 1 &&
            world.FilterAffordableUpgrades(1, BuildingKind.Tent, homes, out var total) == CommandResult.Success &&
            homes.SequenceEqual([first]) && total == new Price(90, 12, Food: 3, Energy: 2) &&
            world.Economy(1) == beforePreview && !world.Buildings[first].Upgrading,
            "Batch upgrade preview exceeded the budget, ignored market savings or changed the world");
        foreach (int id in homes)
            world.Enqueue(new ProductionCommand(1, ++_sequence, id, ProductionAction.Upgrade));
        world.Step();
        var paid = world.Economy(1);
        Check(world.Buildings[first].Upgrading && paid.Gold == 0 && paid.Wood == 0 &&
            paid.Food == beforePreview.Food - 3 && paid.Energy == beforePreview.Energy - 2,
            "Batch upgrade reservation differed from its preview");
        world.Enqueue(new ProductionCommand(1, ++_sequence, first, ProductionAction.CancelUpgrade));
        world.Step();
        world.IndustryTestSetStock(new Price(1500, 50, 50, 50, Oil: 50));
        var cost = world.UpgradeCost(tent);
        Check(cost == new Price(90, 12, Food: 3, Energy: 2) &&
            world.CheckProduction(1, tent.Id, ProductionAction.Upgrade) == CommandResult.Success,
            $"Tent upgrade did not charge the positive cost difference: cost={cost}, status={world.Economy(1)}");

        var originalStock = world.Economy(1);
        world.Enqueue(new ProductionCommand(1, ++_sequence, tent.Id, ProductionAction.Upgrade));
        world.Step();
        var afterStart = world.Economy(1);
        Check(tent.Upgrading && tent.UpgradeTicks >= 0 && tent.Definition.Kind == BuildingKind.Tent &&
            afterStart.Gold == originalStock.Gold - cost.Gold && afterStart.Wood == originalStock.Wood - cost.Wood,
            "Starting a housing upgrade did not reserve its positive material difference");
        world.Enqueue(new ProductionCommand(1, ++_sequence, tent.Id, ProductionAction.CancelUpgrade));
        world.Step();
        Check(!tent.Upgrading && world.Economy(1).Gold == originalStock.Gold &&
            world.Economy(1).Wood == originalStock.Wood,
            "Cancelling a housing upgrade did not refund the exact positive difference");

        world.Enqueue(new ProductionCommand(1, ++_sequence, tent.Id, ProductionAction.Upgrade));
        world.Step();
        tent.UpgradeTicks = EconomyRules.Building(BuildingKind.Cottage).Definition.BuildTicks - 1;
        world.Step();
        Check(!tent.Upgrading && tent.Definition.Kind == BuildingKind.Cottage &&
            world.Economy(1).BankGoldBonus >= EconomyRules.BankGoldPerHome(BuildingKind.Cottage),
            "A completed housing upgrade did not replace the dwelling or update its bank tax");

        world.IndustryTestSetTech(1, Product.StoneHouses);
        var nextCost = world.UpgradeCost(tent);
        Check(nextCost == new Price(180, Stone: 10, Food: 7, Energy: 7) &&
            world.CheckProduction(1, tent.Id, ProductionAction.Upgrade) == CommandResult.Success,
            $"Cottage upgrade did not charge the positive stone-house difference: {nextCost}");
        world.Enqueue(new ProductionCommand(1, ++_sequence, tent.Id, ProductionAction.Upgrade));
        world.Step();
        tent.UpgradeTicks = EconomyRules.Building(BuildingKind.StoneHouse).Definition.BuildTicks - 1;
        world.Step();
        Check(tent.Definition.Kind == BuildingKind.StoneHouse &&
            world.Economy(1).BankGoldBonus >= EconomyRules.BankGoldPerHome(BuildingKind.StoneHouse),
            "A completed stone-house upgrade did not apply the per-home bank rounding");
    }

    private static void TestDefensiveUpgrades()
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative: true, difficulty: HordeDifficulty.Trial);
        void UpgradeAndComplete(BuildingKind source, BuildingKind target, Price expectedCost,
            GateDirection direction = default)
        {
            world.IndustryTestSetStock(new Price(1500, 50, 50));
            var origin = FindPlaceable(world, source);
            if (source == BuildingKind.WoodGate)
            {
                bool found = false;
                for (int y = 1; y < TestMap.Size && !found; y++)
                for (int x = 0; x < TestMap.Size && !found; x++)
                {
                    var candidate = new Vector2I(x, y);
                    if (world.CheckPlacement(1, source, candidate, direction) != CommandResult.Success) continue;
                    origin = candidate;
                    found = true;
                }
                Check(found, $"No legal {direction} gate upgrade location found");
            }
            world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, source, origin,
                Direction: direction));
            world.Step();
            var building = world.Buildings.Values.Single(candidate =>
                candidate.OwnerId == 1 && candidate.Origin == origin && candidate.Definition.Kind == source);
            building.ProgressTicks = building.Definition.BuildTicks - 1;
            world.Step();
            Check(building.Complete && building.Powered,
                $"Direct placement or grid exemption failed for {source}");

            var stock = world.Economy(1);
            Check(world.UpgradeCost(building) == expectedCost &&
                world.CheckProduction(1, building.Id, ProductionAction.Upgrade) == CommandResult.Success,
                $"Wrong {source} → {target} upgrade cost or eligibility: {world.UpgradeCost(building)}");
            world.Enqueue(new ProductionCommand(1, ++_sequence, building.Id, ProductionAction.Upgrade));
            world.Step();
            var reserved = world.Economy(1);
            Check(building.Upgrading && reserved.Gold == stock.Gold - expectedCost.Gold &&
                reserved.Wood == stock.Wood - expectedCost.Wood &&
                reserved.Stone == stock.Stone - expectedCost.Stone,
                $"Starting {source} → {target} did not reserve its positive material difference");

            world.Enqueue(new ProductionCommand(1, ++_sequence, building.Id, ProductionAction.CancelUpgrade));
            world.Step();
            var refunded = world.Economy(1);
            Check(!building.Upgrading && refunded.Gold == stock.Gold && refunded.Wood == stock.Wood &&
                refunded.Stone == stock.Stone,
                $"Canceling {source} → {target} did not return its reserved difference");

            world.Enqueue(new ProductionCommand(1, ++_sequence, building.Id, ProductionAction.Upgrade));
            world.Step();
            building.UpgradeTicks = EconomyRules.Building(target).Definition.BuildTicks - 1;
            world.Step();
            Check(building.Definition.Kind == target && !building.Upgrading,
                $"Completed upgrade did not replace {source} with {target}");
            if (source == BuildingKind.WoodGate)
                Check(building.Definition.Direction == direction && building.Definition.CellCount == 3 &&
                    Enumerable.Range(0, 3).All(index =>
                        map.BuildingAt(building.Definition.CellAt(origin, index)) == building.Id),
                    $"Gate upgrade did not preserve orientation and three occupied cells for {direction}");
        }

        UpgradeAndComplete(BuildingKind.Wall, BuildingKind.StoneWall, new Price(10, Stone: 3));
        UpgradeAndComplete(BuildingKind.WoodWatchtower, BuildingKind.StoneWatchtower,
            new Price(50, Stone: 10));
        foreach (var direction in Enum.GetValues<GateDirection>())
            UpgradeAndComplete(BuildingKind.WoodGate, BuildingKind.StoneGate, new Price(30, Stone: 9), direction);
    }

    private static void TestOilDepositAndWarehouseBonus()
    {
        var world = new UnitWorld(new TestMap(), rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative: true, difficulty: HordeDifficulty.Trial);
        while (world.Tick < ReplayScenarios.BankComplete)
        {
            ReplayScenarios.BankOpening(world, world.Submit);
            world.Step();
        }
        var deposit = new Vector2I(54, 51);
        foreach (var origin in TestMap.OilDeposits)
            Check(world.HarvestAt(BuildingKind.OilPlatform, origin).Oil == 10, $"Incomplete oil field at {origin}");
        Check(world.TerrainAt(deposit) == Terrain.Oil && world.HarvestAt(BuildingKind.OilPlatform, deposit) ==
                new Harvest(Oil: 10) &&
            world.HarvestAt(BuildingKind.OilPlatform, deposit + Vector2I.Right) == default,
            "Oil platforms must yield ten oil only when placed on the full 2x2 field");
        world.IndustryTestSetStock(new Price(1500, 50, 50, 50, Oil: 50));
        Vector2I warehouseOrigin = default;
        bool found = false;
        for (int y = 37; y <= 65 && !found; y++)
        for (int x = 40; x <= 68 && !found; x++)
        {
            var candidate = new Vector2I(x, y);
            if (world.CheckPlacement(1, BuildingKind.Warehouse, candidate) != CommandResult.Success) continue;
            warehouseOrigin = candidate;
            found = true;
        }
        Check(found, "No legal warehouse location found within range of the nearby oil patch");
        var warehouse = BuildComplete(world, BuildingKind.Warehouse, warehouseOrigin);
        Check(warehouse.Complete && world.Economy(1).Capacity == EconomyRules.Capacity + EconomyRules.WarehouseStorage &&
            world.HasWarehouseBonus(BuildingKind.OilPlatform, deposit) &&
            world.HarvestPreview(BuildingKind.OilPlatform, deposit) == new Harvest(Oil: 12),
            "A working warehouse did not expand capacity and add 20% to an oil platform's output");

        var foundryTech = EconomyRules.Item(Product.Foundries);
        Check(foundryTech.Facility == BuildingKind.StoneWorkshop && foundryTech.Cost.Gold == 1000 &&
            EconomyRules.Item(Product.OilPlatforms).Facility == BuildingKind.Foundry,
            "Oil production skipped the foundry technology chain");
    }

    private static void TestOilFieldSpacing()
    {
        var world = BuildingTestMap.Create(EconomyMatch.WideGrid, out var map);
        world.SetInstantProduction(false);
        var field = BuildingTestMap.OilSites[0];
        var edge = field + Vector2I.Left;
        void CheckPerimeter()
        {
            Check(world.CheckPlacement(1, BuildingKind.Wall, edge) == CommandResult.OilMargin &&
                world.CheckPlacement(1, BuildingKind.WoodWatchtower, field - Vector2I.One) == CommandResult.OilMargin &&
                world.CheckPlacement(1, BuildingKind.Tent, field - Vector2I.One * 2) == CommandResult.OilMargin &&
                world.CheckPlacement(1, BuildingKind.Tent, field + Vector2I.Left * 3) == CommandResult.Success,
                "Oil fields require one clear cell along edges and across corners");
            var gate = edge + Vector2I.Left;
            Check(world.CheckPlacement(1, BuildingKind.WoodGate, gate, GateDirection.AlongX) == CommandResult.OilMargin &&
                world.CheckPlacement(1, BuildingKind.WoodGate, gate, GateDirection.AlongY) == CommandResult.Success,
                "Only the rotated gate's actual footprint should count against the oil margin");
        }

        CheckPerimeter();
        Check(world.CheckPlacement(1, BuildingKind.Relay, field) == CommandResult.BadTerrain &&
            world.CheckPlacement(1, BuildingKind.Relay, edge) == CommandResult.Success,
            "A relay may border oil but cannot occupy it");
        BuildComplete(world, BuildingKind.OilPlatform, field);
        CheckPerimeter();
        Check(world.CheckPlacement(1, BuildingKind.Relay, edge) == CommandResult.Success,
            "A relay could not touch a completed oil platform");
        var other = BuildingTestMap.OilSites[1];
        BuildComplete(world, BuildingKind.Relay, other + Vector2I.Left);
        Check(world.CheckPlacement(1, BuildingKind.OilPlatform, other) == CommandResult.Success,
            "An existing relay blocked an oil platform");

        world.SetFreeBuild(false);
        var stock = world.Economy(1);
        CommandResult? result = null;
        world.BuildResolved += (_, value) => result = value;
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, BuildingKind.Wall, edge));
        world.Step();
        Check(result == CommandResult.OilMargin && world.Economy(1) == stock && map.BuildingAt(edge) == 0,
            "Rejected construction beside oil charged resources or reserved the cell");
    }
}

public sealed partial class UnitWorld
{
    internal void IndustryTestSetStock(Price stock, int playerId = 1) => _stock[playerId] = stock;
    internal void IndustryTestSetTech(int playerId, Product product) => _tech[playerId] |= EconomyRules.ResearchFlag(product);
}
