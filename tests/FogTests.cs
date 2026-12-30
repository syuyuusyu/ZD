using Godot;
using System;
using System.IO;
using System.Linq;

public partial class FogTests : Node
{
    private static int _sequence;

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override void _Ready()
    {
        try
        {
            TestTerrainSightPenalty();
            TestForestEdgeSight();
            TestHiddenTarget();
            TestSharedVisionMemoryAndOrders();
            TestTowerVisionAndObserver();
            TestFoggedPlacement();
            TestBuildingVision();
            TestSnapshotRefresh();
            GD.Print("ZD_FOG_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_FOG_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static TestMap MapWithStrip(Terrain terrain, int width = 1)
    {
        var cells = new Terrain[TestMap.Size, TestMap.Size];
        for (int i = 0; i < width; i++) cells[61 + i, 60] = terrain;
        return new TestMap(new MapLayout(1, cells, MapSites.Empty));
    }

    private static void TestTerrainSightPenalty()
    {
        foreach (var terrain in new[] { Terrain.Rock, Terrain.Forest })
        {
            var world = new UnitWorld(MapWithStrip(terrain));
            world.Spawn(1, new Vector2(60.5f, 60.5f), UnitType.Soldier);
            Check(world.Fog == null, "A fresh world enabled fog without a game start");
            world.EnableFog();
            Check(world.Fog.IsVisible(new Vector2I(60, 60)) && world.Fog.IsVisible(new Vector2I(61, 60)) &&
                world.Fog.IsVisible(new Vector2I(65, 60)) && !world.Fog.IsVisible(new Vector2I(66, 60)),
                $"A {terrain} tile did not reduce sight by exactly one cell");
            Check(world.Fog.Pixels[60 * TestMap.Size + 66] == 0 && world.Fog.Version > 0,
                "Unseen terrain was not black or fog version was not initialized");
            var dense = new UnitWorld(MapWithStrip(terrain, 4));
            dense.Spawn(1, new Vector2(60.5f, 60.5f), UnitType.Soldier);
            dense.EnableFog();
            Check(dense.Fog.IsVisible(new Vector2I(63, 60)) && !dense.Fog.IsVisible(new Vector2I(64, 60)),
                $"Crossing multiple {terrain} cells did not accumulate distance penalties");
        }
    }

    private static void TestForestEdgeSight()
    {
        var cells = new Terrain[TestMap.Size, TestMap.Size];
        cells[116, 107] = Terrain.Forest;
        // A connected canopy behind the partly exposed forest corner.
        for (int y = 105; y <= 106; y++)
        for (int x = 117; x <= 120; x++)
            cells[x, y] = Terrain.Forest;
        // The diagonal to (112, 112) grazes both of these cells.
        cells[115, 108] = Terrain.Forest;
        cells[116, 109] = Terrain.Forest;

        var world = new UnitWorld(new TestMap(new MapLayout(7, cells, MapSites.Empty)), rules: EconomyMatch.WideGrid);
        world.StartEconomy();
        world.IndustryTestSetStock(EconomyRules.Building(BuildingKind.Sawmill).Cost);
        var soldier = world.Spawn(1, new Vector2(116.5f, 108.5f), UnitType.Soldier);
        world.EnableFog();

        Vector2I[] foundation =
        [
            new(117, 107), new(118, 107),
            new(117, 108), new(118, 108)
        ];
        Check(foundation.All(world.Fog.IsVisible),
            "A single forest tile touching the soldier at a corner hid the adjacent building foundation");
        var placement = world.CheckPlacement(1, BuildingKind.Sawmill, foundation[0]);
        Check(placement == CommandResult.Success, $"A visible forest-edge sawmill site was rejected: {placement}");

        var visibleCanopy = new[]
        {
            new Vector2I(117, 105),
            new Vector2I(117, 106), new Vector2I(118, 106), new Vector2I(119, 106)
        };
        Check(visibleCanopy.All(world.Fog.IsVisible),
            "The connected forest canopy within the terrain-adjusted range was not visible");
        var inner = new Vector2I(118, 105);
        Check(!world.Fog.IsVisible(inner),
            "A distant tree beyond the terrain-adjusted range was visible");
        Check(world.Fog.IsVisible(new Vector2I(112, 112)),
            "Forest tiles touched only at a corner incorrectly reduced sight range");

        world.Enqueue(new MoveCommand(1, 1, [soldier.Id], new Vector2(117.5f, 108.5f)));
        for (int tick = 0; tick < 20; tick++) world.Step();
        Check(world.Fog.IsVisible(inner) && world.Fog.Pixels[inner.Y * TestMap.Size + inner.X] == 255,
            "Stepping closer did not clear the fog on an inner tree");
        world.Enqueue(new MoveCommand(1, 2, [soldier.Id], new Vector2(125.5f, 120.5f)));
        world.Step();
        for (int tick = 0; tick < 300 && soldier.Destination.HasValue; tick++) world.Step();
        Check(!soldier.Destination.HasValue, "Soldier did not leave the forest sight test site");
        Check(world.Fog.Pixels[inner.Y * TestMap.Size + inner.X] == 128 &&
            foundation.All(cell => !world.Fog.IsVisible(cell) && world.Fog.IsExplored(cell)) &&
            visibleCanopy.All(cell => !world.Fog.IsVisible(cell) && world.Fog.IsExplored(cell)),
            "Moving away did not retain the foundation and tree canopy as explored memory");
    }

    private static void TestHiddenTarget()
    {
        var world = new UnitWorld(MapWithStrip(Terrain.Forest, 3));
        var guard = world.Spawn(1, new Vector2(60.5f, 60.5f), UnitType.Soldier);
        var zombie = world.SpawnZombie(new Vector2(64.5f, 60.5f));
        world.EnableFog();
        world.Step();
        Check(!world.Fog.IsVisible(new Vector2I(64, 60)) && guard.TargetId == 0 && zombie.Health == zombie.Definition.MaxHealth,
            "A defender saw or attacked a target beyond the forest-adjusted range");
        world.Spawn(2, new Vector2(67.5f, 60.5f), UnitType.Ranger);
        world.Step();
        Check(guard.TargetId == zombie.Id, "A teammate's shared vision failed to expose a target in range");
    }

    private static void TestSharedVisionMemoryAndOrders()
    {
        var map = new TestMap(new MapLayout(2, new Terrain[TestMap.Size, TestMap.Size], MapSites.Empty));
        var world = new UnitWorld(map);
        var first = world.Spawn(1, new Vector2(20.5f, 20.5f), UnitType.Ranger);
        world.Spawn(2, new Vector2(100.5f, 100.5f), UnitType.Ranger);
        world.EnableFog();
        Check(world.Fog.IsVisible(new Vector2I(100, 100)), "Teammate vision was not shared");
        Check(!world.Fog.IsExplored(new Vector2I(70, 20)) && world.Fog.Pixels[20 * TestMap.Size + 70] == 0,
            "A remote map edge was visible at game start");

        int before = world.Fog.Version;
        world.Enqueue(new MoveCommand(1, 1, [first.Id], new Vector2(43.5f, 20.5f)));
        world.Step();
        Check(first.Destination.HasValue, "Fog blocked an order into unexplored terrain");
        for (int i = 0; i < 95; i++) world.Step();
        var remembered = new Vector2I(42, 20);
        Check(world.Fog.IsExplored(remembered), "A unit did not reveal terrain after moving into it");
        world.Enqueue(new MoveCommand(1, 2, [first.Id], new Vector2(20.5f, 20.5f)));
        for (int i = 0; i < 130; i++) world.Step();
        Check(!world.Fog.IsVisible(remembered) && world.Fog.IsExplored(remembered) &&
            world.Fog.Pixels[remembered.Y * TestMap.Size + remembered.X] == 128,
            "Explored terrain did not remain dim after the unit left");
        Check(world.Fog.Version > before, "Fog version did not advance as visibility changed");
    }

    private static void TestTowerVisionAndObserver()
    {
        var cells = new Terrain[TestMap.Size, TestMap.Size];
        for (int y = 0; y < TestMap.Size; y++) cells[74, y] = Terrain.Rock;
        var map = new TestMap(new MapLayout(3, cells, MapSites.Empty));
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartDeveloperTrial();
        world.SetFreeBuild(true);
        world.SetInstantProduction(false);
        world.UnlockDeveloperTech();
        world.EnableFog();

        var lookoutOrigin = FindTowerSite(world, BuildingKind.LookoutTower, 60);
        var lookout = StartBuilding(world, BuildingKind.LookoutTower, lookoutOrigin);
        var withinLookout = new Vector2I(96, lookoutOrigin.Y);
        var beyondLookout = new Vector2I(99, lookoutOrigin.Y);
        Check(!lookout.Complete && !world.Fog.IsVisible(withinLookout),
            "An incomplete lookout granted vision");
        lookout.ProgressTicks = lookout.Definition.BuildTicks - 1;
        world.Step();
        Check(lookout.Complete && world.Fog.IsVisible(withinLookout) && !world.Fog.IsVisible(beyondLookout),
            "A complete lookout did not provide exactly its long vision through rock");

        var radarOrigin = FindTowerSite(world, BuildingKind.RadarTower, lookoutOrigin.Y + 2);
        var radar = StartBuilding(world, BuildingKind.RadarTower, radarOrigin);
        radar.ProgressTicks = radar.Definition.BuildTicks - 1;
        world.Step();
        var beyondRadar = new Vector2I(110, radarOrigin.Y);
        Check(world.Fog.IsVisible(beyondRadar), "A powered radar tower did not see through rock at long range");
        radar.Powered = false;
        world.Step();
        Check(!world.Fog.IsVisible(beyondRadar) && world.Fog.IsExplored(beyondRadar),
            "An unpowered radar kept updating vision or erased map memory");
        radar.Powered = true;
        radar.Infected = true;
        world.Step();
        Check(!world.Fog.IsVisible(beyondRadar), "An infected radar continued granting vision");

        world.Enqueue(new ProductionCommand(1, ++_sequence, lookout.Id, ProductionAction.Upgrade));
        world.Step();
        Check(lookout.Upgrading && world.Fog.IsVisible(withinLookout) && !world.Fog.IsVisible(beyondRadar),
            "Upgrading a lookout must keep its old range until completion");
        lookout.UpgradeTicks = radar.Definition.BuildTicks - 1;
        world.Step();
        Check(lookout.Definition.Kind == BuildingKind.RadarTower && world.Fog.IsVisible(beyondRadar) &&
            !world.Fog.IsVisible(new Vector2I(lookoutOrigin.X + 41, lookoutOrigin.Y)),
            "In-place radar upgrade did not extend vision to 40 cells");

        var hq = world.Buildings[world.BaseId];
        hq.Definition = EconomyRules.ObserverHeadquarters;
        world.Step();
        var edge = new Vector2I(TestMap.Size - 1, TestMap.Size - 1);
        Check(hq.HasObserver && world.Fog.IsVisible(edge), "An active Observer did not reveal the entire map live");
        hq.Definition = EconomyRules.Building(BuildingKind.Headquarters).Definition;
        world.Step();
        Check(!world.Fog.IsVisible(edge) && world.Fog.IsExplored(edge),
            "Leaving Observer vision did not return the map to dim memory");
    }

    private static Vector2I FindTowerSite(UnitWorld world, BuildingKind kind, int y)
    {
        for (int x = 72; x < 74; x++)
            for (int dy = -3; dy <= 3; dy++)
            {
                var cell = new Vector2I(x, y + dy);
                if (world.CheckPlacement(1, kind, cell) == CommandResult.Success) return cell;
            }
        throw new Exception($"No visible legal {kind} test cell near the HQ");
    }

    private static Building StartBuilding(UnitWorld world, BuildingKind kind, Vector2I origin)
    {
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, kind, origin));
        world.Step();
        return System.Linq.Enumerable.Single(world.Buildings.Values, b => b.Definition.Kind == kind && b.Origin == origin);
    }

    private static void TestFoggedPlacement()
    {
        var cells = new Terrain[TestMap.Size, TestMap.Size];
        cells[112, 110] = Terrain.Rock;
        var map = new TestMap(new MapLayout(4, cells, MapSites.Empty));
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy();
        world.EnableFog();
        var hidden = new Vector2I(110, 110);
        var badBlack = new Vector2I(112, 110);
        Check(world.Fog.Pixels[hidden.Y * map.Extent + hidden.X] == 0 &&
            world.CheckPlacement(1, BuildingKind.Wall, hidden) == CommandResult.Success &&
            !world.Fog.IsExplored(hidden),
            "Previewing a legal black-zone wall was blocked or revealed the map");
        Check(world.Fog.Pixels[badBlack.Y * map.Extent + badBlack.X] == 0 &&
            world.CheckPlacement(1, BuildingKind.Wall, badBlack) == CommandResult.BadTerrain &&
            !world.Fog.IsExplored(badBlack),
            "Black-zone placement skipped the normal terrain validation or exposed its preview");
        var blackWall = StartBuilding(world, BuildingKind.Wall, hidden);
        Check(world.Buildings.ContainsKey(blackWall.Id) && world.Fog.IsVisible(hidden) &&
            world.Fog.IsVisible(hidden + Vector2I.Right),
            "A wall placed in black terrain did not immediately provide its own vision");
        var wall = StartBuilding(world, BuildingKind.Wall, new Vector2I(76, 62));
        Check(world.Fog.IsVisible(wall.Origin + Vector2I.Right), "A low wall blinded the defenders behind it");
        var gate = new Vector2I(82, 62);
        var unseenGateCell = gate + Vector2I.Right;
        Check(world.Fog.IsVisible(gate) && !world.Fog.IsVisible(unseenGateCell) &&
            !world.Fog.IsExplored(unseenGateCell) &&
            world.CheckPlacement(1, BuildingKind.WoodGate, gate, GateDirection.AlongX) == CommandResult.Success &&
            !world.Fog.IsExplored(unseenGateCell),
            "A gate axis crossing from visible ground to black terrain was rejected or previewed through fog");
        var darkSpanningGate = StartBuilding(world, BuildingKind.WoodGate, gate);
        Check(darkSpanningGate.Definition.CellCount == 3 &&
            Enumerable.Range(0, darkSpanningGate.Definition.CellCount)
                .All(i => world.Fog.IsVisible(darkSpanningGate.Definition.CellAt(darkSpanningGate.Origin, i))),
            "A gate placed across the fog boundary did not reveal all three occupied cells");
        var ranger = System.Linq.Enumerable.First(world.Units.Values, unit => unit.OwnerId == 1);
        world.Enqueue(new MoveCommand(1, ++_sequence, [ranger.Id], (Vector2)hidden + Vector2.One * 0.5f));
        world.Step();
        Check(ranger.Destination.HasValue, "Fog prevented issuing a move order into black terrain");

        var home = ranger.Position;
        var remembered = new Vector2I(106, 105);
        world.Enqueue(new MoveCommand(1, ++_sequence, [ranger.Id], (Vector2)remembered + Vector2.One * 0.5f));
        for (int i = 0; i < 300; i++) world.Step();
        Check(world.Fog.IsVisible(remembered), "The exploring unit failed to reveal the remote building site");
        world.Enqueue(new MoveCommand(1, ++_sequence, [ranger.Id], home));
        for (int i = 0; i < 300; i++) world.Step();
        Check(!world.Fog.IsVisible(remembered) && world.Fog.IsExplored(remembered) &&
            world.CheckPlacement(1, BuildingKind.Wall, remembered) == CommandResult.Success,
            "An otherwise legal wall could not be placed on explored gray terrain");
        var grayWall = StartBuilding(world, BuildingKind.Wall, remembered);
        Check(world.Fog.IsVisible(remembered), "A wall placed in gray terrain did not reveal its footprint");
        world.RemoveBuilding(grayWall);
        world.Step();
        Check(!world.Fog.IsVisible(remembered) && world.Fog.IsExplored(remembered),
            "Removing a gray-zone construction did not return its footprint to dim memory");
    }

    private static void TestSnapshotRefresh()
    {
        var map = new TestMap(new MapLayout(5, new Terrain[TestMap.Size, TestMap.Size], MapSites.Empty));
        var source = new UnitWorld(map);
        source.Spawn(1, new Vector2(30.5f, 30.5f), UnitType.Ranger);
        source.EnableFog();

        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            map.WriteTerrain(writer, null);
            source.WriteSnapshot(writer);
        }
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var replicaMap = new TestMap();
        Check(replicaMap.ReadTerrain(reader, out bool full) && full, "Snapshot lacked full fog-test terrain");
        var replica = new UnitWorld(replicaMap);
        replica.EnableFog();
        replica.ReadSnapshot(reader);
        Check(replica.Fog.IsVisible(new Vector2I(30, 30)) &&
            !replica.Fog.IsExplored(new Vector2I(TestMap.Size - 1, TestMap.Size - 1)),
            "Reading a world snapshot did not rebuild local fog from its current units");
    }

