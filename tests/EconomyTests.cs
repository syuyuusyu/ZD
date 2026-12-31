using Godot;
using System;
using System.IO;
using System.Linq;

public partial class EconomyTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override void _Ready()
    {
        try
        {
            TestOpeningAccountsAndPermissions();
            TestWorkerAndFoodLimits();
            TestEnergyLimit();
            TestSameStepDeductionAndRefunds();
            TestPausedRefunds();
            TestPausedDemolition();
            TestFixedProductionAndSnapshotResume();
            TestOpeningPace(OpeningDefense.Stay);
            TestOpeningPace(OpeningDefense.Deploy);
            TestOpeningPace(OpeningDefense.Reinforce);
            TestDefaultGridTraining();
            TestProductionQueueAndSnapshotResume();
            TestInfectionPausesAndDisinfectsQueue();
            ResourceTests.RunAll();
            WarehouseTests.RunAll();
            MarketTests.RunAll();
            BankTests.RunAll();
            IndustryTests.RunAll();
            GD.Print("ZD_ECONOMY_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_ECONOMY_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static UnitWorld Start(bool cooperative = false)
    {
        var world = new UnitWorld(new TestMap(), rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative);
        return world;
    }

    private static void Advance(UnitWorld world, int ticks)
    {
        for (int i = 0; i < ticks; i++) world.Step();
    }

    private static void TestOpeningAccountsAndPermissions()
    {
        var world = Start(cooperative: true);
        var one = world.Economy(1);
        var two = world.Economy(2);
        Check(world.EconomyEnabled && one.Gold == 100 && two.Gold == 100 &&
            one.Wood == 20 && two.Wood == 20 && one.Stone == 0 && two.Stone == 0 &&
            one.Iron == 0 && two.Iron == 0, "Cooperative opening accounts");
        Check(world.Buildings.Values.Count(b => b.Definition.Kind == BuildingKind.Headquarters) == 2 &&
            world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Headquarters).Origin == new Vector2I(68, 60) &&
            world.Buildings.Values.Single(b => b.OwnerId == 2 && b.Definition.Kind == BuildingKind.Headquarters).Origin == new Vector2I(60, 60),
            "Opening headquarters ownership or locations");
        Check(world.Units.Values.Count(u => !u.IsZombie && u.OwnerId == 1 && u.Definition.Type == UnitType.Ranger) == 4 &&
            world.Units.Values.Count(u => !u.IsZombie && u.OwnerId == 2 && u.Definition.Type == UnitType.Ranger) == 4 &&
            world.Units.Values.Count(u => !u.IsZombie && u.Definition.Type == UnitType.Soldier) == 2,
            "Opening defenders");
        var hq = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Headquarters);
        Check(world.CheckProduction(2, hq.Id, ProductionAction.Queue, Product.Ranger) == CommandResult.Forbidden &&
            world.CheckProduction(1, hq.Id, ProductionAction.Queue, Product.Ranger) == CommandResult.Invalid,
            "Production permission or wrong facility validation");

        Check(one.Workers == 5 && one.Food == 19 && one.Energy == 30 && one.Population == 10 &&
            one.GoldRate == 193, "Opening workforce, upkeep, or HQ yield");
    }

    private static void TestPausedRefunds()
    {
        var world = Start();
        // A lost warehouse can leave paid resources above the current capacity.
        world.IndustryTestSetStock(new Price(EconomyRules.GoldCap + 100, EconomyRules.Capacity + 10));
        var before = world.Economy(1);
        var orders = new UnitOrders(world, null, 1);
        orders.SetPaused(true);
        orders.Place(BuildingKind.Wall, new(90, 54));
        orders.Place(BuildingKind.Wall, new(91, 54));
        var walls = world.Buildings.Values.Where(b => b.Definition.IsWall).OrderBy(b => b.Id).ToArray();
        Check(walls.Length == 2 && world.Economy(1).Wood < before.Wood, "Missing paid wall reservations");
        orders.Manage(BuildAction.Cancel, walls[0].Id);
        orders.Manage(BuildAction.Cancel, walls[0].Id);
        orders.Manage(BuildAction.Cancel, walls[1].Id);
        Check(world.Tick == 0 && world.Economy(1) == before && world.Buildings.Count == 1,
            "Canceling both sites in the same pause lost over-cap stock");
        orders.Place(BuildingKind.Wall, new(90, 54));
        var old = world.Buildings.Values.Single(b => b.Definition.IsWall);
        var paid = world.Economy(1);
        orders.SetPaused(false);
        orders.SetPaused(true);
        orders.Manage(BuildAction.Cancel, old.Id);
        Check(world.Economy(1).Wood == paid.Wood && world.Economy(1).Gold == paid.Gold,
            "A subsequent pause bypassed the ordinary refund limit");
    }

    private static void TestPausedDemolition()
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy();
        world.EnableFog();
        var orders = new UnitOrders(world, null, 1);
        var origin = new Vector2I(90, 54);
        orders.Place(BuildingKind.Tent, origin);
        Advance(world, EconomyRules.Building(BuildingKind.Tent).Definition.BuildTicks);
        var tent = world.Buildings[map.BuildingAt(origin)];
        Check(tent.Complete && world.Fog.IsVisible(origin), "Missing completed outpost");
        int tick = world.Tick;
        var before = world.Economy(1);
        var guard = world.Units.Values.First(u => u.CanControl(1));
        orders.SetPaused(true);
        orders.SelectMembers([guard.Id]);
        orders.Hold();
        orders.Manage(BuildAction.Demolish, tent.Id);
        Check(!world.Buildings.ContainsKey(tent.Id) && map.BuildingAt(origin) == 0 &&
            world.Tick == tick && !guard.Holding && !world.Fog.IsVisible(origin) &&
            world.Economy(1).Gold == before.Gold + 15 && world.Economy(1).Workers == before.Workers - 2,
            "Paused demolition did not immediately release the site, sight and half-price refund");
        orders.Manage(BuildAction.Demolish, tent.Id);
        orders.Manage(BuildAction.Demolish, world.BaseId);
        orders.Place(BuildingKind.Tent, origin);
        int rebuilt = map.BuildingAt(origin);
        Check(rebuilt != 0 && rebuilt != tent.Id && world.Buildings[rebuilt].ProgressTicks == 0 &&
            world.Buildings.ContainsKey(world.BaseId) && world.Economy(1).Gold == before.Gold - 15 &&
            world.Tick == tick && !guard.Holding, "Paused rebuilding repeated a refund or executed a unit order");
        orders.SetPaused(false);
        world.Step();
        Check(guard.Holding && world.Buildings[rebuilt].ProgressTicks == 1,
            "Resuming after demolition lost an order or advanced the replacement twice");
    }

    private static void TestSameStepDeductionAndRefunds()
    {
        var world = Start();
        var results = new System.Collections.Generic.List<CommandResult>();
        world.Resolved += (_, result) => results.Add(result);
        var place = new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tent, new Vector2I(90, 54));
        world.Enqueue(place);
        world.Enqueue(place);
        world.Step();
        Check(results.SequenceEqual(new[] { CommandResult.Success, CommandResult.Duplicate }) &&
            world.Buildings.Values.Count(b => b.Definition.Kind == BuildingKind.Tent) == 1 &&
            world.Economy(1).Gold == 70, "Repeated same-step build charged or placed more than once");

        var tent = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Tent);
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Cancel, BuildingId: tent.Id));
        world.Step();
        Check(!world.Buildings.ContainsKey(tent.Id) && world.Economy(1).Gold == 100 && world.Economy(1).Food == 19,
            "Canceling a work site did not refund its full price");

        world.Enqueue(new BuildCommand(1, 3, BuildAction.Place, BuildingKind.Tent, new Vector2I(90, 54)));
        world.Step();
        tent = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Tent);
        Advance(world, EconomyRules.Building(BuildingKind.Tent).Definition.BuildTicks - tent.ProgressTicks);
        Check(tent.Complete && world.Economy(1).Workers == 7 && world.Economy(1).GoldRate == 201,
            "Tent completion did not add workforce and periodic income");
        int beforeDemolish = world.Economy(1).Gold;
        world.Enqueue(new BuildCommand(1, 4, BuildAction.Demolish, BuildingId: tent.Id));
        world.Step();
        Check(!world.Buildings.ContainsKey(tent.Id) && world.Economy(1).Gold == beforeDemolish + 15,
            "Completed building demolition did not return half its gold cost");
    }

    private static void TestWorkerAndFoodLimits()
    {
        var foodWorld = Start();
        Advance(foodWorld, EconomyRules.Period);
        var foodResults = new System.Collections.Generic.List<CommandResult>();
        foodWorld.Resolved += (_, result) => foodResults.Add(result);
        Vector2I[] sites = [new(90, 54), new(93, 54), new(96, 54), new(99, 54), new(102, 54)];
        for (int i = 0; i < sites.Length; i++)
            foodWorld.Enqueue(new BuildCommand(1, i + 1, BuildAction.Place, BuildingKind.Tent, sites[i]));
        foodWorld.Step();
        Check(foodResults.Take(4).All(r => r == CommandResult.Success) && foodResults.Last() == CommandResult.NoFood &&
            foodWorld.Buildings.Values.Count(b => b.Definition.Kind == BuildingKind.Tent) == 4,
            "Tent placement did not enforce remaining food capacity");

        var workerWorld = Start();
        Advance(workerWorld, 3 * EconomyRules.Period);
        var workerResults = new System.Collections.Generic.List<CommandResult>();
        workerWorld.Resolved += (_, result) => workerResults.Add(result);
        workerWorld.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Sawmill, new Vector2I(90, 70)));
        workerWorld.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Sawmill, new Vector2I(12, 70)));
        workerWorld.Step();
        Check(workerResults.SequenceEqual(new[] { CommandResult.Success, CommandResult.NoWorkers }) &&
            workerWorld.Buildings.Values.Count(b => b.Definition.Kind == BuildingKind.Sawmill) == 1 &&
            workerWorld.Economy(1).Gold == 379,
            "Construction did not reject a second facility that exceeds available workers");
    }

    private static void TestEnergyLimit()
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy();
        Advance(world, 10 * EconomyRules.Period);
        Check(world.Economy(1).Gold == EconomyRules.GoldCap, "Energy-limit setup did not reach the gold cap");
        var hunterSites = new System.Collections.Generic.List<Vector2I>();
        // Centers spaced eight cells apart have disjoint hunting areas.
        for (int y = 4; y < TestMap.Size - 4 && hunterSites.Count < 31; y += 8)
        for (int x = 4; x < TestMap.Size - 4; x += 8)
            if (world.CheckPlacement(1, BuildingKind.Hunter, new(x, y)) == CommandResult.Success)
                hunterSites.Add(new(x, y));
        Check(hunterSites.Count >= 31, "Not enough distinct hunting areas for the energy limit test");
        Vector2I Site(int index) => hunterSites[index];
        int sequence = 0;
        void BuildHunters(int count)
        {
            for (int i = 0; i < count; i++)
                world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, BuildingKind.Hunter, Site(sequence - 1)));
            world.Step();
        }

        BuildHunters(20);
        Advance(world, EconomyRules.Period);
        BuildHunters(6);
        Advance(world, EconomyRules.Period);
        BuildHunters(2);
        Advance(world, 3 * EconomyRules.Period);
        BuildHunters(2);
        Advance(world, EconomyRules.Period);
        var status = world.Economy(1);
        var blockedSite = new Vector2I(80, 104);
        Check(status.Energy == 0 && status.Gold >= EconomyRules.Building(BuildingKind.Hunter).Cost.Gold &&
            world.CheckPlacement(1, BuildingKind.Hunter, blockedSite) == CommandResult.NoEnergy,
            $"Hunter energy setup expected NoEnergy, got {status}");
        var results = new System.Collections.Generic.List<CommandResult>();
        world.Resolved += (_, result) => results.Add(result);
        world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, BuildingKind.Hunter, blockedSite));
        world.Step();
        Check(results.SequenceEqual(new[] { CommandResult.NoEnergy }) && map.BuildingAt(blockedSite) == 0,
            "NoEnergy was not reported or changed building occupancy");
    }

    private static void TestFixedProductionAndSnapshotResume()
    {
        var sourceMap = new TestMap();
        var source = new UnitWorld(sourceMap, rules: EconomyMatch.WideGrid);
        source.StartEconomy();
        Advance(source, EconomyRules.Period - 1);
        Check(source.Economy(1).Gold == 100 && source.Tick == EconomyRules.Period - 1,
            "Economy paid before the first global period");

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        sourceMap.WriteTerrain(writer, null);
        source.WriteSnapshot(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var replicaMap = new TestMap();
        var replica = new UnitWorld(replicaMap, rules: EconomyMatch.WideGrid);
        Check(replicaMap.ReadTerrain(reader, out bool full) && full, "Missing economy snapshot terrain");
        replica.ReadSnapshot(reader);
        Check(replica.EconomyEnabled && replica.Tick == source.Tick && replica.Economy(1) == source.Economy(1),
            "Snapshot did not restore economy state and global period phase");
        source.Step();
        replica.Step();
        Check(source.Economy(1).Gold == 293 && replica.Economy(1) == source.Economy(1),
            "First fixed-period HQ production or snapshot continuation diverged");
        Advance(source, 3 * EconomyRules.Period);
        Advance(replica, 3 * EconomyRules.Period);
        Check(source.Economy(1) == replica.Economy(1) && source.Economy(1).Gold == 872,
            "Repeated global-period production or restored continuation diverged");
    }

    private enum OpeningDefense { Stay, Deploy, Reinforce }

    // Follow the documented solo opening. Order each next step as soon as the
    // previous delivery is available, without touching stock, tech or timers.
    private static void TestOpeningPace(OpeningDefense defense)
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        world.StartEconomy();
        EconomyMatch.Watch(world);
        int seq = 0;
        void Build(BuildingKind kind, int x, int y) =>
            world.Enqueue(new BuildCommand(1, ++seq, BuildAction.Place, kind, new(x, y)));
        int Until(Func<bool> done, string milestone)
        {
            int limit = world.Tick + 6 * EconomyRules.Period;
            while (!done() && world.Tick < limit && !world.MatchFinished) world.Step();
            Check(done(), $"Opening stalled at {milestone}, tick {world.Tick}: {world.Economy(1)}");
            return world.Tick;
        }

        Check(!world.DeveloperEnabled && world.Rules.PowerGrid == new PowerGridRules(12, 8),
            "Opening must use the default single-player economy");
        foreach (int x in new[] { 61, 63, 65 }) Build(BuildingKind.Tent, x, 61);
        Advance(world, 2 * EconomyRules.Period);
        Build(BuildingKind.Sawmill, 59, 57);
        Build(BuildingKind.Hunter, 65, 58);
        int firstWood = Until(() => world.Economy(1).Wood > EconomyRules.Initial.Wood, "first wood");
        Check(world.Economy(1).Wood == 26, "First delivery should add six wood");
        int quarryOrder = Until(() => world.Economy(1).Wood >= 30, "quarry materials");
        Build(BuildingKind.Quarry, 63, 55);
        foreach (int x in new[] { 61, 63, 65 }) Build(BuildingKind.Tent, x, 63);
        int firstOre = Until(() => world.Economy(1).Stone > 0, "first ore");
        Check(world.Economy(1) is { Stone: 4, Iron: 3 }, "First mixed ore delivery changed");
        int barracksOrder = Until(() => world.Economy(1).Stone >= 20, "barracks materials");
        var site = new Vector2I(70, 70);
        Build(BuildingKind.Barracks, site.X, site.Y);
        int trainingOrder = Until(() => world.Buildings.TryGetValue(map.BuildingAt(site), out var b) &&
            b.Complete, "barracks");
        int barracksId = map.BuildingAt(site);
        world.Enqueue(new ProductionCommand(1, ++seq, barracksId, ProductionAction.Queue, Product.Ranger));
        int recruit = Until(() => world.Units.Count == 6, "first recruit");
        Check(world.Units.Values.Count(u => u.Definition.Type == UnitType.Ranger) == 5 &&
            world.Economy(1).Workers == 0 &&
            world.CheckProduction(1, barracksId, ProductionAction.Queue, Product.Ranger) == CommandResult.NoWorkers,
            "First ranger did not use the last available worker");
        var milestones = (firstWood, quarryOrder, firstOre, barracksOrder, trainingOrder, recruit);
        Check(milestones == (2320, 2920, 4040, 6440, 7240, 7600), $"Opening milestone ticks changed: {milestones}");
        if (defense == OpeningDefense.Stay)
            GD.Print($"ZD_OPENING_PACE wood={firstWood} quarryOrder={quarryOrder} ore={firstOre} " +
                $"barracksOrder={barracksOrder} trainingOrder={trainingOrder} recruit={recruit}");

        if (defense == OpeningDefense.Reinforce)
        {
            Build(BuildingKind.Hunter, 74, 61);
            Build(BuildingKind.Hunter, 74, 71);
            Build(BuildingKind.Hunter, 61, 69);
            for (int x = 64; x <= 68; x++) Build(BuildingKind.Wall, x, 57);
            Advance(world, EconomyRules.Building(BuildingKind.Hunter).Definition.BuildTicks);
            Build(BuildingKind.Tent, 62, 58);
            Build(BuildingKind.Tent, 65, 71);
            Build(BuildingKind.Tent, 67, 71);
            Advance(world, EconomyRules.Building(BuildingKind.Tent).Definition.BuildTicks);
            for (int i = 0; i < 6; i++)
            {
                world.Enqueue(new ProductionCommand(1, ++seq, barracksId, ProductionAction.Queue, Product.Soldier));
                Advance(world, EconomyRules.Item(Product.Soldier).Ticks);
            }
            Check(world.Units.Count == 12, "Barracks failed to deliver six more soldiers");
        }
        if (defense != OpeningDefense.Stay)
        {
            int[] guards = world.Units.Keys.Order().ToArray();
            world.Enqueue(new MoveCommand(1, ++seq, guards, new(67.5f, 58.5f), Kind: UnitOrderKind.ForceMove));
            if (defense == OpeningDefense.Reinforce) Advance(world, 10 * UnitWorld.TicksPerSecond);
        }
        Check(world.Phase == DefensePhase.Preparing && world.Wave == 1 && world.TotalSpawned == 0,
            "Economy opening started an automatic wave");
        world.RequestWave();
        world.Step();
        int started = world.Tick;
        Check(world.Phase == DefensePhase.Fighting && world.Wave == 1 && world.TotalSpawned == 50,
            "Manual first wave did not start on the next tick");

        // Report the early-wave losses without requiring future balance changes to preserve them.
        Until(() => world.Phase != DefensePhase.Fighting, "wave one resolution");
        GD.Print($"ZD_OPENING_WAVE defense={defense} start={started} phase={world.Phase} tick={world.Tick} " +
            $"hq={world.BaseHealth} guards={world.Units.Count - world.ZombieCount} remaining={world.AssaultCount}");
        if (defense == OpeningDefense.Reinforce)
            Check(world.Wave == 2 && world.Phase == DefensePhase.Preparing && world.BaseHealth > 0,
                "The reinforced default-grid opening no longer holds wave one");
    }

    private static void TestDefaultGridTraining()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        world.StartEconomy();
        EconomyMatch.Watch(world);
        int seq = 0;
        void Build(BuildingKind kind, int x, int y) =>
            world.Enqueue(new BuildCommand(1, ++seq, BuildAction.Place, kind, new(x, y)));
        void Wait(int periods) => Advance(world, periods * EconomyRules.Period);

        // Use the single-player starting deposits and pay for a barracks outside HQ range.
        foreach (int x in new[] { 61, 63, 65 }) Build(BuildingKind.Tent, x, 61);
        Wait(2);
        Build(BuildingKind.Sawmill, 59, 57);
        Build(BuildingKind.Hunter, 65, 58);
        Wait(3);
        Build(BuildingKind.Quarry, 63, 55);
        // A second contiguous row must fit even beside the middle tent of the first.
        foreach (int x in new[] { 61, 63, 65 }) Build(BuildingKind.Tent, x, 63);
        Wait(6);
        Check(world.CheckPlacement(1, BuildingKind.Barracks, new(69, 76)) == CommandResult.NoCoverage,
            "Remote barracks did not require a relay");
        Build(BuildingKind.Relay, 70, 73);
        Wait(1);
        Build(BuildingKind.Barracks, 69, 76);
        Wait(2);
        var barracks = world.Buildings[map.BuildingAt(new(69, 76))];
        world.Enqueue(new BuildCommand(1, ++seq, BuildAction.Demolish, BuildingId: map.BuildingAt(new(63, 55))));
        world.Enqueue(new ProductionCommand(1, ++seq, barracks.Id, ProductionAction.Queue, Product.Ranger));
        Advance(world, 50);
        world.Enqueue(new BuildCommand(1, ++seq, BuildAction.Demolish, BuildingId: map.BuildingAt(new(70, 73))));
        Wait(1);
        Check(!barracks.Powered && barracks.WorkTicks == 50 && barracks.Jobs.Count == 1 &&
            world.CheckProduction(1, barracks.Id, ProductionAction.Queue, Product.Ranger) == CommandResult.NoCoverage &&
            world.CheckProduction(1, barracks.Id, ProductionAction.CancelLast) == CommandResult.Success,
            "Disconnected barracks advanced work, accepted a new order or blocked cancellation");
        Build(BuildingKind.Relay, 70, 73);
        Advance(world, EconomyRules.Building(BuildingKind.Relay).Definition.BuildTicks);
        Check(barracks.Powered && barracks.WorkTicks == 51, "Relay completion did not resume training");
        Advance(world, EconomyRules.Item(Product.Ranger).Ticks - 51);
        Check(world.Units.Count == 6 && barracks.Jobs.Count == 0, "Reconnected barracks did not deliver the recruit");
    }

    private static void TestProductionQueueAndSnapshotResume()
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative: true);
        void RequireSuccess(IWorldCommand command, CommandResult result)
        {
            if (result != CommandResult.Success)
                throw new Exception($"Economy opening command failed at tick {world.Tick}: {command} => {result}");
        }
        world.Resolved += RequireSuccess;
        // The same legal two-seat expansion script also serves the TCP economy test.
        for (int i = 0; i < 12 * EconomyRules.Period; i++)
        {
            EconomyMatch.Issue(world, 1, world.Submit);
            EconomyMatch.Issue(world, 2, world.Submit);
            world.Step();
        }
        world.Resolved -= RequireSuccess;
        var barracks = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Barracks);
        Check(world.CheckPlacement(2, BuildingKind.Wall, barracks.Origin + Vector2I.Up) == CommandResult.NotEnoughAccess,
            "A teammate could block a mandatory barracks exit with a wall");
        Check(barracks.Complete && world.CheckProduction(1, barracks.Id, ProductionAction.Queue, Product.Ranger) == CommandResult.Success,
            "Expansion did not unlock a valid barracks queue");

        int gold = world.Economy(1).Gold;
        var duplicate = new ProductionCommand(1, 2000, barracks.Id, ProductionAction.Queue, Product.Ranger);
        var resolved = new System.Collections.Generic.List<CommandResult>();
        world.Resolved += (_, result) => resolved.Add(result);
        world.Enqueue(duplicate);
        world.Enqueue(duplicate);
        world.Step();
        for (int i = 1; i <= 4; i++)
            world.Enqueue(new ProductionCommand(1, 2000 + i, barracks.Id, ProductionAction.Queue, Product.Ranger));
        world.Step();
        Check(resolved.Take(2).SequenceEqual(new[] { CommandResult.Success, CommandResult.Duplicate }) &&
            resolved.Skip(2).All(r => r == CommandResult.Success) && barracks.Jobs.Count == EconomyRules.QueueLimit &&
            world.Economy(1).Gold == gold - EconomyRules.QueueLimit * EconomyRules.Item(Product.Ranger).Cost.Gold &&
            world.CheckProduction(1, barracks.Id, ProductionAction.Queue, Product.Ranger) == CommandResult.QueueFull,
            "Duplicate production sequence or queue capacity charged incorrectly");
        world.Enqueue(new ProductionCommand(1, 2005, barracks.Id, ProductionAction.Queue, Product.Ranger));
        world.Step();
        Check(resolved[^1] == CommandResult.QueueFull && barracks.Jobs.Count == EconomyRules.QueueLimit,
            "A full queue accepted or charged another item");
        for (int i = 0; i < EconomyRules.QueueLimit; i++)
            world.Enqueue(new ProductionCommand(1, 2006 + i, barracks.Id, ProductionAction.CancelLast));
        world.Step();
        Check(barracks.Jobs.Count == 0 && world.Economy(1).Gold == gold && barracks.WorkTicks == 0,
            "Cancel-last did not refund queued items and reset their work");
        world.Enqueue(new ProductionCommand(1, 2011, barracks.Id, ProductionAction.Queue, Product.Ranger));
        world.Step();
        var rallyTarget = new Vector2(82.5f, 72.5f);
        world.Enqueue(new RallyCommand(1, 2012, barracks.Id, rallyTarget));
        world.Step();
        int[] blockers =
        [
            world.Spawn(1, new Vector2(70.5f, 70.5f)).Id,
            world.Spawn(1, new Vector2(71.5f, 70.5f)).Id,
            world.Spawn(1, new Vector2(72.5f, 70.5f)).Id,
            world.Spawn(1, new Vector2(70.5f, 74.5f)).Id,
            world.Spawn(1, new Vector2(71.5f, 74.5f)).Id,
            world.Spawn(1, new Vector2(72.5f, 74.5f)).Id,
            world.Spawn(1, new Vector2(69.5f, 71.5f)).Id,
            world.Spawn(1, new Vector2(69.5f, 72.5f)).Id,
            world.Spawn(1, new Vector2(69.5f, 73.5f)).Id,
            world.Spawn(1, new Vector2(73.5f, 71.5f)).Id,
            world.Spawn(1, new Vector2(73.5f, 72.5f)).Id,
            world.Spawn(1, new Vector2(73.5f, 73.5f)).Id
        ];
        Advance(world, EconomyRules.Item(Product.Ranger).Ticks / 2);

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        map.WriteTerrain(writer, null);
        world.WriteSnapshot(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var replicaMap = new TestMap();
        var replica = new UnitWorld(replicaMap, rules: EconomyMatch.WideGrid);
        Check(replicaMap.ReadTerrain(reader, out bool full) && full, "Missing mid-training economy terrain");
        replica.ReadSnapshot(reader);
        Check(replica.EconomyEnabled && replica.Tick == world.Tick &&
            replica.Economy(1) == world.Economy(1) &&
            replica.Buildings.Values.Single(b => b.Id == barracks.Id).WorkTicks == barracks.WorkTicks &&
            replica.Buildings[barracks.Id].RallyPoint == rallyTarget,
            "Snapshot lost queued product work, rally point or economy state");
        int before = world.Units.Values.Count(u => !u.IsZombie && u.OwnerId == 1 && u.Definition.Type == UnitType.Ranger);
        Advance(world, EconomyRules.Item(Product.Ranger).Ticks / 2);
        Advance(replica, EconomyRules.Item(Product.Ranger).Ticks / 2);
        Check(barracks.WorkTicks == EconomyRules.Item(Product.Ranger).Ticks && barracks.Jobs.Count == 1 &&
            world.Units.Values.Count(u => !u.IsZombie && u.OwnerId == 1 && u.Definition.Type == UnitType.Ranger) == before,
            "Blocked barracks exit did not hold a completed training item");
        // Change the destination after training completes, while the exits are still blocked.
        rallyTarget = new Vector2(84.5f, 72.5f);
        var change = new RallyCommand(1, 2013, barracks.Id, rallyTarget);
        world.Submit(change);
        replica.Submit(change);
        var move = new MoveCommand(1, 2014, blockers, new Vector2(78.5f, 72.5f));
        world.Submit(move);
        replica.Submit(move);
        for (int i = 0; i < 100 && barracks.Jobs.Count != 0; i++)
        {
            world.Step();
            replica.Step();
        }
        var recruit = world.Units.Values.MaxBy(u => u.Id);
        Check(recruit.CurrentOrder == UnitOrderKind.AttackMove && recruit.Destination == rallyTarget &&
            replica.Units[recruit.Id].Destination == rallyTarget, "Recruit did not use the latest rally point on exit");
        Advance(world, 100);
        Advance(replica, 100);
        Check(world.Units.Values.Count(u => !u.IsZombie && u.OwnerId == 1 && u.Definition.Type == UnitType.Ranger) == before + 1 &&
            replica.Units.Values.Count(u => !u.IsZombie && u.OwnerId == 1 && u.Definition.Type == UnitType.Ranger) == before + 1 &&
            replica.Economy(1) == world.Economy(1) &&
            replica.Buildings[barracks.Id].Jobs.Count == 0 && recruit.Position == replica.Units[recruit.Id].Position &&
            recruit.Position.DistanceTo(rallyTarget) < 1,
            "Training did not deliver a rallying recruit identically after a mid-queue snapshot");
    }

    private static void TestInfectionPausesAndDisinfectsQueue()
    {
        var world = Start(cooperative: true);
        void RequireSuccess(IWorldCommand command, CommandResult result)
        {
            if (result != CommandResult.Success)
                throw new Exception($"Economy tech command failed at tick {world.Tick}: {command} => {result}");
        }
        world.Resolved += RequireSuccess;
        for (int i = 0; i < 20 * EconomyRules.Period; i++)
        {
            EconomyMatch.Issue(world, 1, world.Submit);
            EconomyMatch.Issue(world, 2, world.Submit);
            world.Step();
        }
        // Turn 20 queues Snipers research after Farms has unlocked.
        EconomyMatch.Issue(world, 1, world.Submit);
        EconomyMatch.Issue(world, 2, world.Submit);
        world.Step();
        world.Resolved -= RequireSuccess;

        var workshop = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Workshop);
        Check(workshop.Complete && workshop.Jobs.SequenceEqual(new[] { Product.Snipers }) &&
            world.Economy(1).Unlocked(Product.Farms) && !world.Economy(1).Unlocked(Product.Snipers),
            "Workshop research setup");
        foreach (var unit in world.Units.Values.Where(u => !u.IsZombie)) unit.NextAttackTick = int.MaxValue;
        var attacker = world.SpawnZombie(new Vector2(99.5f, 69.5f));
        for (int i = 0; i < 1000 && !workshop.Infected; i++) world.Step();
        Check(workshop.Infected && workshop.Jobs.SequenceEqual(new[] { Product.Snipers }) &&
            !world.Economy(1).Unlocked(Product.Snipers), "Infection did not stop a pending technology queue");
        // Keep the disinfected test deterministic: the infection source no longer exists.
        world.Destroy(attacker.Id);
        foreach (int zombieId in world.Units.Values.Where(u => u.IsZombie).Select(u => u.Id).ToArray())
            world.Destroy(zombieId);
        int pausedWork = workshop.WorkTicks;
        Advance(world, 80);
        Check(workshop.WorkTicks == pausedWork && !world.Economy(1).Unlocked(Product.Snipers),
            "Infected workshop continued its research");

        int gold = world.Economy(1).Gold;
        int cost = (EconomyRules.Building(BuildingKind.Workshop).Cost.Gold * 3 + 9) / 10;
        Check(world.CheckProduction(1, workshop.Id, ProductionAction.Disinfect) == CommandResult.Success &&
            world.CheckProduction(2, workshop.Id, ProductionAction.Disinfect) == CommandResult.Forbidden,
            "Disinfection cost or owner validation");
        world.Enqueue(new ProductionCommand(1, 4000, workshop.Id, ProductionAction.Disinfect));
        world.Step();
        Check(!workshop.Infected && workshop.Health == workshop.Definition.MaxHealth &&
            world.Economy(1).Gold == gold - cost && workshop.WorkTicks == pausedWork + 1,
            "Disinfection did not charge 30 percent or resume the retained queue");
        int remaining = EconomyRules.Item(Product.Snipers).Ticks - workshop.WorkTicks;
        Advance(world, remaining);
        Check(world.Economy(1).Unlocked(Product.Snipers) && workshop.Jobs.Count == 0,
            "Research did not complete after disinfection");
    }
}
