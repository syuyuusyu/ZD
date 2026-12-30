using Godot;
using System;
using System.IO;
using System.Linq;

internal static class WarehouseTests
{
    private static int _sequence = 1_000_000;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void RunAll()
    {
        TestRulesAndBounds();
        TestStorageAndProduction();
    }

    private static void TestRulesAndBounds()
    {
        var rule = EconomyRules.Building(BuildingKind.Warehouse);
        Check(EconomyRules.WarehouseMargin == 12 &&
            rule.Definition.Size == 4 && rule.Definition.BuildTicks == 50 * UnitWorld.TicksPerSecond &&
            rule.Cost == new Price(400, Wood: 40, Stone: 40, Workers: 10, Energy: 8) &&
            rule.GoldChange == -30 && rule.Defense == 250 && rule.Definition.MaxHealth == 1000,
            "Warehouse did not match the configured footprint, price, upkeep, or defense");

        var interior = UnitWorld.WarehouseBounds(new(50, 50));
        Check(interior.Position == new Vector2I(38, 38) && interior.Size == new Vector2I(28, 28),
            "Warehouse coverage was not a 28-by-28 square");
        var corner = UnitWorld.WarehouseBounds(Vector2I.Zero);
        Check(corner.Position == Vector2I.Zero && corner.Size == new Vector2I(16, 16) &&
            UnitWorld.WarehouseBounds(new(124, 124)) == new Rect2I(112, 112, 16, 16),
            "Warehouse coverage did not clip at map edges");
    }

