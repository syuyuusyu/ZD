using Godot;
using System;
using System.Linq;

internal static class WonderTests
{
    private static int _sequence = 8_000_000;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void RunAll()
    {
        TestRulesAndResearchMenu();
        TestResearchTransactions();
        TestCooperativeReservation();
        TestCompletedWonderEffectsAndSnapshot();
        TestAirshipConnection();
    }

    private static void TestRulesAndResearchMenu()
    {
        var rows = new[]
        {
            (Product.CrystalPalace, BuildingKind.CrystalPalace, BuildingKind.Workshop),
            (Product.ImmortalsAcademy, BuildingKind.ImmortalsAcademy, BuildingKind.StoneWorkshop),
            (Product.VictoryMemorial, BuildingKind.VictoryMemorial, BuildingKind.StoneWorkshop),
            (Product.SolarAirship, BuildingKind.SolarAirship, BuildingKind.Foundry),
            (Product.AtlasConverter, BuildingKind.AtlasConverter, BuildingKind.Foundry)
        };

        foreach (var (product, kind, facility) in rows)
        {
            var building = EconomyRules.Building(kind);
            var research = EconomyRules.Item(product);
            var researchCost = new Price(building.Cost.Gold, building.Cost.Wood, building.Cost.Stone,
                building.Cost.Iron, Oil: building.Cost.Oil);
            Check(EconomyRules.IsWonder(kind) && research.Facility == facility &&
                research.Unit == null && research.Ticks == 150 * UnitWorld.TicksPerSecond &&
                research.Cost == researchCost && EconomyRules.ProductsFor(facility).Contains(product),
                $"{kind} research facility, full resource cost, duration or menu registration is wrong");
            Check(building.Definition.BuildTicks == 90 * UnitWorld.TicksPerSecond,
                $"{kind} construction duration should be 90 seconds");
        }

        Check(EconomyRules.Item(Product.ObserverResearch) is
            { Facility: BuildingKind.Workshop, Ticks: var observerTicks, Cost: var observerCost } &&
            observerTicks == 120 * UnitWorld.TicksPerSecond && observerCost == new Price(7000, 100, 100, 150) &&
            EconomyRules.Item(Product.Observer).Ticks == 90 * UnitWorld.TicksPerSecond,
            "Observer must use its two-stage research and roof-installation timings and costs");

        Check(EconomyRules.Building(BuildingKind.SolarAirship) is
            { Definition.Size: 4, Definition.MaxHealth: 3000, Energy: 800 } &&
            EconomyRules.AirshipRadius == 40 &&
            EconomyRules.Building(BuildingKind.CrystalPalace) is
            { Food: 800, Population: 60 } &&
            EconomyRules.Building(BuildingKind.VictoryMemorial).Definition.MaxHealth == 10000 &&
            EconomyRules.VictoryRadius == 24,
            "Wonder footprint, energy, food, population or service ranges differ from the agreed design");
    }

