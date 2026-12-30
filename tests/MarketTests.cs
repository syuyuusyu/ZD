using Godot;
using System;
using System.Linq;
using System.IO;

internal static class MarketTests
{
    private static int _sequence = 2_000_000;

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    public static void RunAll()
    {
        TestRulesPricesAndBounds();
        TestMarketTradingAndBenefits();
    }

    private static void TestRulesPricesAndBounds()
    {
        var rule = EconomyRules.Building(BuildingKind.Market);
        Check(EconomyRules.MarketMargin == 12 && EconomyRules.MarketLimit == 3 &&
            EconomyRules.TradeSize == 5 && rule.Definition.Size == 3 &&
            rule.Definition.BuildTicks == 40 * UnitWorld.TicksPerSecond &&
            rule.Cost == new Price(400, 30, 40, Workers: 8, Energy: 8) &&
            rule.GoldChange == -30 && rule.Definition.MaxHealth == 500 && rule.Defense == 125,
            "Market rules differ from ZXRules.dat");
        Check(EconomyRules.Item(Product.Markets) is { Facility: BuildingKind.Workshop, Ticks: 50 * UnitWorld.TicksPerSecond } tech &&
            tech.Cost == new Price(450) && tech.Requires == null,
            "Market technology does not match the workshop research entry");

        Check(EconomyRules.MarketPrice(0, Product.Wood, ProductionAction.Buy) == 0 &&
            EconomyRules.MarketPrice(4, Product.Wood, ProductionAction.Sell) == 0 &&
            EconomyRules.MarketPrice(1, Product.Farms, ProductionAction.Buy) == 0 &&
            EconomyRules.MarketPrice(1, Product.Wood, ProductionAction.Queue) == 0,
            "Market quoted an invalid resource, action, or market count");
        Check(EconomyRules.MarketPrice(1, Product.Wood, ProductionAction.Buy) == 100 &&
            EconomyRules.MarketPrice(1, Product.Wood, ProductionAction.Sell) == 5 &&
            EconomyRules.MarketPrice(2, Product.Wood, ProductionAction.Buy) == 95 &&
            EconomyRules.MarketPrice(2, Product.Wood, ProductionAction.Sell) == 7 &&
            EconomyRules.MarketPrice(3, Product.Wood, ProductionAction.Buy) == 90 &&
            EconomyRules.MarketPrice(3, Product.Wood, ProductionAction.Sell) == 9,
            "Wood prices do not follow the three-market schedule");
        foreach (int count in new[] { 1, 2, 3 })
        {
            int buy = EconomyRules.MarketPrice(count, Product.Wood, ProductionAction.Buy);
            int sell = EconomyRules.MarketPrice(count, Product.Wood, ProductionAction.Sell);
            Check(EconomyRules.MarketPrice(count, Product.Stone, ProductionAction.Buy) == buy * 2 &&
                EconomyRules.MarketPrice(count, Product.Iron, ProductionAction.Buy) == buy * 4 &&
                EconomyRules.MarketPrice(count, Product.Stone, ProductionAction.Sell) == sell * 2 &&
                EconomyRules.MarketPrice(count, Product.Iron, ProductionAction.Sell) == sell * 4,
                "Stone and iron trade prices did not use their ZXRules resource factors");
        }

        var bounds = UnitWorld.MarketBounds(new(50, 50));
        Check(bounds.Position == new Vector2I(38, 38) && bounds.Size == new Vector2I(27, 27) &&
            UnitWorld.MarketBounds(Vector2I.Zero) == new Rect2I(0, 0, 15, 15),
            "Market's centered square range is incorrect");
    }

