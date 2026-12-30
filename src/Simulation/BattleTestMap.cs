using Godot;
using System;
using System.Collections.Generic;

internal static class BattleTestMap
{
    private const int Size = 200;
    private const int Horde = 10_000;
    internal const int Capacity = 32 * 32;
    internal static readonly Rect2I Deployment = new(0, Size - 40, 40, 40);

    internal static UnitWorld Create(int seed, UnitRules rules, IReadOnlyDictionary<UnitType, int> forces,
        out TestMap map)
    {
        int count = 0;
        foreach (var (type, amount) in forces)
        {
            if (rules.For(type) is not { IsZombie: false } || amount < 0 || amount > Capacity - count)
                throw new ArgumentOutOfRangeException(nameof(forces));
            count += amount;
        }
        if (count == 0) throw new ArgumentOutOfRangeException(nameof(forces));

        map = new TestMap(Generate(seed));
        var world = new UnitWorld(map, rules: rules);
        int columns = Mathf.CeilToInt(Mathf.Sqrt(count));
        int rows = (count + columns - 1) / columns;
        var first = Deployment.GetCenter() - new Vector2I(columns / 2, rows / 2);
        int slot = 0;
        // Stable grouping regardless of the order in which the player edited the fields.
        foreach (var type in Enum.GetValues<UnitType>())
        for (int i = 0; i < forces.GetValueOrDefault(type); i++, slot++)
        {
            var cell = first + new Vector2I(slot % columns, slot / columns);
            world.Spawn(1, (Vector2)cell + Vector2.One / 2, type);
        }
        Populate(world, map, new Random(seed ^ 0x5A44));
        return world;
    }

    private static MapLayout Generate(int seed)
    {
        var random = new Random(seed);
        var cells = new Terrain[Size, Size];
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
            cells[x, y] = Terrain.Dirt;

        // Scatter irregular patches, keeping two-cell corridors between neighboring sectors.
        for (int top = 0; top < Size; top += 20)
        for (int left = 0; left < Size; left += 20)
        {
            if (Deployment.HasPoint(new Vector2I(left, top))) continue;
            void Patch(Terrain tile, int length, int width)
            {
                int cx = left + random.Next(4, 16), cy = top + random.Next(4, 16);
                double angle = random.NextDouble() * Math.PI;
                var (sin, cos) = Math.SinCos(angle);
                for (int y = top + 1; y < top + 19; y++)
                for (int x = left + 1; x < left + 19; x++)
                {
                    double u = ((x - cx) * cos + (y - cy) * sin) / length;
                    double v = ((y - cy) * cos - (x - cx) * sin) / width;
                    if (u * u + v * v < 0.82 + 0.36 * random.NextDouble()) cells[x, y] = tile;
                }
            }
            Patch(Terrain.Grass, random.Next(5, 12), random.Next(3, 7));
            Patch(random.Next(3) == 0 ? Terrain.Water : Terrain.Rock, random.Next(5, 11), random.Next(2, 6));
            Patch(Terrain.Forest, random.Next(3, 7), random.Next(1, 3));
            ReadOnlySpan<Terrain> ores = [Terrain.Stone, Terrain.Iron, Terrain.Gold, Terrain.Oil];
            Patch(ores[random.Next(ores.Length)], 2, 1);
        }
        // Only dirt accepts landmarks or wreckage. Keep the entire staging area clear.
        for (int y = Deployment.Position.Y; y < Size; y++)
        for (int x = 0; x < Deployment.End.X; x++)
            cells[x, y] = Terrain.Grass;
        var sites = MapSites.Generate(cells, seed, extraRuins: 16);
        sites.PlaceBattleWrecks(cells, seed);
        sites.Stamp(cells);
        return new MapLayout(seed, cells, sites);
    }

    private static void Populate(UnitWorld world, TestMap map, Random random)
    {
        var grid = new GridNavigation(map);
        int region = grid.Region(Deployment.GetCenter());
        var candidates = new List<Vector2I>(Size * Size);
        var safe = Deployment.Grow(9);
        for (int y = 0; y < Size; y++)
        for (int x = 0; x < Size; x++)
        {
            var cell = new Vector2I(x, y);
            if (!safe.HasPoint(cell) && grid.Region(cell) == region) candidates.Add(cell);
        }
        var spawns = candidates.ToArray();
        random.Shuffle(spawns);

        int giants = random.Next(8, 10), beasts = random.Next(10, 20);
        var occupied = new HashSet<Vector2I>();
        foreach (var cell in spawns)
        {
            // An integer vertex is the center of a giant's four cells.
            Vector2I[] footprint = [cell, cell + Vector2I.Left, cell + Vector2I.Up, cell - Vector2I.One];
            if (!world.CanStandWide(cell) || occupied.Overlaps(footprint)) continue;
            world.SpawnZombie(cell, type: UnitType.Giant);
            occupied.UnionWith(footprint);
            if (world.ZombieCount == giants) break;
        }
        foreach (var cell in spawns)
        {
            if (occupied.Contains(cell)) continue;
            var type = world.ZombieCount < giants + beasts ? UnitType.Behemoth : random.Next(100) switch
            {
                < 50 => UnitType.Walker, < 82 => UnitType.Runner, < 90 => UnitType.Executive,
                < 95 => UnitType.Chubby, < 98 => UnitType.Vaulter, _ => UnitType.Spitter
            };
            world.SpawnZombie((Vector2)cell + Vector2.One / 2, type: type);
            if (world.ZombieCount == Horde) return;
        }
        throw new InvalidOperationException("Not enough reachable spawn cells.");
    }
}
