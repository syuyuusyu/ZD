using Godot;
using System;
using System.IO;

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
            TestRockAndForestOcclusion();
            TestHiddenTarget();
            TestSharedVisionMemoryAndOrders();
            TestTowerVisionAndObserver();
            TestFoggedPlacement();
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

    private static TestMap MapWithWall(Terrain wall)
    {
        var cells = new Terrain[TestMap.Size, TestMap.Size];
        for (int y = 0; y < TestMap.Size; y++) cells[61, y] = wall;
        return new TestMap(new MapLayout(1, cells, MapSites.Empty));
    }

    private static void TestRockAndForestOcclusion()
    {
        foreach (var terrain in new[] { Terrain.Rock, Terrain.Forest })
        {
            var world = new UnitWorld(MapWithWall(terrain));
            world.Spawn(1, new Vector2(60.5f, 60.5f), UnitType.Ranger);
            Check(world.Fog == null, "A fresh world enabled fog without a game start");
            world.EnableFog();
            Check(world.Fog.IsVisible(new Vector2I(60, 60)) && world.Fog.IsVisible(new Vector2I(61, 60)) &&
                !world.Fog.IsVisible(new Vector2I(62, 60)),
                $"A normal unit saw through a {terrain} wall or could not see its near face");
            Check(world.Fog.Pixels[60 * TestMap.Size + 62] == 0 && world.Fog.Version > 0,
                "Unseen terrain was not black or fog version was not initialized");
        }
    }

    private static void TestHiddenTarget()
    {
        var world = new UnitWorld(MapWithWall(Terrain.Forest));
        var guard = world.Spawn(1, new Vector2(60.5f, 60.5f), UnitType.Ranger);
        var zombie = world.SpawnZombie(new Vector2(63.5f, 60.5f));
        world.EnableFog();
        world.Step();
        Check(guard.TargetId == 0 && zombie.Health == zombie.Definition.MaxHealth,
            "A defender attacked a hidden enemy through forest");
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
        var map = new TestMap(new MapLayout(4, new Terrain[TestMap.Size, TestMap.Size], MapSites.Empty));
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy();
        world.EnableFog();
        var hidden = new Vector2I(110, 110);
        Check(world.Fog.Pixels[hidden.Y * map.Extent + hidden.X] == 0 &&
            world.CheckPlacement(1, BuildingKind.Wall, hidden) == CommandResult.NotVisible,
            "Building placement was allowed in black unexplored terrain");
        var wall = StartBuilding(world, BuildingKind.Wall, new Vector2I(76, 62));
        Check(world.Fog.IsVisible(wall.Origin + Vector2I.Right), "A low wall blinded the defenders behind it");
        var gate = new Vector2I(82, 62);
        Check(world.Fog.IsVisible(gate) && !world.Fog.IsVisible(gate + Vector2I.Right) &&
            world.CheckPlacement(1, BuildingKind.WoodGate, gate, GateDirection.AlongX) == CommandResult.NotVisible,
            "A gate was allowed when only part of its footprint was currently visible");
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
            world.CheckPlacement(1, BuildingKind.Wall, remembered) == CommandResult.NotVisible,
            "Explored but currently obscured terrain remained available for construction");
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
}