    private static void TestMarketTradingAndBenefits()
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative: true, difficulty: HordeDifficulty.Trial);
        Vector2I firstSite = new(84, 54);
        Check(world.CheckPlacement(1, BuildingKind.Market, firstSite) == CommandResult.Locked,
            "Building a market without research was allowed");
        while (world.Tick < ReplayScenarios.MarketStart)
        {
            ReplayScenarios.MarketOpening(world, world.Submit);
            world.Step();
        }
        var workshop = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Workshop);
        Check(world.Economy(1).Unlocked(Product.Markets), "Market research did not finish");
        workshop.Powered = false;
        Check(world.CheckPlacement(1, BuildingKind.Market, firstSite) == CommandResult.NeedWorkshop,
            "A disconnected workshop enabled a new market");
        workshop.Powered = true;
        world.Enqueue(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Tent, new(85, 51)));
        Check(world.CheckPlacement(1, BuildingKind.Market, firstSite) == CommandResult.Success,
            $"A valid, researched first market was rejected: {world.CheckPlacement(1, BuildingKind.Market, firstSite)}");
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, BuildingKind.Market, firstSite));
        world.Step();
        var market = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Market);
        Check(world.Economy(1).MarketCount == 1 && world.Economy(1).ActiveMarkets == 0 &&
            world.Economy(1).MarketPopulationRequired == 400,
            "A market construction site was counted as active");
        Advance(world, market.Definition.BuildTicks - market.ProgressTicks);
        var one = world.Economy(1);
        var two = world.Economy(2);
        Check(one.MarketCount == 1 && one.ActiveMarkets == 1 && two.MarketCount == 0 && two.ActiveMarkets == 0,
            "Market count or market activity leaked between player accounts");
        Check(one.MarketFoodSaved == 20 && two.MarketFoodSaved == 1 &&
            world.HasMarketBonus(1, new(85, 51)) && world.HasMarketBonus(2, new(85, 51)),
            "An operating market did not reduce both players' nearby tent consumption");

        Check(world.CheckProduction(2, market.Id, ProductionAction.Buy, Product.Wood) == CommandResult.Forbidden &&
            world.CheckProduction(1, market.Id, ProductionAction.Queue, Product.Wood) == CommandResult.Invalid,
            "Market trade bypassed ownership or accepted a research queue command");
        int initialWood = one.Wood, initialGold = one.Gold;
        Check(initialWood + EconomyRules.TradeSize <= one.Capacity &&
            world.CheckProduction(1, market.Id, ProductionAction.Buy, Product.Wood) == CommandResult.Success,
            "Market could not buy five wood into available capacity");
        world.Enqueue(new ProductionCommand(1, ++_sequence, market.Id, ProductionAction.Buy, Product.Wood));
        world.Step();
        one = world.Economy(1);
        Check(one.Wood == initialWood + EconomyRules.TradeSize &&
            one.Gold == initialGold - EconomyRules.MarketPrice(1, Product.Wood, ProductionAction.Buy),
            "Buying five wood did not debit and credit the quoted amounts");
        int boughtGold = one.Gold;
        world.Enqueue(new ProductionCommand(1, ++_sequence, market.Id, ProductionAction.Sell, Product.Wood));
        world.Step();
        one = world.Economy(1);
        Check(one.Wood == initialWood &&
            one.Gold == boughtGold + EconomyRules.MarketPrice(1, Product.Wood, ProductionAction.Sell),
            "Selling five wood did not debit and credit the quoted amounts");

        world.MarketTestSetStock(new(one.GoldCap, one.Capacity));
        Check(world.CheckProduction(1, market.Id, ProductionAction.Buy, Product.Wood) == CommandResult.StorageFull &&
            world.CheckProduction(1, market.Id, ProductionAction.Sell, Product.Wood) == CommandResult.StorageFull,
            "A trade exceeded the resource or gold storage limit");
        world.MarketTestSetStock(new(one.Gold));
        Check(world.CheckProduction(1, market.Id, ProductionAction.Sell, Product.Wood) == CommandResult.InsufficientResources,
            "Market sold resources that were not in stock");
        world.MarketTestSetStock(new(100, 45));
        var purchase = new ProductionCommand(1, ++_sequence, market.Id, ProductionAction.Buy, Product.Wood);
        world.Enqueue(purchase);
        world.Enqueue(purchase);
        world.Enqueue(new ProductionCommand(1, ++_sequence, market.Id, ProductionAction.Buy, Product.Stone));
        world.Step();
        Check(world.Economy(1) is { Gold: 0, Wood: 50, Stone: 0 },
            "Trades were not validated against the remaining stock in command order");

        var mill = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Sawmill);
        Check(mill.Harvest.Wood > 1, "The market opening did not create an operating sawmill");
        world.MarketTestSetStock(new(one.Gold, one.Capacity - 1));
        mill.HarvestTicks = EconomyRules.HarvestPeriod - 1;
        int beforeOverflowGold = world.Economy(1).Gold;
        int overflow = mill.Harvest.Wood - 1;
        world.Step();
        Check(world.Economy(1).Wood == one.Capacity &&
            world.Economy(1).Gold == beforeOverflowGold + overflow,
            "A market failed to sell only the newly delivered wood that exceeded storage");

        market.Powered = false;
        Check(world.Economy(1).ActiveMarkets == 0 && world.Economy(1).MarketCount == 1 &&
            !world.HasMarketBonus(1, new(85, 51)) &&
            world.CheckProduction(1, market.Id, ProductionAction.Buy, Product.Wood) == CommandResult.NoCoverage,
            "A disconnected market retained its active effects or accepted trading");
        market.Powered = true;
        market.Infected = true;
        Check(world.Economy(1).ActiveMarkets == 0 && world.Economy(1).MarketCount == 1 &&
            world.Economy(1).MarketFoodSaved == 0 &&
            world.CheckProduction(1, market.Id, ProductionAction.Sell, Product.Wood) == CommandResult.Infected,
            "An infected market retained its food or trading effects");
        world.Enqueue(new ProductionCommand(1, ++_sequence, market.Id, ProductionAction.Disinfect));
        world.Step();
        Check(!market.Infected && world.Economy(1).ActiveMarkets == 1 && world.Economy(2).MarketFoodSaved == 1,
            "Disinfection did not restore the shared market benefit");
        TestAdditionalMarkets(world, map, mill);
    }

    private static void TestAdditionalMarkets(UnitWorld world, TestMap map, Building mill)
    {
        Vector2I second = new(90, 39), third = new(122, 53);
        Check(world.CheckPlacement(1, BuildingKind.Market, new(90, 40)) == CommandResult.BuildingMargin &&
            world.CheckPlacement(1, BuildingKind.Market, second) == CommandResult.NeedPopulation,
            "Market spacing or second market threshold failed");

        void Complete(BuildingKind kind, Vector2I pos)
        {
            world.MarketTestSetStock(new(2000, 50, 50));
            var result = world.CheckPlacement(1, kind, pos);
            Check(result == CommandResult.Success, $"Could not build {kind} at {pos}: {result}");
            world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, kind, pos));
            Advance(world, EconomyRules.Building(kind).Definition.BuildTicks);
        }
        // Use real population and energy from completed buildings, with no population override.
        for (int x = 3; x <= 27; x += 6) Complete(BuildingKind.Mill, new(x, 119));
        void Grow(int target)
        {
            for (int y = 2; y < 115 && world.Economy(1).Population < target; y += 6)
            for (int x = 2; x < 68 && world.Economy(1).Population < target; x += 6)
            {
                world.MarketTestSetStock(new(2000, 50, 50));
                if (world.CheckPlacement(1, BuildingKind.Farm, new(x, y)) == CommandResult.Success)
                    Complete(BuildingKind.Farm, new(x, y));
            }
            Check(world.Economy(1).Population >= target, $"Population failed to reach {target}");
        }
        Grow(400);
        Complete(BuildingKind.Market, second);
        Check(world.Economy(1).ActiveMarkets == 2 && world.Economy(2).MarketFoodSaved == 1 &&
            world.CheckPlacement(1, BuildingKind.Market, third) == CommandResult.NeedPopulation,
            "Overlapping markets stacked savings or bypassed the third threshold");

        // Nine excess wood yield 12.6 gold. The 0.6 must survive a snapshot.
        world.MarketTestSetStock(new(500, 49));
        mill.HarvestTicks = EconomyRules.HarvestPeriod - 1;
        world.Step();
        Check(world.Economy(1).Gold == 512, "Two-market partial batch was not valued in fifths of gold");
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        map.WriteTerrain(writer, null);
        world.WriteSnapshot(writer);
        buffer.Position = 0;
        using var reader = new BinaryReader(buffer);
        var replicaMap = new TestMap();
        var replica = new UnitWorld(replicaMap, rules: EconomyMatch.WideGrid);
        Check(replicaMap.ReadTerrain(reader, out bool full) && full, "Missing market snapshot terrain");
        replica.ReadSnapshot(reader);
        foreach (var sim in new[] { world, replica })
        {
            sim.MarketTestSetStock(new(512, 49));
            sim.Buildings[mill.Id].HarvestTicks = EconomyRules.HarvestPeriod - 1;
            sim.Step();
            Check(sim.Economy(1).Gold == 525, "Fractional sale proceeds diverged after snapshot");
        }
        Grow(600);
        Complete(BuildingKind.Market, third);
        Check(world.Economy(1).ActiveMarkets == 3 &&
            world.CheckPlacement(1, BuildingKind.Market, new(119, 3)) == CommandResult.MarketLimit,
            "The three-market limit was not enforced");
        world.MarketTestSetStock(new(500, 65));
        mill.HarvestTicks = EconomyRules.HarvestPeriod - 1;
        world.Step();
        Check(world.Economy(1).Gold == 518 && world.Economy(1).Wood == 65,
            "The market sold stored surplus or mispriced the new delivery");
    }

    private static void Advance(UnitWorld world, int ticks)
    {
        for (int i = 0; i < ticks; i++) world.Step();
    }
}

// Test fixture for precise stock boundaries and funding large population thresholds.
public sealed partial class UnitWorld
{
    internal void MarketTestSetStock(Price stock) => _stock[1] = stock;
}
