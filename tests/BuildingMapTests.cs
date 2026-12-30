using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class BuildingMapTests : Node
{
    private static void ChooseMap(Main game, string label)
    {
        var actions = game.FindChild("Actions", true, false);
        var button = actions.GetChildren().OfType<Button>().Single(b => b.Text == label);
        button.EmitSignal(Button.SignalName.Pressed);
    }

    public override void _Ready()
    {
        try
        {
            var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            game.RulesPath = $"user://map-test-{Guid.NewGuid():N}.json";
            AddChild(game);
            ChooseMap(game, "满资源试摆");
            CheckTerrainLayer(game);
            var world = game.World;
            Check(world.Fog == null, "A test map started with fog");
            var buildingView = game.GetNode<BuildingView>("Buildings");
            foreach (var kind in Enum.GetValues<BuildingKind>())
            {
                var sprite = buildingView.SpriteFor(kind);
                Check(sprite != null && sprite.GetWidth() > 0 && sprite.GetHeight() > 0,
                    $"Missing or empty isometric sprite for {kind}");
                if (kind is BuildingKind.Mill or BuildingKind.AdvancedMill)
                {
                    var drawSize = BuildingView.SpriteSize(kind, sprite);
                    Check(drawSize.X > 0 && drawSize.Y > 0,
                        $"Solar generator art for {kind} has no drawable dimensions");
                }
            }
            Check(world.DeveloperEnabled && world.FreeBuild && world.InstantProduction && world.Buildings.Count == 1,
                "Expected an empty building trial with headquarters");
            var stock = world.Economy(1);
            Check(stock.Gold == stock.GoldCap && stock.Wood == stock.Capacity && stock.Stone == stock.Capacity &&
                stock.Iron == stock.Capacity && stock.Oil == stock.Capacity && stock.TechMask != 0 &&
                world.Rules.PowerGrid.HeadquartersRadius == UnitRules.MaxPowerRadius &&
                game.DeveloperSavePath.EndsWith("building-trial.zds", StringComparison.Ordinal),
                "Building preview must retain full stock, technology, power and its original save slot");
            var initial = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out var emptyMap, buildingTrial: true);
            CheckAccess(emptyMap);
            CheckDefenseArea(initial, emptyMap);
            foreach (var (kind, origin) in BuildingTestMap.Sites)
                Check(initial.CheckPlacement(1, kind, origin) == CommandResult.Success, $"Bad initial site {kind} at {origin}");
            CheckShoreFarm(initial);

            game._Input(new InputEventKey { Keycode = Key.F7, Pressed = true });
            game._PhysicsProcess(0.05);
            Check(world.Buildings.Count == BuildingTestMap.Sites.Count + 1, "Build-all missed a site");
            Check(world.Buildings.Values.All(b => b.Complete && b.Powered), "Unfinished or unpowered building");
            Check(world.Buildings.Values.Select(b => b.Definition.Kind).ToHashSet().SetEquals(
                BuildingTestMap.Sites.Select(s => s.Kind).Append(BuildingKind.Headquarters)), "Missing planned building type");
            var restored = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out var map, buildingTrial: true);
            CheckAccess(map);
            CheckDefenseArea(restored, map);
            Check(restored.Economy(1) == world.Economy(1), "Economy changed after quick load");
            Check(restored.Economy(1) is { Workers: >= 0, Food: >= 0, Energy: >= 0, ActiveMarkets: 1, ActiveBanks: 1 },
                "Layout must support the completed district");
            var buildings = restored.Buildings.Values;
            var tents = buildings.Where(b => b.Definition.Kind == BuildingKind.Tent).ToArray();
            Check(tents.Length == 96 && tents.All(b => restored.HasMarketBonus(1, b.Origin) && restored.HasBankBonus(1, b.Origin)),
                "Expected 96 tents in both service areas");
            var farms = buildings.Where(b => ResourceCollection.IsFarm(b.Definition.Kind)).ToArray();
            Check(farms.Length == 12 && farms.All(b => b.Harvest.Food == 32 * ResourceCollection.FarmFoodPerCell(b.Definition.Kind)),
                "Expected 12 full-yield fields");
            foreach (var farm in farms)
            {
                var crops = BuildingView.CropCells(restored, farm).ToHashSet();
                var footprint = new Rect2I(farm.Origin, Vector2I.One * farm.Definition.Size);
                Check(crops.Count == 32 && !crops.Any(footprint.HasPoint),
                    "Both farm tiers must expose 32 crop cells outside their farmhouse footprint");
            }
            var testFarm = farms.First(farm => farm.Definition.Kind == BuildingKind.Farm);
            var testCell = BuildingView.CropCells(restored, testFarm).First();
            Check(restored.CheckPlacement(1, BuildingKind.Wall, testCell) == CommandResult.Success,
                "Expected a wall to fit on an available crop cell");
            int sequence = restored.DeveloperSequence;
            restored.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, BuildingKind.Wall, testCell));
            restored.Step();
            var cropWall = restored.Buildings.Values.Single(building =>
                building.Definition.Kind == BuildingKind.Wall && building.Origin == testCell);
            var remaining = BuildingView.CropCells(restored, testFarm).ToHashSet();
            Check(remaining.Count == 31 && !remaining.Contains(testCell),
                "A wall must remove its occupied crop cell");
            restored.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Demolish, BuildingId: cropWall.Id));
            restored.Step();
            Check(BuildingView.CropCells(restored, testFarm).Count() == 32,
                "Demolishing a wall must restore the crop cell");
            var mines = buildings.Where(b => b.Definition.Kind is BuildingKind.Quarry or BuildingKind.AdvancedQuarry)
                .Select(b => b.Harvest).ToHashSet();
            Check(mines.SetEquals([new Harvest(Stone: 16), new Harvest(Iron: 16), new Harvest(Gold: 640)]), "Mixed or incomplete ore fields");
            Check(buildings.Count(b => b.Harvest.Oil == 10) == 2, "Expected two working wells");
            foreach (var mill in buildings.Where(b => b.Definition.Kind == BuildingKind.Sawmill))
            {
                var p = mill.Origin;
                int sides = 0;
                for (int i = 0; i < 2; i++)
                {
                    if (map[p + new Vector2I(i, -1)] == Terrain.Forest) sides++;
                    if (map[p + new Vector2I(i, 2)] == Terrain.Forest) sides++;
                    if (map[p + new Vector2I(-1, i)] == Terrain.Forest) sides++;
                    if (map[p + new Vector2I(2, i)] == Terrain.Forest) sides++;
                }
                Check(sides == 6, $"Logging site at {p} must touch forest on three sides");
            }
            restored.RequestWave();
            restored.Step();
            var firstWave = restored.Units.Values.Where(unit => unit.Assailant).ToArray();
            Check(restored.TotalSpawned == 50 && firstWave.Length == 50 &&
                firstWave.All(unit => unit.Position.Y < BuildingTestMap.DefenseArea.Position.Y),
                "All first-wave units must spawn north of the defense area");
            CheckCampEconomy();
            CheckTerrainMotion(game, world);
            GD.Print($"ZD_BUILDING_MAP_OK buildings={restored.Buildings.Count} tents={tents.Length} farms={farms.Length}");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr($"ZD_BUILDING_MAP_FAILED {error}");
            GetTree().Quit(1);
        }
    }

    private void CheckCampEconomy()
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        game.RulesPath = $"user://building-economy-rules-{Guid.NewGuid():N}.json";
        try
        {
            AddChild(game);
            ChooseMap(game, "建筑测试地图");
            CheckTerrainLayer(game);
            var world = game.World;
            Check(world.Fog == null, "A test map started with fog");
            var opening = world.Economy(1);
            GD.Print($"ZD_CAMP_START gold={opening.Gold} wood={opening.Wood} free={world.FreeBuild} instant={world.InstantProduction}");
            _ = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out var map, buildingTrial: true);
            CheckAccess(map);
            CheckDefenseArea(world, map);
            Check(world.DeveloperEnabled && !world.FreeBuild && !world.InstantProduction &&
                  world.Buildings.Count == 1 && opening.Gold == EconomyRules.Initial.Gold &&
                  opening.Wood == EconomyRules.Initial.Wood && opening.Stone == 0 && opening.Iron == 0 &&
                  opening.Oil == 0 && opening.TechMask == 0,
                "Camp economy must start with default stock and no developer cheats or unlocked tech");
            Check(world.Rules.PowerGrid == UnitRules.Default.PowerGrid,
                "Camp economy must keep the normal starting power grid");
            Check(game.DeveloperSavePath.EndsWith("building-economy.zds", StringComparison.Ordinal),
                "Camp economy must use its own quick-save slot");

            int buildingsBeforeBuildAll = world.Buildings.Count;
            game._Input(new InputEventKey { Keycode = Key.F7, Pressed = true });
            game._PhysicsProcess(0.05);
            Check(world.Buildings.Count == buildingsBeforeBuildAll,
                "Build-all must not bypass the camp economy's normal construction rules");

            Advance(world, EconomyRules.Period - world.Tick);
            var income = world.Economy(1);
            Check(income.Gold > opening.Gold && income.Wood == opening.Wood,
                "The first tax cycle must provide normal starting income without granting wood");

            // Extend power along the clear strip just south of the gold deposit.
            var relayOrigin = new Vector2I(80, 64);
            var sawmillOrigin = new Vector2I(86, 64);
            Check(world.CheckPlacement(1, BuildingKind.Sawmill, sawmillOrigin) == CommandResult.NoCoverage &&
                  world.CheckPlacement(1, BuildingKind.Relay, relayOrigin) == CommandResult.Success,
                "Opening income should allow a relay in reach of the headquarters");
            int sequence = world.DeveloperSequence;
            world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, BuildingKind.Relay, relayOrigin));
            world.Step();
            var relay = world.Buildings.Values.Single(building => building.Definition.Kind == BuildingKind.Relay);
            Check(world.Economy(1).Gold == income.Gold - EconomyRules.Building(BuildingKind.Relay).Cost.Gold &&
                  world.Economy(1).Wood == income.Wood - EconomyRules.Building(BuildingKind.Relay).Cost.Wood &&
                  !relay.Complete,
                "Relay placement must deduct its normal cost and begin a real construction timer");
            Advance(world, relay.Definition.BuildTicks - relay.ProgressTicks);
            Check(relay.Complete && world.IsPowered(sawmillOrigin),
                "The completed relay must extend power toward the eastern forest");

            int thirdTaxTick = 3 * EconomyRules.Period;
            Advance(world, Math.Max(0, thirdTaxTick - world.Tick));
            Check(world.Tick == thirdTaxTick &&
                  world.Economy(1).Gold >= EconomyRules.Building(BuildingKind.Sawmill).Cost.Gold,
                "The third normal income settlement must fund the first sawmill");
            Check(world.TerrainAt(new Vector2I(88, 64)) == Terrain.Forest &&
                  world.CheckPlacement(1, BuildingKind.Sawmill, sawmillOrigin) == CommandResult.Success,
                "The powered eastern forest should accept a sawmill");
            var beforeSawmill = world.Economy(1);
            world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, BuildingKind.Sawmill, sawmillOrigin));
            world.Step();
            var sawmill = world.Buildings.Values.Single(building => building.Definition.Kind == BuildingKind.Sawmill);
            var afterSawmill = world.Economy(1);
            Check(afterSawmill.Gold == beforeSawmill.Gold - EconomyRules.Building(BuildingKind.Sawmill).Cost.Gold &&
                  afterSawmill.Wood == beforeSawmill.Wood && !sawmill.Complete,
                "Sawmill placement must charge the listed gold cost and retain the initial wood stock");
            Advance(world, sawmill.Definition.BuildTicks - sawmill.ProgressTicks);
            Check(sawmill.Complete && sawmill.Powered,
                "The sawmill must finish after its normal build duration while powered");
            Advance(world, EconomyRules.HarvestPeriod - 1);
            Check(world.Economy(1).Wood == afterSawmill.Wood && sawmill.HarvestTicks == EconomyRules.HarvestPeriod - 1,
                "The sawmill must hold its first delivery until the full harvest period elapses");
            Advance(world, 1);
            Check(sawmill.Harvest.Wood > 0 && world.Economy(1).Wood == afterSawmill.Wood + sawmill.Harvest.Wood,
                "The powered sawmill must deliver its first normal timber batch");
            GD.Print($"ZD_BUILDING_ECONOMY_OK tick={world.Tick} gold={world.Economy(1).Gold} wood={world.Economy(1).Wood}");
        }
        finally
        {
            game.QueueFree();
        }
    }

    private static void CheckTerrainLayer(Main game)
    {
        var terrain = game.GetNode<MeshInstance2D>("Terrain");
        Check(terrain.Mesh == null && terrain.GetChildren().OfType<Polygon2D>().Count() == 1,
            "Building trials must show one themed terrain layer");
        var layer = terrain.GetChildren().OfType<TerrainLayer>().Single();
        Check(layer.Material is ShaderMaterial,
            "Building trials must use a shader material for the terrain layer");
        var material = (ShaderMaterial)layer.Material;
        var texture = material.GetShaderParameter("cells").As<Texture2D>();
        Check(texture != null && texture.GetWidth() == TestMap.Size && texture.GetHeight() == TestMap.Size &&
              material.GetShaderParameter("isometric").AsBool(),
            "Building trials must use the 128-square terrain mask in isometric view");

        game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
        layer = terrain.GetChildren().OfType<TerrainLayer>().Single();
        Check(layer.Material is ShaderMaterial topDown && !topDown.GetShaderParameter("isometric").AsBool(),
            "Terrain must switch to top-down projection with the map");
        game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
        layer = terrain.GetChildren().OfType<TerrainLayer>().Single();
        Check(layer.Material is ShaderMaterial restored && restored.GetShaderParameter("isometric").AsBool() &&
              terrain.GetChildren().OfType<Polygon2D>().Count() == 1,
            "Returning to isometric view must restore the single terrain layer");
    }

    private static void CheckTerrainMotion(Main game, UnitWorld world)
    {
        TerrainLayer Layer() => game.GetNode("Terrain").GetChildren().OfType<TerrainLayer>().Single();
        ShaderMaterial Water() => (ShaderMaterial)Layer().Material;
        ShaderMaterial Foliage() => (ShaderMaterial)Layer().Details.Material;
        bool AtTick(ShaderMaterial material) =>
            Math.Abs(material.GetShaderParameter("motion_time").AsSingle() - world.Tick * 0.05f) < 0.0001f;

        int tick = world.Tick;
        game._Input(new InputEventKey { Keycode = Key.P, Pressed = true });
        game._PhysicsProcess(0.05);
        Check(world.Tick == tick && AtTick(Water()) && AtTick(Foliage()),
            "Water and tree animation should stay at the current simulation tick while paused");
        game._Input(new InputEventKey { Keycode = Key.Period, Pressed = true });
        Check(world.Tick == tick + 1 && AtTick(Water()) && AtTick(Foliage()),
            "A single simulation step should advance water and tree animation once");
        game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
        Check(!Water().GetShaderParameter("isometric").AsBool() && AtTick(Water()) && AtTick(Foliage()),
            "Water and tree animation phase should be preserved in top-down projection");
        game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
    }

    private static void Advance(UnitWorld world, int ticks)
    {
        for (int i = 0; i < ticks; i++) world.Step();
    }

    private static void CheckShoreFarm(UnitWorld world)
    {
        // The 6x6 area includes six road cells, six water cells and the 2x2 farmhouse.
        var origin = new Vector2I(76, 80);
        world.Enqueue(new BuildCommand(1, world.DeveloperSequence + 1, BuildAction.Place, BuildingKind.Farm, origin));
        world.Step();
        var farm = world.Buildings.Values.Single(b => b.Origin == origin);
        var cells = BuildingView.CropCells(world, farm).ToHashSet();
        Check(cells.Count == 20 && cells.All(cell => world.TerrainAt(cell) == Terrain.Grass) &&
            cells.Count * ResourceCollection.FarmFoodPerCell(farm.Definition.Kind) == farm.Harvest.Food,
            "Crops must match actual food-producing grass at the shore");
        world.SetInstantProduction(false);
        var wallCell = new Vector2I(75, 83);
        int sequence = world.DeveloperSequence;
        world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, BuildingKind.Wall, wallCell));
        world.Step();
        var site = world.Buildings.Values.Single(b => b.Origin == wallCell);
        Check(!site.Complete && !BuildingView.CropCells(world, farm).Contains(wallCell),
            "A construction site must hide its crop before completion");
        world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Cancel, BuildingId: site.Id));
        world.Step();
        Check(cells.SetEquals(BuildingView.CropCells(world, farm)), "Cancel must restore the original crops");
        farm.Powered = false;
        Check(!BuildingView.CropCells(world, farm).Any(), "An unpowered farm must not show crops");
        farm.Powered = true;
        farm.Infected = true;
        Check(!BuildingView.CropCells(world, farm).Any(), "An infected farm must not show crops");
    }

    private static void CheckAccess(TestMap map)
    {
        // A flood from outside must reach the base only through the four-cell northern opening.
        foreach (bool closed in new[] { false, true })
        {
            var gate = closed ? new Rect2I(68, 39, 4, 1) : (Rect2I?)null;
            Check(CanReach(map, Vector2I.Zero, new Vector2I(70, 59), gate) != closed,
                "Missing entrance or path around forest");
        }
    }

    private static bool CanReach(TestMap map, Vector2I start, Vector2I target, Rect2I? blocked)
    {
        var reached = new HashSet<Vector2I> { start };
        var queue = new Queue<Vector2I>(reached);
        Vector2I[] directions = [Vector2I.Up, Vector2I.Down, Vector2I.Left, Vector2I.Right];
        while (queue.TryDequeue(out var cell))
        foreach (var direction in directions)
        {
            var next = cell + direction;
            if (blocked is Rect2I barrier && barrier.HasPoint(next)) continue;
            if (map.IsWalkable(next) && reached.Add(next)) queue.Enqueue(next);
        }
        return reached.Contains(target);
    }

    private static void CheckDefenseArea(UnitWorld world, TestMap map)
    {
        var area = BuildingTestMap.DefenseArea;
        Check(area.Size == new Vector2I(10, 10), "Expected a 10x10 defense area");
        for (int y = area.Position.Y; y < area.End.Y; y++)
        {
            Check(map[new Vector2I(area.Position.X - 1, y)] == Terrain.Water &&
                map[new Vector2I(area.End.X, y)] == Terrain.Water,
                "Defense area must have water on both sides");
            for (int x = area.Position.X; x < area.End.X; x++)
            {
                var cell = new Vector2I(x, y);
                Check(map[cell] == Terrain.Dirt && world.CheckPlacement(1, BuildingKind.Wall, cell) == CommandResult.Success,
                    $"Defense cell {cell} must remain an unoccupied buildable mud tile");
            }
        }

        int north = area.Position.Y - 1;
        for (int x = area.Position.X; x < area.End.X; x++)
            Check(map.IsWalkable(new Vector2I(x, north)), "The full north edge must stay open");
        for (int x = 68; x <= 71; x++)
            Check(map.IsWalkable(new Vector2I(x, area.End.Y)) &&
                map.IsWalkable(new Vector2I(x, area.End.Y + 1)),
                "Defense area must connect to the original four-cell passage");

        var start = new Vector2I(70, north - 4);
        var target = area.Position + new Vector2I(5, 5);
        foreach (bool closed in new[] { false, true })
        {
            var gate = closed ? new Rect2I(area.Position.X, north, area.Size.X, 1) : (Rect2I?)null;
            Check(CanReach(map, start, target, gate) != closed,
                "The north edge must be the only route from outside into the defense area");
        }
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }
}