    private static void TestBuildingVision()
    {
        var cells = new Terrain[TestMap.Size, TestMap.Size];
        for (int x = 35; x <= 46; x++) cells[x, 58] = Terrain.Forest;
        var map = new TestMap(new MapLayout(6, cells, MapSites.Empty));
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy();
        var scout = world.Spawn(1, new Vector2(38.5f, 60.5f), UnitType.Ranger);
        world.EnableFog();
        var tent = StartBuilding(world, BuildingKind.Tent, new Vector2I(40, 60));
        world.Destroy(scout.Id);
        world.Step();

        // Four cells from the left side of a 2x2 foundation, five from its center cell.
        var edge = new Vector2I(36, 61);
        Check(!tent.Complete && world.Fog.IsVisible(edge) && !world.Fog.IsVisible(edge + Vector2I.Left) &&
            !world.Fog.IsVisible(edge + Vector2I.Down), "Construction sight did not follow the footprint radius");
        Check(world.Fog.IsVisible(new Vector2I(40, 57)) && !world.Fog.IsVisible(new Vector2I(40, 56)),
            "Construction sight did not subtract each crossed forest tile from its radius");

        var gate = StartBuilding(world, BuildingKind.WoodGate, new Vector2I(44, 61));
        var gateEdge = gate.Origin + Vector2I.Right * 5;
        Check(!gate.Complete && world.Fog.IsVisible(gateEdge) && !world.Fog.IsVisible(gateEdge + Vector2I.Right),
            "An unfinished gate did not reveal four cells beyond its end");
        var wall = StartBuilding(world, BuildingKind.Wall, gateEdge);
        world.RemoveBuilding(gate);
        world.Step();
        Check(world.Fog.IsVisible(gateEdge + Vector2I.Right * 4),
            "The new wall lost its own coverage when the gate was removed");
        world.RemoveBuilding(wall);
        world.Step();
        Check(!world.Fog.IsVisible(gateEdge) && world.Fog.IsExplored(gateEdge) &&
            world.CheckPlacement(1, BuildingKind.Wall, gateEdge) == CommandResult.Success,
            "Removing the last construction site did not return the site to gray placement state");

        tent.ProgressTicks = tent.Definition.BuildTicks;
        tent.Powered = false;
        world.Step();
        Check(world.Fog.IsVisible(edge), "A disconnected tent lost basic sight");
        tent.Infected = true;
        world.Step();
        Check(world.Fog.IsVisible(tent.Origin) && !world.Fog.IsVisible(edge) && world.Fog.IsExplored(edge),
            "An infected building should only reveal its own footprint");
        tent.Infected = false;
        world.Step();
        Check(world.Fog.IsVisible(edge), "Disinfection did not restore local sight");
    }
}