    private static void TestStorageAndProduction()
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy(difficulty: HordeDifficulty.Trial);
        // Finish housing and farming, then free the workshop and barracks crews.
        while (world.Tick < 26 * EconomyRules.Period)
        {
            EconomyMatch.Issue(world, 1, world.Submit);
            world.Step();
        }
        Demolish(world, world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Barracks));
        Demolish(world, world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Workshop));
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, BuildingKind.Mill, new(40, 50)));
        Advance(world, 9 * EconomyRules.Period);
        var initial = world.Economy(1);
        Check(initial.Capacity == EconomyRules.Capacity && initial.GoldCap == EconomyRules.GoldCap,
            "The starting account had warehouse storage before construction");

        var sawmillSite = new Vector2I(90, 70);
        var quarrySite = new Vector2I(93, 70);
        var farmSite = new Vector2I(97, 75);
        var fisherSite = new Vector2I(58, 69);
        var centerWarehouse = new Vector2I(93, 78);
        Check(!world.HasWarehouseBonus(BuildingKind.Sawmill, sawmillSite),
            "An unbuilt warehouse granted a production bonus");

        var first = Place(world, centerWarehouse);
        Check(world.Economy(1).Capacity == 50 && world.Economy(1).WoodRate == 10,
            "A construction site expanded capacity or boosted production");
        Advance(world, first.Definition.BuildTicks - first.ProgressTicks);
        Check(first.Complete && world.Economy(1).Capacity == 100 &&
            world.Economy(1).GoldCap == 4000,
            "A completed warehouse did not add individual storage capacity");
        Check(world.HasWarehouseBonus(BuildingKind.Sawmill, sawmillSite) &&
            world.HasWarehouseBonus(BuildingKind.Quarry, quarrySite) &&
            world.HasWarehouseBonus(BuildingKind.Farm, farmSite),
            "Warehouse did not cover collector centers inside the square");

        // A collector center on the edge is included; one cell beyond is excluded.
        Check(world.HasWarehouseBonus(BuildingKind.Sawmill, new(80, 65)) &&
            world.HasWarehouseBonus(BuildingKind.Sawmill, new(108, 93)) &&
            !world.HasWarehouseBonus(BuildingKind.Sawmill, new(79, 65)) &&
            !world.HasWarehouseBonus(BuildingKind.Sawmill, new(109, 93)),
            "Warehouse bonus did not use inclusive collector-center boundaries");

        CheckScaled(world, BuildingKind.Sawmill, sawmillSite);
        CheckScaled(world, BuildingKind.Quarry, quarrySite);
        CheckScaled(world, BuildingKind.Farm, farmSite);
        CheckScaled(world, BuildingKind.Hunter, new(98, 66));
        Check(world.HarvestPreview(BuildingKind.Quarry, new(94, 80)) == new Harvest(Gold: 60),
            "Gold deposits did not receive the warehouse bonus");
        var sawmill = world.Buildings[map.BuildingAt(sawmillSite)];
        int beforeBatch = world.Economy(1).Wood;
        Advance(world, EconomyRules.HarvestPeriod - sawmill.HarvestTicks);
        Check(world.Economy(1).Wood == beforeBatch + 12, "A boosted batch did not reach inventory");

        var secondTooNear = new Vector2I(108, 74);
        Check(world.CheckPlacement(1, BuildingKind.Warehouse, secondTooNear) == CommandResult.BuildingMargin,
            "Warehouses closer than twelve empty cells were allowed");
        Advance(world, 10 * EconomyRules.Period);
        var second = Place(world, new(109, 74));
        Advance(world, second.Definition.BuildTicks - second.ProgressTicks);
        Check(second.Complete && world.Economy(1).Capacity == 150 &&
            world.Economy(1).GoldCap == 6000,
            "A second completed warehouse did not stack storage capacity");

        var farm = world.Buildings.Values.Single(b => b.OwnerId == 1 &&
            b.Definition.Kind == BuildingKind.Farm && b.Origin == farmSite);
        CheckScaled(world, BuildingKind.Farm, farmSite);
        Check(world.EffectiveHarvest(farm).Food == Scale(farm.Harvest.Food),
            "A collector inside two warehouse zones received a stacked production bonus");
        var wall = farmSite + Vector2I.Left;
        int food = world.Economy(1).Food;
        int loss = world.FarmFoodLost(wall, 1);
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, BuildingKind.Wall, wall));
        world.Step();
        Check(loss > 0 && world.Economy(1).Food == food - loss, "Boosted farm loss disagreed with preview");
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Cancel, BuildingId: map.BuildingAt(wall)));
        world.Step();
        Check(world.Economy(1).Food == food, "Canceling the wall did not restore boosted food");

        Check(!world.HasWarehouseBonus(BuildingKind.Fisher, fisherSite),
            "A distant fisher was inside the eastern warehouse zones");
        Advance(world, 9 * EconomyRules.Period);
        var west = Place(world, new(43, 66));
        Advance(world, west.Definition.BuildTicks - west.ProgressTicks);
        Check(west.Complete && world.Economy(1).Capacity == 200 &&
            world.Economy(1).GoldCap == 8000 &&
            world.HasWarehouseBonus(BuildingKind.Fisher, fisherSite),
            "A warehouse did not extend storage and cover the fisher");
        CheckScaled(world, BuildingKind.Fisher, fisherSite);

        int capacityWhileOffline = world.Economy(1).Capacity;
        first.Powered = false;
        Check(!world.HasWarehouseBonus(BuildingKind.Sawmill, sawmillSite) &&
            world.Economy(1).Capacity == capacityWhileOffline,
            "A disconnected warehouse lost storage or continued its production bonus");
        first.Powered = true;
        first.Infected = true;
        Check(!world.HasWarehouseBonus(BuildingKind.Sawmill, sawmillSite) &&
            world.Economy(1).Capacity == 150,
            "An infected warehouse retained its bonus or storage capacity");
        world.Enqueue(new ProductionCommand(1, ++_sequence, first.Id, ProductionAction.Disinfect));
        world.Step();
        Check(!first.Infected && world.Economy(1).Capacity == capacityWhileOffline &&
            world.HasWarehouseBonus(BuildingKind.Sawmill, sawmillSite), "Disinfection did not restore the warehouse");

        // Exercise the wire format with a stock larger than a single byte.
        Advance(world, 16 * EconomyRules.Period);
        Place(world, new(3, 3));
        Place(world, new(80, 3));
        Advance(world, 60 * EconomyRules.Period);
        var full = world.Economy(1);
        Check(full.Capacity == 300 && full.Wood == full.Capacity && full.Stone == full.Capacity &&
            full.Iron == full.Capacity,
            "Resource production did not reach the enlarged per-resource caps");
        int fullWood = full.Wood;
        Demolish(world, west);
        Check(world.Economy(1).Capacity == 250 && world.Economy(1).Wood == fullWood,
            "Demolishing a warehouse discarded existing excess stock");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        map.WriteTerrain(writer, null);
        world.WriteSnapshot(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var replicaMap = new TestMap();
        var replica = new UnitWorld(replicaMap, rules: EconomyMatch.WideGrid);
        Check(replicaMap.ReadTerrain(reader, out bool all) && all, "Missing warehouse snapshot terrain");
        replica.ReadSnapshot(reader);
        Check(replica.Economy(1) == world.Economy(1), "High stocks or warehouse effects were truncated");

        Advance(world, EconomyRules.HarvestPeriod);
        Check(world.Economy(1).Wood == fullWood,
            "A harvest batch was added while wood stock exceeded the reduced cap");

        var stockBeforeSpend = world.Economy(1).Wood;
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, BuildingKind.Wall, Vector2I.One));
        world.Step();
        Check(world.Economy(1).Wood == stockBeforeSpend - EconomyRules.Building(BuildingKind.Wall).Cost.Wood,
            "Over-cap wood could not be spent after warehouse removal");
    }

    private static void CheckScaled(UnitWorld world, BuildingKind kind, Vector2I origin)
    {
        var raw = world.HarvestAt(kind, origin);
        var expected = new Harvest(Scale(raw.Wood), Scale(raw.Stone), Scale(raw.Iron),
            Scale(raw.Food), Scale(raw.Gold));
        Check(world.HarvestPreview(kind, origin) == expected,
            $"The warehouse preview did not scale {kind} production by twenty percent");
        var current = world.Buildings.Values.Single(b => b.OwnerId == 1 &&
            b.Definition.Kind == kind && b.Origin == origin);
        Check(current.Complete && world.EffectiveHarvest(current) == expected,
            $"A completed {kind} did not use the warehouse-adjusted harvest");
    }

    private static int Scale(int value) => (value * (100 + EconomyRules.WarehouseBonusPercent) + 50) / 100;

    private static Building Place(UnitWorld world, Vector2I origin)
    {
        var candidate = world.CheckPlacement(1, BuildingKind.Warehouse, origin);
        Check(candidate == CommandResult.Success, $"Warehouse placement at {origin} returned {candidate}");
        CommandResult? result = null;
        void Capture(IWorldCommand _, CommandResult value) => result = value;
        world.Resolved += Capture;
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, BuildingKind.Warehouse, origin));
        world.Step();
        world.Resolved -= Capture;
        Check(result == CommandResult.Success, $"Warehouse order at {origin} returned {result}");
        return world.Buildings.Values.Single(b => b.OwnerId == 1 &&
            b.Definition.Kind == BuildingKind.Warehouse && b.Origin == origin);
    }

    private static void Demolish(UnitWorld world, Building building)
    {
        CommandResult? result = null;
        void Capture(IWorldCommand _, CommandResult value) => result = value;
        world.Resolved += Capture;
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Demolish, BuildingId: building.Id));
        world.Step();
        world.Resolved -= Capture;
        Check(result == CommandResult.Success && !world.Buildings.ContainsKey(building.Id),
            $"A completed {building.Definition.Kind} could not be demolished");
    }

    private static void Advance(UnitWorld world, int ticks)
    {
        for (int i = 0; i < ticks; i++) world.Step();
    }
}
