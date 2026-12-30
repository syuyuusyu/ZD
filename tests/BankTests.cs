using Godot;
using System;
using System.Linq;

internal static class BankTests
{
    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    public static void RunAll()
    {
        TestRulesAndBounds();
        TestFirstBank();
    }

    private static void TestRulesAndBounds()
    {
        var stone = EconomyRules.Building(BuildingKind.StoneWorkshop);
        var bank = EconomyRules.Building(BuildingKind.Bank);
        Check(stone.Definition.Size == 4 && stone.Definition.MaxHealth == 1000 &&
            stone.Defense == 250 && stone.Definition.BuildTicks == 60 * UnitWorld.TicksPerSecond &&
            stone.Cost == new Price(1000, 40, 40, Workers: 20, Energy: 20) &&
            stone.GoldChange == -40,
            "Stone workshop differs from ZXRules.dat");
        Check(bank.Definition.Size == EconomyRules.BankSize && bank.Definition.MaxHealth == 1000 &&
            bank.Defense == 250 && bank.Definition.BuildTicks == 40 * UnitWorld.TicksPerSecond &&
            bank.Cost == new Price(1000, 50, 50, Workers: 12, Energy: 20) &&
            bank.GoldChange == 0,
            "Bank differs from ZXRules.dat");
        Check(EconomyRules.Item(Product.StoneWorkshops) is { Facility: BuildingKind.Workshop, Cost.Gold: 500,
                Ticks: 50 * UnitWorld.TicksPerSecond } &&
            EconomyRules.Item(Product.Banks) is { Facility: BuildingKind.StoneWorkshop, Cost.Gold: 800,
                Ticks: 50 * UnitWorld.TicksPerSecond },
            "Stone workshop and bank research costs or facilities are wrong");
        Check(EconomyRules.BankMargin == 12 && EconomyRules.BankLimit == 3 &&
            EconomyRules.PopulationPerBank == 400 && EconomyRules.BankBonusPercent == 30,
            "Bank spacing, limit, population, or income bonus is wrong");

        var bounds = UnitWorld.BankBounds(new(50, 50));
        Check(bounds.Position == new Vector2I(38, 38) && bounds.Size == new Vector2I(27, 27) &&
            UnitWorld.BankBounds(Vector2I.Zero) == new Rect2I(0, 0, 15, 15),
            "Bank's centered square coverage bounds are incorrect");
    }