    private static void TestResearchTransactions()
    {
        var world = new UnitWorld(new TestMap(), rules: EconomyMatch.WideGrid);
        world.StartDeveloperTrial();
        world.SetFreeBuild(true);
        world.SetInstantProduction(true);
        var workshop = BuildComplete(world, BuildingKind.Workshop, FindPlaceable(world, BuildingKind.Workshop));
        var stoneWorkshop = BuildComplete(world, BuildingKind.StoneWorkshop,
            FindPlaceable(world, BuildingKind.StoneWorkshop));
        var foundry = BuildComplete(world, BuildingKind.Foundry, FindPlaceable(world, BuildingKind.Foundry));
        for (int i = 0; i < 3; i++)
            BuildComplete(world, BuildingKind.Warehouse, FindPlaceable(world, BuildingKind.Warehouse));
        Check(world.Economy(1).Capacity == 200, "Research fixture must hold the largest material refund");
        // Prefund the operating capacity, not the research or construction payments.
        for (int i = 0; i < 25; i++)
            BuildComplete(world, BuildingKind.StoneHouse, FindPlaceable(world, BuildingKind.StoneHouse));
        for (int i = 0; i < 4; i++)
            BuildComplete(world, BuildingKind.PowerPlant, FindPlaceable(world, BuildingKind.PowerPlant));
        BuildComplete(world, BuildingKind.OilPlatform, FindPlaceable(world, BuildingKind.OilPlatform));
        world.SetInstantProduction(false);
        world.SetFreeBuild(false);
        world.IndustryTestSetTech(1, Product.StoneWorkshops);
        world.IndustryTestSetTech(1, Product.Foundries);

        var researchRows = new[]
        {
            (Product.ObserverResearch, workshop),
            (Product.CrystalPalace, workshop),
            (Product.ImmortalsAcademy, stoneWorkshop),
            (Product.VictoryMemorial, stoneWorkshop),
            (Product.SolarAirship, foundry),
            (Product.AtlasConverter, foundry)
        };
        foreach (var (product, facility) in researchRows)
        {
            var item = EconomyRules.Item(product);
            Check(item.Facility == facility.Definition.Kind &&
                !world.Economy(1).Unlocked(product), $"{product} was initially available at the wrong technology stage");

            var wonder = EconomyRules.WonderFor(product);
            var origin = Vector2I.Zero;
            if (wonder.HasValue)
            {
                world.SetFreeBuild(true);
                origin = FindPlaceable(world, wonder.Value);
                world.SetFreeBuild(false);
                Check(world.CheckPlacement(1, wonder.Value, origin) == CommandResult.Locked,
                    $"{product} could be placed before research");
            }
            world.IndustryTestSetStock(item.Cost);
            Check(world.CheckProduction(1, facility.Id, ProductionAction.Queue, product) == CommandResult.Success,
                $"Could not queue paid {product} research after its facility prerequisites");
            world.Enqueue(new ProductionCommand(1, ++_sequence, facility.Id, ProductionAction.Queue, product));
            world.Step();
            Check(facility.Jobs.SequenceEqual([product]) && world.Economy(1) is
                { Gold: 0, Wood: 0, Stone: 0, Iron: 0, Oil: 0 },
                $"{product} did not charge its full research cost");
            world.Enqueue(new ProductionCommand(1, ++_sequence, facility.Id, ProductionAction.CancelLast));
            world.Step();
            Check(facility.Jobs.Count == 0 && world.Economy(1).Gold == item.Cost.Gold &&
                world.Economy(1).Wood == item.Cost.Wood && world.Economy(1).Stone == item.Cost.Stone &&
                world.Economy(1).Iron == item.Cost.Iron && world.Economy(1).Oil == item.Cost.Oil,
                $"Canceling {product} research did not refund all materials");

            world.Enqueue(new ProductionCommand(1, ++_sequence, facility.Id, ProductionAction.Queue, product));
            world.Step();
            facility.WorkTicks = item.Ticks - 1;
            world.Step();
            Check(facility.Jobs.Count == 0 && world.Economy(1).Unlocked(product),
                $"{product} research did not unlock at its full completion time");
            if (wonder is not BuildingKind kind) continue;
            Check(world.CheckPlacement(1, kind, origin) == CommandResult.InsufficientResources,
                $"{kind} did not require another payment after research");
            world.IndustryTestSetStock(item.Cost);
            var available = world.Economy(1);
            Check(world.CheckPlacement(1, kind, origin) == CommandResult.Success,
                $"{kind} payment rejected: {world.CheckPlacement(1, kind, origin)}");
            world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, kind, origin));
            world.Step();
            var site = world.Buildings.Values.Single(b => b.Definition.Kind == kind);
            var cost = EconomyRules.Building(kind).Cost;
            var charged = world.Economy(1);
            Check(!site.Complete && charged is { Gold: 0, Wood: 0, Stone: 0, Iron: 0, Oil: 0 } &&
                charged.Workers == available.Workers - cost.Workers && charged.Energy == available.Energy - cost.Energy &&
                HasDuplicatePlacement(world, kind), $"{kind} did not charge or reserve the construction site");
            world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Cancel, BuildingId: site.Id));
            world.Step();
            Check(world.Economy(1) == available && world.CheckPlacement(1, kind, origin) == CommandResult.Success,
                $"{kind} cancellation changed research, refund or team availability");
        }
    }

    private static void TestCooperativeReservation()
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative: true);
        const BuildingKind palace = BuildingKind.CrystalPalace;
        for (int player = 1; player <= 2; player++)
        {
            foreach (var kind in new[] { BuildingKind.Tent, BuildingKind.Tent, BuildingKind.Tent, BuildingKind.Workshop })
            {
                world.IndustryTestSetStock(EconomyRules.Building(kind).Cost, player);
                var cell = FindPlaceable(world, kind, player);
                world.Enqueue(new BuildCommand(player, ++_sequence, BuildAction.Place, kind, cell));
                world.Step();
                var site = world.Buildings.Values.Single(b => b.Origin == cell);
                site.ProgressTicks = site.Definition.BuildTicks - 1;
                world.Step();
            }
            world.IndustryTestSetTech(player, Product.CrystalPalace);
            world.IndustryTestSetStock(EconomyRules.Building(palace).Cost, player);
        }
        var host = FindPlaceable(world, palace);
        var guest = FindPlaceable(world, palace, 2, host.X + EconomyRules.Building(palace).Definition.Size + 1);
        var balance = world.Economy(2);
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, palace, host));
        world.Enqueue(new BuildCommand(2, ++_sequence, BuildAction.Place, palace, guest));
        world.Step();
        var claimed = world.Buildings.Values.Single(b => b.Definition.Kind == palace);
        Check(claimed.OwnerId == 1 && world.Economy(1).Gold == 0 && world.Economy(2) == balance,
            "Concurrent wonder orders must only charge the first player");
        Check(world.CheckPlacement(2, palace, guest) == CommandResult.Duplicate,
            "A legal second site should be denied only by the team's reservation");
        var replica = ObserverTests.SnapshotCopy(world, map);
        Check(replica.CheckPlacement(2, palace, guest) == CommandResult.Duplicate,
            "Snapshot lost the team's construction reservation");
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Cancel, BuildingId: claimed.Id));
        world.Step();
        Check(world.CheckPlacement(2, palace, guest) == CommandResult.Success,
            "Canceling a wonder must release the team slot for the other player");
    }

    private static void TestCompletedWonderEffectsAndSnapshot()
    {
        var world = BuildingTestMap.Create(EconomyMatch.WideGrid, out _);
        var before = world.Economy(1);
        var built = new System.Collections.Generic.Dictionary<BuildingKind, Building>();
        foreach (var kind in new[]
        {
            BuildingKind.CrystalPalace, BuildingKind.ImmortalsAcademy, BuildingKind.VictoryMemorial,
            BuildingKind.SolarAirship, BuildingKind.AtlasConverter
        })
        {
            var origin = FindPlaceable(world, kind);
            var wonder = BuildComplete(world, kind, origin);
            built.Add(kind, wonder);
            Check(HasDuplicatePlacement(world, kind),
                $"A second {kind} was allowed after the team slot was claimed");
        }

        Check(world.Economy(1).Food == before.Food + 800 &&
            world.Economy(1).Population == before.Population + 60,
            "Crystal Palace did not provide food and population capacity");

        Check(world.Units.Values.Where(u => u.OwnerId == 1 && !u.IsZombie)
            .Where(u => u.Definition.VeteranThreshold > 0).All(u => u.Veteran),
            "Immortals Academy did not promote the existing squad on completion");

        var airship = built[BuildingKind.SolarAirship];
        Check(world.Economy(1).Energy == before.Energy + 600 &&
            world.Rules.PowerGrid.Covers(BuildingKind.SolarAirship, airship.Origin, airship.Origin + new Vector2I(41, 0)) &&
            !world.Rules.PowerGrid.Covers(BuildingKind.SolarAirship, airship.Origin, airship.Origin + new Vector2I(42, 0)),
            "Solar Airship did not provide 800 power and 40-cell grid coverage");

        var victory = built[BuildingKind.VictoryMemorial];
        var tent = BuildComplete(world, BuildingKind.Tent, FindNearbyPlaceable(world, BuildingKind.Tent,
            victory.Origin + Vector2I.One));
        Check(world.VictoryCoverage(1, victory.Origin).Tents == 1 &&
            UnitWorld.VictoryCoversHome(victory.Origin, tent) &&
            world.Economy(1).VictoryGoldBonus > 0,
            "Victory Memorial did not cover nearby operating housing and add a tax bonus");

        BuildComplete(world, BuildingKind.Bank, FindNearbyPlaceable(world, BuildingKind.Bank, tent.Origin));
        var taxes = world.Economy(1);
        Check(taxes.BankGoldBonus == 2 && taxes.VictoryGoldBonus == 2,
            "Bank and monument should independently increase the same tent's base tax");
        var barracks = BuildComplete(world, BuildingKind.Barracks, FindPlaceable(world, BuildingKind.Barracks));
        int lastId = world.Units.Keys.Max();
        world.Enqueue(new ProductionCommand(1, ++_sequence, barracks.Id, ProductionAction.Queue, Product.Ranger));
        world.Step();
        Check(world.Units.Values.Any(u => u.Id > lastId && u.Veteran), "Academy did not promote a new ranger");

        var atlas = built[BuildingKind.AtlasConverter];
        world.IndustryTestSetStock(new Price(0, 20, 20, 9));
        atlas.HarvestTicks = EconomyRules.HarvestPeriod - 1;
        world.Step();
        Check(atlas.HarvestTicks == EconomyRules.HarvestPeriod - 1 &&
            world.Economy(1) is { Oil: 0, Wood: 20, Stone: 20, Iron: 9 }, "Atlas consumed an incomplete batch");
        world.IndustryTestSetStock(new Price(0, 20, 20, 10));
        atlas.HarvestTicks = EconomyRules.HarvestPeriod - 1;
        world.Step();
        Check(world.Economy(1).Oil == EconomyRules.AtlasOil - EconomyRules.VictoryOilUpkeep &&
            world.Economy(1).Wood == 0 && world.Economy(1).Stone == 0 && world.Economy(1).Iron == 0,
            "Atlas Converter did not atomically consume feedstock and deliver its oil batch");

        var copy = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out _, buildingTrial: true);
        foreach (var (kind, source) in built)
            Check(copy.Buildings.Values.Any(b => b.OwnerId == 1 && b.Definition.Kind == kind &&
                    b.Origin == source.Origin && b.Complete),
                $"Completed {kind} did not survive snapshot restore");
        Check(copy.Economy(1).Energy == world.Economy(1).Energy &&
            copy.Economy(1).Population == world.Economy(1).Population &&
            copy.Economy(1).VictoryGoldBonus == world.Economy(1).VictoryGoldBonus,
            "Wonder-derived economy was not reconstructed from the snapshot");
    }

    private static void TestAirshipConnection()
    {
        var world = BuildingTestMap.CreateEconomy(UnitRules.Default.WithPowerGrid(new(12, 8)), out _);
        world.SetFreeBuild(true);
        world.SetInstantProduction(true);
        var relay = BuildComplete(world, BuildingKind.Relay, new(70, 73));
        var ship = BuildComplete(world, BuildingKind.SolarAirship, new(68, 76));
        var edge = new Vector2I(70, 117);
        Check(ship.Powered && world.IsPowered(edge) && !world.IsPowered(edge + Vector2I.Down),
            "Airship coverage failed at the 40-cell boundary");
        world.RemoveBuilding(relay);
        Check(!ship.Powered && !world.IsPowered(edge) && world.Economy(1).Energy == 30,
            "Airship powered itself after disconnection");
        BuildComplete(world, BuildingKind.Relay, relay.Origin);
        Check(ship.Powered && world.IsPowered(edge), "Airship did not reconnect");
    }

    private static bool HasDuplicatePlacement(UnitWorld world, BuildingKind kind)
    {
        for (int y = 0; y < TestMap.Size; y++)
        for (int x = 0; x < TestMap.Size; x++)
            if (world.CheckPlacement(1, kind, new Vector2I(x, y)) == CommandResult.Duplicate) return true;
        return false;
    }

    private static Vector2I FindPlaceable(UnitWorld world, BuildingKind kind, int player = 1, int startX = 0)
    {
        for (int y = 0; y < TestMap.Size; y++)
        for (int x = startX; x < TestMap.Size; x++)
        {
            var origin = new Vector2I(x, y);
            if (world.CheckPlacement(player, kind, origin) == CommandResult.Success) return origin;
        }
        throw new Exception($"No legal location found for {kind}");
    }

    private static Vector2I FindNearbyPlaceable(UnitWorld world, BuildingKind kind, Vector2I near)
    {
        for (int radius = 1; radius <= 8; radius++)
        for (int y = near.Y - radius; y <= near.Y + radius; y++)
        for (int x = near.X - radius; x <= near.X + radius; x++)
        {
            var origin = new Vector2I(x, y);
            if (world.CheckPlacement(1, kind, origin) == CommandResult.Success) return origin;
        }
        throw new Exception($"No nearby legal location found for {kind}");
    }

    private static Building BuildComplete(UnitWorld world, BuildingKind kind, Vector2I origin)
    {
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, kind, origin));
        world.Step();
        var building = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Origin == origin &&
            b.Definition.Kind == kind);
        Check(building.Complete, $"Fixture failed to complete {kind} at {origin}");
        return building;
    }
}
