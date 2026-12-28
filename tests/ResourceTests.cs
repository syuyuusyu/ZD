using Godot;
using System;
using System.IO;
using System.Linq;

internal static class ResourceTests
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public static void RunAll()
    {
        TestHarvestGeometryAndRates();
        TestSquareCorners();
        TestHarvestTimersAndFoodTerrain();
        TestFarmCollectionAndOverlay();
        TestGateOnFarm();
        TestFisherShorelineAndSnapshot();
        TestTentRowsAndDepth();
        TestSpacingAndAccess();
        TestCollectorReservationsAndInventory();
    }

    private static UnitWorld Start(TestMap map, bool cooperative = false)
    {
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative);
        return world;
    }

    private static void Advance(UnitWorld world, int ticks)
    {
        for (int i = 0; i < ticks; i++) world.Step();
    }

    private static void TestHarvestGeometryAndRates()
    {
        var map = new TestMap();
        var world = Start(map);
        Check(ResourceCollection.Radius(BuildingKind.Sawmill) == 3 &&
            ResourceCollection.Radius(BuildingKind.Hunter) == 3 &&
            ResourceCollection.Radius(BuildingKind.Fisher) == 3 &&
            ResourceCollection.Radius(BuildingKind.Quarry) == 2 &&
            ResourceCollection.Radius(BuildingKind.Farm) == 2, "Collector radii");
        var hunter = EconomyRules.Building(BuildingKind.Hunter);
        var fisher = EconomyRules.Building(BuildingKind.Fisher);
        Check(hunter.Definition.Size == 1 && fisher.Definition.Size == 1 &&
            hunter.Cost.Gold == 80 && hunter.Cost.Energy == 1 && hunter.Definition.BuildTicks == 20 * UnitWorld.TicksPerSecond &&
            fisher.Cost.Gold == 80 && fisher.Cost.Energy == 1 && fisher.Definition.BuildTicks == 20 * UnitWorld.TicksPerSecond,
            "Hunter and fisher footprint, cost, energy, or construction time");
        Check(map[new Vector2I(89, 70)] == Terrain.Forest && map[new Vector2I(93, 69)] == Terrain.Stone &&
            map[new Vector2I(93, 72)] == Terrain.Iron, "Resource patch terrain placement");
        Check(ResourceCollection.Contains(BuildingKind.Sawmill, new Vector2I(90, 70), new Vector2I(87, 67)) &&
            !ResourceCollection.Contains(BuildingKind.Sawmill, new Vector2I(90, 70), new Vector2I(86, 70)) &&
            !ResourceCollection.Contains(BuildingKind.Sawmill, new Vector2I(-1, 70), new Vector2I(0, 70)) &&
            world.HarvestAt(BuildingKind.Sawmill, new Vector2I(-1, 70)) == default,
            "Square range corner or out-of-bounds handling");
        Check(world.HarvestAt(BuildingKind.Hunter, Vector2I.Zero).Food == 4 &&
            !ResourceCollection.Contains(BuildingKind.Hunter, Vector2I.Zero, new(-1, 0)),
            "The map edge should clip a hunter's 7x7 square to 15 usable cells");

        Check(world.HarvestAt(BuildingKind.Sawmill, new Vector2I(90, 70)) == new Harvest(Wood: 10) &&
            world.HarvestAt(BuildingKind.Quarry, new Vector2I(93, 70)) == new Harvest(Stone: 5, Iron: 5),
            "Known forest, stone, and iron collection totals");
        // A clear 1x1 lodge collects from 48 grass cells. The mixed site
        // has 20 forest, 18 grass and 10 ore cells outside its footprint.
        Check(world.HarvestAt(BuildingKind.Hunter, new(110, 54)).Food == 12 &&
            world.HarvestAt(BuildingKind.Farm, new(100, 54)).Food == 64 &&
            !world.IsFarmGrass(new(100, 54), new(101, 55)) &&
            world.HarvestAt(BuildingKind.Farm, new(70, 70)).Food == 54 &&
            world.HarvestAt(BuildingKind.Hunter, new(12, 70)).Food == 14 &&
            world.HarvestAt(BuildingKind.Hunter, new(41, 64)).Food == 8,
            "Food supply did not reflect terrain");
        Check(world.HarvestAt(BuildingKind.Fisher, new(58, 60)).Food == 10,
            "Fisher did not round 15 water cells at 0.66 food each");
        Check(map[new(41, 64)] == Terrain.Dirt && map.IsWalkable(new(41, 64)) &&
            TestMap.IsBuildable(Terrain.Dirt) && !TestMap.IsBuildable(Terrain.Gold) &&
            map[new(95, 82)] == Terrain.Gold && map.IsWalkable(new(95, 82)),
            "Dirt and gold tiles must be walkable, while only dirt supports a building");
        foreach (Vector2I cell in new Vector2I[] { new(89, 70), new(93, 69), new(93, 72) })
        {
            Check(map.IsWalkable(cell) == (map[cell] != Terrain.Forest), "Unexpected resource traversal");
            Check(world.CheckPlacement(1, BuildingKind.Wall, cell) == CommandResult.BadTerrain,
                "Resource tiles must not support foundations");
        }
        Check(world.CheckPlacement(1, BuildingKind.Sawmill, new Vector2I(110, 54)) == CommandResult.NeedsWood &&
            world.CheckPlacement(1, BuildingKind.Quarry, new Vector2I(110, 54)) == CommandResult.NeedsMineral &&
            world.HarvestAt(BuildingKind.Quarry, new(94, 80)) == new Harvest(Gold: 50),
            "Edge adjacency or ten gold per mineral cell was not enforced");
    }

    private static void TestSquareCorners()
    {
        (BuildingKind Kind, Vector2I Origin, int Size, int Radius)[] areas =
        [
            (BuildingKind.Sawmill, new Vector2I(90, 54), 2, 3),
            (BuildingKind.Hunter, new Vector2I(90, 54), 1, 3),
            (BuildingKind.Quarry, new Vector2I(90, 54), 2, 2),
            (BuildingKind.Farm, new Vector2I(90, 54), 2, 2),
            (BuildingKind.Fisher, new Vector2I(90, 54), 1, 3)
        ];
        foreach (var (kind, origin, size, radius) in areas)
        {
            int left = origin.X - radius;
            int top = origin.Y - radius;
            int right = origin.X + size - 1 + radius;
            int bottom = origin.Y + size - 1 + radius;
            Check(ResourceCollection.Contains(kind, origin, new(left, top)) &&
                ResourceCollection.Contains(kind, origin, new(right, top)) &&
                ResourceCollection.Contains(kind, origin, new(left, bottom)) &&
                ResourceCollection.Contains(kind, origin, new(right, bottom)) &&
                !ResourceCollection.Contains(kind, origin, new(left - 1, top)),
                $"{kind} did not include all four square corners or reject the next outer cell");
        }

        var map = new TestMap();
        var world = Start(map);
        Advance(world, EconomyRules.Period);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Hunter, new Vector2I(90, 54)));
        world.Step();
        Check(world.CheckPlacement(1, BuildingKind.Hunter, new Vector2I(96, 60)) == CommandResult.CollectionOverlap &&
            world.CheckPlacement(1, BuildingKind.Hunter, new Vector2I(97, 60)) == CommandResult.Success,
            "A single shared square corner did not reject a collector, or one-cell separation still overlapped");

        // The only tree at this site is the northwest corner, three tiles off both axes.
        Advance(world, EconomyRules.Period - 1);
        Vector2I site = new(61, 62), tree = new(58, 59);
        Check(world.HarvestAt(BuildingKind.Sawmill, site) == new Harvest(Wood: 1) &&
            world.CheckPlacement(1, BuildingKind.Sawmill, site) == CommandResult.NeedsWood,
            "A corner-only tree could still place a sawmill without edge contact");
        Check(world.CollectorAt(BuildingKind.Sawmill, tree) == 0,
            "A rejected corner-only sawmill reserved its tree");
        Check(map[new(89, 67)] == Terrain.Forest &&
            world.CheckPlacement(1, BuildingKind.Sawmill, new(87, 65)) == CommandResult.NeedsWood &&
            world.CheckPlacement(1, BuildingKind.Quarry, new(93, 80)) == CommandResult.NeedsMineral,
            "Diagonal contact with forest or gold counted as a shared edge");
        Check(world.CheckPlacement(1, BuildingKind.Tent, new(41, 64)) == CommandResult.Success &&
            world.CheckPlacement(1, BuildingKind.Farm, new(41, 64)) == CommandResult.NeedsGrass &&
            world.CheckPlacement(1, BuildingKind.Wall, new(95, 82)) == CommandResult.BadTerrain,
            "Dirt should permit ordinary buildings but not farms, and gold cannot be built over");
    }

    private static void TestHarvestTimersAndFoodTerrain()
    {
        var map = new TestMap();
        var world = Start(map);
        Advance(world, 2 * EconomyRules.Period);
        var site = new Vector2I(110, 54);
        Check(world.HarvestAt(BuildingKind.Hunter, site).Food == 12 &&
            world.IsHunterSource(site, site + Vector2I.Right),
            "Hunter should collect from all 48 surrounding grass cells");
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Hunter, site));
        world.Step();
        var hunter = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Hunter);
        int before = world.Economy(1).Food;
        Advance(world, hunter.Definition.BuildTicks - hunter.ProgressTicks);
        int supply = world.Economy(1).Food;
        Check(hunter.Harvest.Food == 12 && supply == before + 12,
            "Hunter supply did not update on completion");

        var covered = site + new Vector2I(2, 0);
        Check(world.HunterFoodLost(covered, 1) == 1, "Preview did not account for rounding after obstruction");
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Wall, covered));
        world.Step();
        Check(hunter.Harvest.Food == 11 && world.HunterFoodLost(covered, 1) == 0 &&
            !world.IsHunterSource(site, covered) && world.Economy(1).Food == supply - 1,
            "A structure did not hide its occupied hunting tile and reduce rounded food");
        world.Enqueue(new BuildCommand(1, 3, BuildAction.Cancel, BuildingId: map.BuildingAt(covered)));
        world.Step();
        Check(hunter.Harvest.Food == 12 && world.Economy(1).Food == supply,
            "Canceling a hunting-area obstruction did not restore food");

        var timberSite = new Vector2I(90, 70);
        Check(world.CheckPlacement(1, BuildingKind.Sawmill, timberSite) == CommandResult.Success,
            "A sawmill adjacent to trees was rejected");
        world.Enqueue(new BuildCommand(1, 4, BuildAction.Place, BuildingKind.Sawmill, timberSite));
        world.Step();
        var sawmill = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Sawmill);
        Advance(world, sawmill.Definition.BuildTicks - sawmill.ProgressTicks);
        Check(sawmill.Complete && sawmill.HarvestTicks == 0, "A sawmill advanced its harvest clock on the completion step");
        world.Step();
        Check(sawmill.HarvestTicks == 1, "A completed sawmill did not start its local harvest clock");
        int wood = world.Economy(1).Wood;
        Advance(world, EconomyRules.HarvestPeriod - 2);
        Check(sawmill.HarvestTicks == EconomyRules.HarvestPeriod - 1 && world.Economy(1).Wood == wood,
            "A sawmill paid before its full independent harvest cycle");
        sawmill.Powered = false;
        Advance(world, 47);
        sawmill.Powered = true;
        sawmill.Infected = true;
        Advance(world, 53);
        Check(sawmill.HarvestTicks == EconomyRules.HarvestPeriod - 1 && world.Economy(1).Wood == wood,
            "Power loss or infection advanced the harvest clock");
        sawmill.Infected = false;
        world.Step();
        Check(sawmill.HarvestTicks == 0 && world.Economy(1).Wood == wood + sawmill.Harvest.Wood,
            "A sawmill missed the end of its independent harvest cycle");
    }

    private static void TestFarmCollectionAndOverlay()
    {
        var map = new TestMap();
        // All four grass foundation cells are legal even without any arable perimeter.
        var isolated = new Vector2I(52, 8);
        for (int y = -2; y < 4; y++)
        for (int x = -2; x < 4; x++)
            if (x is < 0 or > 1 || y is < 0 or > 1)
                map.TryEdit(isolated + new Vector2I(x, y), TerrainEdit.PlaceRock, 0, occupied: false);
        var world = Start(map, cooperative: true);
        EconomyMatch.Watch(world);
        while (world.Tick < EconomyRules.Period * 20 + 300)
        {
            EconomyMatch.Issue(world, 2, world.Submit);
            EconomyMatch.Issue(world, 1, world.Submit);
            world.Step();
        }

        var farm = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Farm);
        var origin = farm.Origin;
        Check(farm.Definition.Size == 2 && ResourceCollection.Width(BuildingKind.Farm) == 6 &&
            ResourceCollection.Contains(BuildingKind.Farm, origin, origin - Vector2I.One * 2) &&
            ResourceCollection.Contains(BuildingKind.Farm, origin, origin + new Vector2I(3, 3)) &&
            !ResourceCollection.Contains(BuildingKind.Farm, origin, origin - Vector2I.One * 3),
            "Farm footprint or six-by-six collection boundary");
        // Let the next two resource payments cover the relay and tent orders.
        Advance(world, 2 * EconomyRules.Period);
        Check(farm.Complete && farm.Harvest.Food == 60 &&
            world.FarmFoodLost(origin, 1) == 0 &&
            world.FarmFoodLost(origin + new Vector2I(-2, 0), 1) == 2 &&
            world.FarmFoodLost(origin + new Vector2I(3, 0), 1) == 2 &&
            world.FarmFoodLost(origin + new Vector2I(0, -2), 1) == 2 &&
            world.FarmFoodLost(origin + new Vector2I(0, 3), 1) == 2 &&
            world.FarmFoodLost(origin + new Vector2I(-3, 0), 1) == 0,
            "Farm food loss did not distinguish its center, outer range, and outside cells");
        var tentCell = origin + new Vector2I(-3, 0);
        var relayCell = origin + new Vector2I(2, 0);
        Check(world.FarmFoodLost(tentCell, 2) == 4 && world.FarmFoodLost(relayCell, 1) == 2,
            "A tent covers two outer cells and a relay covers one inner cell");
        Check(world.CheckPlacement(1, BuildingKind.Tent, tentCell) == CommandResult.Success &&
            world.CheckPlacement(1, BuildingKind.Tent, origin + new Vector2I(-2, 0)) == CommandResult.BuildingMargin &&
            world.CheckPlacement(1, BuildingKind.Relay, relayCell) == CommandResult.Success &&
            world.CheckPlacement(2, BuildingKind.Farm, origin + new Vector2I(5, 5)) == CommandResult.NeedsGrass &&
            world.CheckPlacement(2, BuildingKind.Farm, origin + new Vector2I(-5, 5)) == CommandResult.CollectionOverlap,
            "Ordinary building spacing or Tesla access did not allow the farm's outer edge and protect its inner edge");
        var originalFood = farm.Harvest.Food;
        var wallCell = origin + new Vector2I(-2, 0);
        Check(world.CheckPlacement(1, BuildingKind.Wall, wallCell) == CommandResult.Success,
            "A wall could not cover a farm's outer harvesting cell");

        var replicaMap = new TestMap();
        var replica = new UnitWorld(replicaMap, rules: EconomyMatch.WideGrid);
        void SyncSnapshot()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream);
            map.WriteTerrain(writer, null);
            world.WriteSnapshot(writer);
            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            Check(replicaMap.ReadTerrain(reader, out bool full) && full, "Farm overlay snapshot omitted terrain");
            replica.ReadSnapshot(reader);
        }
        SyncSnapshot();
        world.Enqueue(new BuildCommand(1, 900_001, BuildAction.Place, BuildingKind.Wall, wallCell));
        world.Step();
        Check(world.FarmFoodLost(wallCell, 1) == 0 && farm.Harvest.Food == originalFood - 2,
            "A placed wall did not remove two food from the farm or remained a preview loss");
        SyncSnapshot();
        var guestFarm = replica.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Farm);
        Check(guestFarm.Harvest.Food == farm.Harvest.Food && replica.FarmFoodLost(wallCell, 1) == 0,
            "Guest snapshot did not apply food loss from a wall covering the farm");
        int firstWall = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Wall && b.Origin == wallCell).Id;
        world.Enqueue(new BuildCommand(1, 900_002, BuildAction.Cancel, BuildingId: firstWall));
        world.Step();
        SyncSnapshot();
        Check(farm.Harvest.Food == originalFood && guestFarm.Harvest.Food == originalFood &&
            replica.FarmFoodLost(wallCell, 1) == 2,
            "Canceling an overlay did not restore farm yield and the guest preview");
        world.Enqueue(new BuildCommand(1, 900_003, BuildAction.Place, BuildingKind.Wall, wallCell));
        world.Step();
        int secondWall = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Wall && b.Origin == wallCell).Id;
        Advance(world, EconomyRules.Building(BuildingKind.Wall).Definition.BuildTicks);
        SyncSnapshot();
        Check(guestFarm.Harvest.Food == originalFood - 2, "Completing a wall did not retain its food penalty");
        world.Enqueue(new BuildCommand(1, 900_004, BuildAction.Demolish, BuildingId: secondWall));
        world.Step();
        SyncSnapshot();
        Check(farm.Harvest.Food == originalFood && guestFarm.Harvest.Food == originalFood &&
            replica.FarmFoodLost(wallCell, 1) == 2,
            "Demolishing an overlay did not restore farm yield and the guest preview");
        foreach (var cell in new[] { origin, origin + Vector2I.Right, origin + Vector2I.Down, origin + Vector2I.One })
            Check(world.CheckPlacement(1, BuildingKind.Wall, cell) == CommandResult.Occupied,
                "A wall covered one of the farm's central four cells");

        var blockedMap = new TestMap();
        Check(blockedMap.TryEdit(origin, TerrainEdit.PlaceRock, 0, occupied: false),
            "Could not prepare a non-grass farm center");
        var blockedWorld = Start(blockedMap);
        Check(blockedWorld.CheckPlacement(1, BuildingKind.Farm, origin) == CommandResult.BadTerrain,
            "A farm was allowed with a non-grass cell in its central 2x2 footprint");

        Check(replica.CollectorAt(BuildingKind.Farm, wallCell) == guestFarm.Id,
            "Snapshot did not restore farm collection ownership");
        int supply = world.Economy(1).Food;
        world.Enqueue(new BuildCommand(2, 900_005, BuildAction.Place, BuildingKind.Tent, tentCell));
        world.Enqueue(new BuildCommand(2, 900_006, BuildAction.Place, BuildingKind.Relay, relayCell));
        world.Step();
        SyncSnapshot();
        Check(farm.Harvest.Food == originalFood - 6 && world.Economy(1).Food == supply - 6 &&
            replica.Economy(1) == world.Economy(1) && replica.Economy(2) == world.Economy(2),
            "Teammate's tent and relay did not reduce the farm owner's supply on both peers");
        world.RemoveBuilding(world.Buildings[map.BuildingAt(tentCell)]);
        world.RemoveBuilding(world.Buildings[map.BuildingAt(relayCell)]);
        Check(world.Economy(1).Food == supply, "Clearing destroyed construction sites did not restore supply");
        Check(world.HarvestAt(BuildingKind.Farm, isolated) == default &&
            world.CheckPlacement(1, BuildingKind.Farm, isolated) == CommandResult.Success,
            "A valid grass foundation was rejected because the surrounding plots have zero yield");
        world.Enqueue(new BuildCommand(1, 900_007, BuildAction.Place, BuildingKind.Farm, isolated));
        world.Step();
        SyncSnapshot();
        Check(replica.Buildings[map.BuildingAt(isolated)].Harvest == default,
            "A zero-yield farm gained food from its foundation during snapshot restoration");
    }

    private static void TestGateOnFarm()
    {
        var world = BuildingTestMap.Create(UnitRules.Default, out var map);
        var origin = new Vector2I(43, 70);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Farm, origin));
        world.Step();
        var farm = world.Buildings[map.BuildingAt(origin)];
        int before = farm.Harvest.Food;
        var center = origin + new Vector2I(2, -1);
        var gate = world.DefinitionFor(BuildingKind.WoodGate, GateDirection.DiagonalDown);
        int loss = world.CoveredFoodLoss(BuildingKind.Farm, center, gate.Size, gate);
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, gate.Kind, center, Direction: gate.Direction));
        world.Step();
        Check(loss == 6 && farm.Harvest.Food == before - loss && BuildingView.CropCells(world, farm).Count() * 2 == before - loss,
            "A diagonal gate must cover exactly three crops even though allies can walk there");
        world.Enqueue(new BuildCommand(1, 3, BuildAction.Demolish, BuildingId: map.BuildingAt(center)));
        world.Step();
        Check(farm.Harvest.Food == before, "Demolishing a gate did not restore all crops");
    }

    private static void TestFisherShorelineAndSnapshot()
    {
        var map = new TestMap();
        var source = Start(map);
        Advance(source, EconomyRules.Period);
        var shore = new Vector2I(58, 60);
        Check(map[shore] == Terrain.Grass && map[new(58, 61)] == Terrain.Water &&
            source.CheckPlacement(1, BuildingKind.Hunter, shore) == CommandResult.Success &&
            source.CheckPlacement(1, BuildingKind.Fisher, shore) == CommandResult.Success,
            "Hunter and fisher did not both allow the shared grass shoreline site");
        Check(source.CheckPlacement(1, BuildingKind.Fisher, new(59, 60)) == CommandResult.NeedsWater,
            "A diagonal-only shoreline incorrectly satisfied fisher water access");
        Check(source.CheckPlacement(1, BuildingKind.Fisher, new(58, 61)) == CommandResult.BadTerrain &&
            source.CheckPlacement(1, BuildingKind.Fisher, Vector2I.Zero) == CommandResult.NeedsWater,
            "Fishing hut placement must use a grass shore, even at map edges");

        int goldBefore = source.Economy(1).Gold;
        source.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Fisher, shore));
        source.Step();
        var fisher = source.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Fisher);
        Check(source.Economy(1).Gold == goldBefore - 80 && fisher.Harvest == new Harvest(Food: 10) &&
            map.BuildingAt(shore) == fisher.Id && map.BuildingAt(shore + Vector2I.Right) == 0 &&
            source.CheckPlacement(1, BuildingKind.Hunter, new(60, 59)) == CommandResult.Success &&
            source.CollectorAt(BuildingKind.Fisher, new(58, 61)) == fisher.Id,
            "Fisher placement did not charge 80 gold, cache yield, and reserve water cells");

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        map.WriteTerrain(writer, null);
        source.WriteSnapshot(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var replicaMap = new TestMap();
        var replica = new UnitWorld(replicaMap, rules: EconomyMatch.WideGrid);
        Check(replicaMap.ReadTerrain(reader, out bool full) && full, "Fisher snapshot omitted map terrain");
        replica.ReadSnapshot(reader);
        var restored = replica.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Fisher);
        var overlappingShore = new Vector2I(54, 59);
        Check(restored.Harvest == fisher.Harvest &&
            replica.CollectorAt(BuildingKind.Fisher, new(58, 61)) == restored.Id &&
            replica.CheckPlacement(1, BuildingKind.Fisher, overlappingShore) == CommandResult.CollectionOverlap,
            "Snapshot did not restore fisher yield and collection claims");
        replica.Enqueue(new BuildCommand(1, 2, BuildAction.Cancel, BuildingId: restored.Id));
        replica.Step();
        Check(replica.CheckPlacement(1, BuildingKind.Fisher, overlappingShore) == CommandResult.Success &&
            replica.Economy(1).Gold == goldBefore, "Cancelled fishing hut retained its grounds or cost");
    }

    private static void TestTentRowsAndDepth()
    {
        foreach (bool vertical in new[] { false, true })
        {
            var map = new TestMap();
            var world = Start(map, cooperative: true);
            EconomyMatch.Watch(world);
            Vector2I Site(int index, int row) => new Vector2I(94, 52) +
                (vertical ? new Vector2I(row, index) : new Vector2I(index, row)) * 2;
            world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Hunter, new(110, 54)));
            world.Enqueue(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Hunter, new(110, 64)));
            Advance(world, 2 * EconomyRules.Period);

            // Each player funds one row. Even the middle sites have a full side open.
            for (int row = 0; row < 2; row++)
            for (int i = 0; i < 6; i++)
                world.Enqueue(new BuildCommand(row + 1, i + 2, BuildAction.Place, BuildingKind.Tent, Site(i, row)));
            world.Step();
            Check(world.Buildings.Values.Count(b => b.Definition.Kind == BuildingKind.Tent) == 12 &&
                world.CheckPlacement(1, BuildingKind.Tent, Site(6, 0)) == CommandResult.Success,
                $"Contiguous 2x6 strip or its extension was rejected, vertical={vertical}");
            Check(world.CheckPlacement(1, BuildingKind.Tent, Site(3, 2)) == CommandResult.TentTooDeep &&
                world.CheckPlacement(1, BuildingKind.Tent, Site(5, 2)) == CommandResult.TentTooDeep &&
                world.CheckPlacement(1, BuildingKind.Tent, Site(6, 2)) == CommandResult.TentTooDeep,
                "A third row, end turn or diagonal extension was accepted");
            var outward = vertical ? Vector2I.Right : Vector2I.Down;
            Check(world.CheckPlacement(1, BuildingKind.Tent, Site(3, 2) + outward) == CommandResult.Success &&
                world.CheckPlacement(1, BuildingKind.Wall, Site(3, 2)) == CommandResult.NotEnoughAccess,
                "A gap failed to separate groups or a wall blocked the adjacent player's tent");
        }

        // Joining two individually legal strips must also validate their combined extent.
        var join = Start(new TestMap(), cooperative: true);
        EconomyMatch.Watch(join);
        join.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tent, new(90, 54)));
        join.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Tent, new(92, 54)));
        join.Enqueue(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Tent, new(94, 58)));
        join.Step();
        var bridge = new Vector2I(92, 56);
        Check(join.CheckPlacement(2, BuildingKind.Tent, bridge) == CommandResult.TentTooDeep,
            "A bridging site joined incompatible groups");
        int end = join.Buildings.Values.Single(b => b.Origin == new Vector2I(90, 54)).Id;
        join.Enqueue(new BuildCommand(1, 3, BuildAction.Cancel, BuildingId: end));
        join.Step();
        Check(join.CheckPlacement(2, BuildingKind.Tent, bridge) == CommandResult.Success,
            "A cancelled tent still counted towards the strip width");
    }

    private static void TestSpacingAndAccess()
    {
        var map = new TestMap();
        var world = Start(map, cooperative: true);
        Advance(world, 10 * EconomyRules.Period);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tent, new Vector2I(90, 54)));
        world.Step();
        Check(world.CheckPlacement(2, BuildingKind.Hunter, new Vector2I(92, 54)) == CommandResult.BuildingMargin &&
            world.CheckPlacement(2, BuildingKind.Hunter, new Vector2I(92, 56)) == CommandResult.BuildingMargin &&
            world.CheckPlacement(2, BuildingKind.Hunter, new Vector2I(93, 57)) == CommandResult.Success &&
            world.CheckPlacement(2, BuildingKind.Wall, new Vector2I(92, 54)) == CommandResult.Success,
            "Ordinary, diagonal, one-cell-gap, or wall-adjacent building spacing");

        var millMap = new TestMap();
        var mills = Start(millMap, cooperative: true);
        Advance(mills, 10 * EconomyRules.Period);
        mills.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Mill, new Vector2I(100, 54)));
        mills.Step();
        Check(mills.CheckPlacement(2, BuildingKind.Mill, new Vector2I(104, 54)) == CommandResult.BuildingMargin &&
            mills.CheckPlacement(2, BuildingKind.Mill, new Vector2I(106, 54)) == CommandResult.Success,
            "Windmills did not require four clear cells between footprints");

        var accessMap = new TestMap();
        var access = Start(accessMap);
        foreach (var cell in new[]
        {
            new Vector2I(100, 53), new Vector2I(101, 53),
            new Vector2I(100, 56), new Vector2I(101, 56),
            new Vector2I(99, 54), new Vector2I(99, 55)
        })
            Check(accessMap.TryEdit(cell, TerrainEdit.PlaceRock, 0, occupied: false), $"Could not block access cell {cell}");
        Check(access.CheckPlacement(1, BuildingKind.Tent, new(100, 54)) == CommandResult.Success,
            "A tent with two open access cells was rejected");
        Check(accessMap.TryEdit(new(102, 54), TerrainEdit.PlaceRock, 0, occupied: false) &&
            access.CheckPlacement(1, BuildingKind.Tent, new(100, 54)) == CommandResult.NotEnoughAccess,
            "A tent with only one open access cell was accepted");

        var wallMap = new TestMap();
        var walls = Start(wallMap);
        int wallSequence = 0;
        for (int y = 55; y <= 56; y++)
        for (int x = 30; x <= 32; x++)
        {
            walls.Enqueue(new BuildCommand(1, ++wallSequence, BuildAction.Place, BuildingKind.Wall, new Vector2I(x, y)));
            walls.Step();
        }
        Check(walls.CheckPlacement(1, BuildingKind.Wall, new Vector2I(30, 54)) == CommandResult.TooManyNeighbors,
            "A wall creating a sixth eight-way neighbor was accepted");
    }

    private static void TestCollectorReservationsAndInventory()
    {
        var sourceMap = new TestMap();
        var source = Start(sourceMap, cooperative: true);
        source.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tent, new Vector2I(90, 54)));
        source.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Tent, new Vector2I(93, 54)));
        source.Step();
        Advance(source, 3 * EconomyRules.Period - source.Tick);
        Check(source.Economy(1).Gold >= 300 && source.Economy(1).Workers >= 9,
            "Collector test opening did not fund sawmill and quarry");

        source.Enqueue(new BuildCommand(1, 3, BuildAction.Place, BuildingKind.Sawmill, new Vector2I(90, 70)));
        source.Step();
        var original = source.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Sawmill);
        Check(original.Harvest == new Harvest(Wood: 10) &&
            source.CollectorAt(BuildingKind.Sawmill, new Vector2I(89, 70)) == original.Id &&
            source.CollectorAt(BuildingKind.Sawmill, new Vector2I(91, 68)) == original.Id &&
            source.CheckPlacement(2, BuildingKind.Sawmill, new Vector2I(90, 65)) == CommandResult.CollectionOverlap,
            "Collector did not reserve its complete range during construction");
        Check(source.CheckPlacement(2, BuildingKind.Sawmill, new(96, 70)) == CommandResult.NeedsWood,
            "A sawmill with no edge-adjacent tree should be rejected");
        Check(source.CheckPlacement(2, BuildingKind.Hunter, new(90, 64)) == CommandResult.Success,
            "Different resource types cannot share hunting and forestry terrain");

        source.Enqueue(new BuildCommand(1, 4, BuildAction.Pause, BuildingId: original.Id));
        source.Step();
        Check(source.CollectorAt(BuildingKind.Sawmill, new Vector2I(91, 68)) == original.Id,
            "Paused collector released its range");

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        sourceMap.WriteTerrain(writer, null);
        source.WriteSnapshot(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var replicaMap = new TestMap();
        var replica = new UnitWorld(replicaMap, rules: EconomyMatch.WideGrid);
        Check(replicaMap.ReadTerrain(reader, out bool full) && full, "Resource snapshot omitted map terrain");
        replica.ReadSnapshot(reader);
        var restored = replica.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Sawmill);
        Check(restored.Harvest == original.Harvest && replica.CollectorAt(BuildingKind.Sawmill, new Vector2I(91, 68)) == restored.Id &&
            replica.CheckPlacement(2, BuildingKind.Sawmill, new Vector2I(90, 65)) == CommandResult.CollectionOverlap,
            "Snapshot did not restore collector claims and yield");

        source.Enqueue(new BuildCommand(1, 5, BuildAction.Cancel, BuildingId: original.Id));
        replica.Enqueue(new BuildCommand(1, 5, BuildAction.Cancel, BuildingId: restored.Id));
        source.Step();
        replica.Step();
        Check(source.CollectorAt(BuildingKind.Sawmill, new Vector2I(91, 68)) == 0 &&
            replica.CollectorAt(BuildingKind.Sawmill, new Vector2I(91, 68)) == 0,
            "Canceling a work site did not release collection claims");

        source.Enqueue(new BuildCommand(1, 6, BuildAction.Place, BuildingKind.Sawmill, new Vector2I(90, 70)));
        replica.Enqueue(new BuildCommand(1, 6, BuildAction.Place, BuildingKind.Sawmill, new Vector2I(90, 70)));
        source.Step();
        replica.Step();
        var sawmill = source.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Sawmill);
        var restoredSawmill = replica.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Sawmill);
        while (source.Tick < 5 * EconomyRules.Period)
        {
            source.Step();
            replica.Step();
        }
        Check(source.Economy(1).Wood == 30 && replica.Economy(1) == source.Economy(1) &&
            restoredSawmill.Complete && restoredSawmill.Harvest == sawmill.Harvest,
            "Sawmill batches diverged after snapshot restore");

        source.Enqueue(new BuildCommand(1, 7, BuildAction.Place, BuildingKind.Quarry, new Vector2I(93, 70)));
        replica.Enqueue(new BuildCommand(1, 7, BuildAction.Place, BuildingKind.Quarry, new Vector2I(93, 70)));
        source.Step();
        replica.Step();
        var quarry = source.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Quarry);
        Check(quarry.Harvest == new Harvest(Stone: 5, Iron: 5) &&
            source.CollectorAt(BuildingKind.Quarry, new Vector2I(93, 69)) == quarry.Id,
            "Quarry did not reserve mineral cells or calculate both mineral yields");
        while (source.Tick < 7 * EconomyRules.Period)
        {
            source.Step();
            replica.Step();
        }
        Check(source.Economy(1).Stone == 5 && source.Economy(1).Iron == 5 &&
            replica.Economy(1) == source.Economy(1), "Quarry's first batch did not reach both inventories");
        source.Enqueue(new BuildCommand(1, 8, BuildAction.Demolish, BuildingId: sawmill.Id));
        source.Enqueue(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Sawmill, sawmill.Origin));
        source.Step();
        int claimed = source.CollectorAt(BuildingKind.Sawmill, new(89, 70));
        Check(claimed != 0 && source.Buildings[claimed].OwnerId == 2 && source.Economy(1).WoodRate == 0,
            "A demolished mill did not make its area available during the same step");
        source.RemoveBuilding(quarry);
        Check(source.CollectorAt(BuildingKind.Quarry, new(93, 69)) == 0 &&
            source.Economy(1).StoneRate == 0 && source.Economy(1).IronRate == 0,
            "Destroyed quarry retained a claim or production");
    }
}