    private static void TestFirstBank()
    {
        var world = new UnitWorld(new TestMap(), rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative: true, difficulty: HordeDifficulty.Trial);
        Check(world.CheckPlacement(1, BuildingKind.Bank, new(84, 62)) == CommandResult.Locked &&
            world.CheckPlacement(1, BuildingKind.StoneWorkshop, new(98, 79)) == CommandResult.Locked,
            "A player could skip the research chain");
        while (world.Tick < ReplayScenarios.BankStart)
        {
            ReplayScenarios.BankOpening(world, world.Submit);
            world.Step();
        }

        var before = world.Economy(1);
        var bankOrigin = new Vector2I(84, 62);
        var preview = world.BankCoverage(1, bankOrigin, onlyNew: true);
        Check(before.Population >= EconomyRules.PopulationPerBank &&
            before.Unlocked(Product.Banks) &&
            world.Buildings.Values.Any(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.StoneWorkshop &&
                b.Complete && b.Powered && !b.Infected),
            "The bank opening did not finish its research, population, and stone-workshop requirements");
        var initialPlacement = world.CheckPlacement(1, BuildingKind.Bank, bankOrigin);
        Check(before.BankCount == 0 && before.BankPopulationRequired == EconomyRules.PopulationPerBank &&
            preview is { Tents: 20, Gold: 40 } && initialPlacement == CommandResult.Success,
            $"The first bank was not available at 400 population: status={before}, placement={initialPlacement}, preview={preview}");

        var stone = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.StoneWorkshop);
        var wood = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Workshop);
        Check(world.CheckPlacement(1, BuildingKind.StoneWorkshop, new(3, 119)) == CommandResult.Limit &&
            world.CheckProduction(1, wood.Id, ProductionAction.Queue, Product.Banks) == CommandResult.Invalid &&
            world.CheckProduction(1, stone.Id, ProductionAction.Queue, Product.Banks) == CommandResult.Duplicate,
            "Wrong research facility, repeated research or duplicate stone workshop");
        stone.Powered = false;
        Check(world.CheckPlacement(1, BuildingKind.Bank, bankOrigin) == CommandResult.NeedStoneWorkshop,
            "Unpowered stone workshop enabled construction");
        stone.Powered = true;
        ReplayScenarios.BankOpening(world, world.Submit);
        world.Step();
        var bank = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Bank);
        Check(world.Economy(1).BankCount == 1 && world.Economy(1).ActiveBanks == 0 &&
            world.Economy(1).BankPopulationRequired == 800 &&
            !world.HasBankBonus(1, new(90, 54)),
            "An unfinished bank granted income or skipped the second population requirement");
        while (world.Tick < ReplayScenarios.BankComplete)
        {
            ReplayScenarios.BankOpening(world, world.Submit);
            world.Step();
        }

        var p1 = world.Economy(1);
        var p2 = world.Economy(2);
        var firstCoverage = world.BankCoverage(1, bank.Origin, onlyNew: false);
        Check(bank.Complete && p1.BankCount == 1 && p1.ActiveBanks == 1 &&
            p1.BankGoldBonus == firstCoverage.Gold && p1.GoldRate >= p1.BankGoldBonus &&
            firstCoverage.Tents == 20 && firstCoverage.Gold == 40 &&
            world.BankCoverage(2, bank.Origin, onlyNew: false) is { Tents: 1, Gold: 2 } &&
            world.HasBankBonus(1, new(90, 54)) && world.HasBankBonus(2, new(85, 51)) &&
            p2.BankGoldBonus == 2,
            $"A working bank did not raise both players' tent income by two gold per covered tent: P1={p1}, P2={p2}, coverage={firstCoverage}/{world.BankCoverage(2, bank.Origin, onlyNew: false)}");
        Check(world.BankCoverage(1, bank.Origin, onlyNew: true) is { Tents: 0, Gold: 0 } &&
            firstCoverage == preview,
            "The bank's incremental preview was not consumed by its realized coverage");

        var marginSite = new Vector2I(77, 48);
        var legalSite = new Vector2I(77, 47);
        var marginResult = world.CheckPlacement(1, BuildingKind.Bank, marginSite);
        var legalResult = world.CheckPlacement(1, BuildingKind.Bank, legalSite);
        Check(marginResult == CommandResult.BuildingMargin && legalResult == CommandResult.NeedBankPopulation,
            $"Bank spacing or the 800-population threshold was bypassed: P1={p1}, marginSite={marginResult}, legalSite={legalResult}");

        bank.Powered = false;
        Check(world.Economy(1).ActiveBanks == 0 && world.Economy(1).BankGoldBonus == 0 &&
            !world.HasBankBonus(1, new(90, 54)) &&
            world.CheckPlacement(1, BuildingKind.Bank, legalSite) != CommandResult.Success,
            "A disconnected bank kept its income bonus or enabled another bank");
        bank.Powered = true;
        bank.Infected = true;
        Check(world.Economy(1).BankCount == 1 && world.Economy(1).ActiveBanks == 0 &&
            world.Economy(1).BankGoldBonus == 0 &&
            world.CheckPlacement(1, BuildingKind.Bank, legalSite) != CommandResult.Success,
            "An infected bank kept its income bonus or enabled another bank");

        int sequence = 20000;
        world.Enqueue(new ProductionCommand(1, ++sequence, bank.Id, ProductionAction.Disinfect));
        world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Demolish, BuildingId: stone.Id));
        world.Step();
        Check(!bank.Infected && world.Economy(2).BankGoldBonus == 2 && world.Buildings.ContainsKey(stone.Id),
            "Bank did not recover, or a completed stone workshop was demolished");
        var tent = world.Buildings.Values.Single(b => b.OwnerId == 2 && b.Definition.Kind == BuildingKind.Tent);
        tent.Powered = false;
        Check(world.Economy(2).BankGoldBonus == 0 && world.BankCoverage(2, bankOrigin, false).Tents == 0,
            "Unpowered dwelling kept producing bonus taxes");
        tent.Powered = true;
        Check(world.HasBankBonus(1, new(98, 76)) && !world.HasBankBonus(1, new(99, 76)),
            "Bank coverage did not include the exact corner or leaked to the next cell");

        // Accelerate expansion only after the complete first-bank opening. Each placement
        // must still pass all population, collection, staffing, spacing and power checks.
        void Add(BuildingKind kind, Vector2I cell)
        {
            world.MarketTestSetStock(new(2000, 50, 50));
            var result = world.CheckPlacement(1, kind, cell);
            Check(result == CommandResult.Success, $"Failed to place {kind} at {cell}: {result}");
            world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, kind, cell));
            world.Step();
            var site = world.Buildings.Values.Single(b => b.Origin == cell);
            site.ProgressTicks = site.Definition.BuildTicks - 1;
            world.Step();
        }
        void Grow(int target)
        {
            for (int y = 2; y < 110 && world.Economy(1).Population < target; y += 6)
            for (int x = 2; x < 68 && world.Economy(1).Population < target; x += 6)
            {
                world.MarketTestSetStock(new(2000, 50, 50));
                if (world.CheckPlacement(1, BuildingKind.Farm, new(x, y)) == CommandResult.Success)
                    Add(BuildingKind.Farm, new(x, y));
            }
            Check(world.Economy(1).Population >= target, $"Could not grow to {target}: {world.Economy(1)}");
        }
        for (int x = 3; x <= 111 && world.Economy(1).Energy < 330; x += 6)
        {
            world.MarketTestSetStock(new(2000, 50, 50));
            if (world.CheckPlacement(1, BuildingKind.Mill, new(x, 119)) == CommandResult.Success)
                Add(BuildingKind.Mill, new(x, 119));
        }
        Grow(800);
        Check(world.BankCoverage(1, legalSite, false).Tents > 0 && world.BankCoverage(1, legalSite, true).Tents == 0,
            "Preview counted tents already covered by the first bank");
        Add(BuildingKind.Bank, legalSite);
        Check(world.Economy(1) is { ActiveBanks: 2, BankGoldBonus: 40, BankPopulationRequired: 1200 } &&
            world.Economy(2).BankGoldBonus == 2 &&
            world.CheckPlacement(1, BuildingKind.Bank, new(119, 3)) == CommandResult.NeedBankPopulation,
            "Two banks stacked, or skipped the third population requirement");
        Grow(1200);
        Add(BuildingKind.Bank, new(119, 3));
        Check(world.Economy(1).ActiveBanks == 3 &&
            world.CheckPlacement(1, BuildingKind.Bank, new(122, 53)) == CommandResult.BankLimit,
            "Bank cap was not enforced");
        bank.Powered = false;
        Check(world.Economy(1).BankGoldBonus == world.BankCoverage(1, legalSite, false).Gold &&
            world.Economy(2).BankGoldBonus == 2, "Remaining bank lost its shared coverage");
    }
}
