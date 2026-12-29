using Godot;
using System.Collections.Generic;

// Single-player building trial. The optional guide and the build-all command
// use the same origins as the terrain, with normal placement validation.
internal static class BuildingTestMap
{
    private static readonly (Terrain Ore, Vector2I Origin)[] Mines =
    [
        (Terrain.Stone, new(81, 42)), (Terrain.Iron, new(81, 50)), (Terrain.Gold, new(81, 58))
    ];
    private static readonly Vector2I[] Logging = [new(38, 45), new(38, 79), new(88, 46), new(88, 80)];
    internal static readonly Vector2I[] OilSites = [new(84, 68), new(84, 74)];
    internal static readonly Rect2I DefenseArea = new(65, 25, 10, 10);
    internal static readonly MapSites Ruins = MapSites.Trial();
    internal static readonly IReadOnlyList<(BuildingKind Kind, Vector2I Origin)> Sites = Plan();

    internal static UnitWorld CreateEconomy(UnitRules rules, out TestMap map)
    {
        map = new TestMap { BuildingTrial = true };
        var world = new UnitWorld(map, rules: rules);
        world.StartDeveloperTrial();
        return world;
    }

    internal static UnitWorld Create(UnitRules rules, out TestMap map)
    {
        var grid = rules.PowerGrid with { HeadquartersRadius = UnitRules.MaxPowerRadius };
        var world = CreateEconomy(rules.WithPowerGrid(grid), out map);
        world.SetFreeBuild(true);
        world.SetInstantProduction(true);
        world.UnlockDeveloperTech();
        world.FillDeveloperStock();
        return world;
    }

    // Snapshot the actual saved terrain, keeping the camp and northern approach free of large props.
    internal static MapLayout Describe(TestMap map)
    {
        const int size = TestMap.Size;
        var cells = new Terrain[size, size];
        var lots = new bool[size, size];
        var front = DefenseArea.Grow(2);
        bool complete = true;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var cell = cells[x, y] = map[new Vector2I(x, y)];
            if (Ruins.IsBlocked(x, y) && cell != Terrain.Rock) complete = false;
            bool camp = x is >= 33 and <= 94 && y is >= 33 and <= 94;
            bool approach = x >= front.Position.X && x < front.End.X && y < front.End.Y;
            lots[x, y] = cell == Terrain.Grass && !camp && !approach;
        }
        // Earlier saves have open ground where the current trial has solid footprints.
        return new MapLayout(731, cells, complete ? Ruins : MapSites.Empty, lots);
    }

    internal static void Paint(Terrain[,] terrain)
    {
        void Fill(int x, int y, int width, int height, Terrain tile)
        {
            for (int j = y; j < y + height; j++)
            for (int i = x; i < x + width; i++)
                terrain[i, j] = tile;
        }

        // Keep all four spawn fronts outside the ring, connected around its perimeter.
        Fill(0, 0, TestMap.Size, TestMap.Size, Terrain.Grass);
        Fill(35, 35, 58, 58, Terrain.Forest);
        Fill(40, 40, 48, 48, Terrain.Grass);
        Fill(68, 35, 4, 25, Terrain.Dirt);
        // Leave the northern frontage open and join the rear to the forest passage.
        var area = DefenseArea;
        const int moat = 5;
        Fill(area.Position.X - moat, area.Position.Y, moat, area.Size.Y, Terrain.Water);
        Fill(area.Position.X, area.Position.Y, area.Size.X, area.Size.Y, Terrain.Dirt);
        Fill(area.End.X, area.Position.Y, moat, area.Size.Y, Terrain.Water);
        Fill(40, 65, 48, 2, Terrain.Dirt);
        Fill(65, 40, 1, 48, Terrain.Dirt);
        Fill(79, 40, 1, 25, Terrain.Dirt);
        Fill(66, 72, 22, 1, Terrain.Dirt);
        Fill(66, 78, 22, 1, Terrain.Dirt);
        Fill(41, 45, 24, 1, Terrain.Dirt);
        Fill(41, 50, 24, 5, Terrain.Dirt);
        Fill(41, 59, 24, 1, Terrain.Dirt);
        Fill(78, 81, 5, 5, Terrain.Water);

        foreach (var p in Logging) Fill(p.X, p.Y, 2, 2, Terrain.Dirt);
        foreach (var (ore, p) in Mines)
        {
            Fill(p.X, p.Y, 6, 6, ore);
            Fill(p.X + 2, p.Y + 2, 2, 2, Terrain.Dirt);
        }
        foreach (var p in OilSites) Fill(p.X, p.Y, 2, 2, Terrain.Oil);
        Ruins.Stamp(terrain);
    }

    private static List<(BuildingKind, Vector2I)> Plan()
    {
        var sites = new List<(BuildingKind, Vector2I)>();
        void Site(BuildingKind kind, int x, int y) => sites.Add((kind, new(x, y)));

        foreach (var p in Logging) sites.Add((BuildingKind.Sawmill, p));
        foreach (var (ore, p) in Mines)
            sites.Add((ore == Terrain.Gold ? BuildingKind.AdvancedQuarry : BuildingKind.Quarry, p + new Vector2I(2, 2)));
        foreach (var p in OilSites) sites.Add((BuildingKind.OilPlatform, p));
        for (int y = 70; y <= 82; y += 6)
        for (int x = 43; x <= 61; x += 6)
            Site(x == 61 && y == 82 ? BuildingKind.AdvancedFarm : BuildingKind.Farm, x, y);

        // Four pairs of rows. A five-cell central aisle fits both 3x3 services.
        foreach (int y in new[] { 41, 46, 55, 60 })
        for (int row = 0; row < 2; row++)
        for (int x = 41; x <= 63; x += 2)
            Site(BuildingKind.Tent, x, y + row * 2);
        Site(BuildingKind.Market, 50, 51);
        Site(BuildingKind.Bank, 54, 51);

        Site(BuildingKind.Workshop, 67, 68);
        Site(BuildingKind.StoneWorkshop, 72, 68);
        Site(BuildingKind.Foundry, 78, 68);
        Site(BuildingKind.PowerPlant, 67, 74);
        Site(BuildingKind.Barracks, 72, 74);
        Site(BuildingKind.EngineeringCenter, 77, 74);
        Site(BuildingKind.Warehouse, 67, 80);
        Site(BuildingKind.Fisher, 80, 80);
        Site(BuildingKind.Hunter, 85, 85);
        for (int y = 43; y <= 59; y += 8)
            Site(BuildingKind.Mill, 76, y);
        Site(BuildingKind.AdvancedMill, 74, 82);
        // Staff housing along the eastern service road keeps the full layout productive.
        for (int y = 46; y <= 56; y += 2)
            Site(y < 52 ? BuildingKind.Cottage : BuildingKind.StoneHouse, 73, y);
        Site(BuildingKind.PowerPlant, 76, 46);
        Site(BuildingKind.Relay, 66, 57);
        Site(BuildingKind.Tower, 66, 42);
        Site(BuildingKind.Tower, 72, 42);
        for (int x = 65; x <= 74; x++)
            if (x < 68 || x > 71) Site(BuildingKind.Wall, x, 40);
        return sites;
    }
}
