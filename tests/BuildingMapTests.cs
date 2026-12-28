using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class BuildingMapTests : Node
{
    public override void _Ready()
    {
        try
        {
            var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            game.RulesPath = $"user://map-test-{Guid.NewGuid():N}.json";
            AddChild(game);
            ((Button)game.FindChild("BuildingTrial", true, false)).EmitSignal(Button.SignalName.Pressed);
            var world = game.World;
            var buildingView = game.GetNode<BuildingView>("Buildings");
            foreach (var kind in Enum.GetValues<BuildingKind>().Where(kind =>
                         kind is not (BuildingKind.Wall or BuildingKind.Tower or BuildingKind.WoodWatchtower or
                             BuildingKind.StoneWatchtower or BuildingKind.WoodGate or BuildingKind.StoneGate)))
            {
                var sprite = buildingView.SpriteFor(kind);
                Check(sprite != null && sprite.GetWidth() > 0 && sprite.GetHeight() > 0,
                    $"Missing or empty isometric sprite for {kind}");
            }
            Check(world.DeveloperEnabled && world.FreeBuild && world.InstantProduction && world.Buildings.Count == 1,
                "Expected an empty building trial with headquarters");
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
            Check(world.Buildings.Values.Select(b => b.Definition.Kind).Distinct().Count() ==
                Enum.GetValues<BuildingKind>().Length - 4, "Missing non-defensive building type");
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
            GD.Print($"ZD_BUILDING_MAP_OK buildings={restored.Buildings.Count} tents={tents.Length} farms={farms.Length}");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr($"ZD_BUILDING_MAP_FAILED {error}");
            GetTree().Quit(1);
        }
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
