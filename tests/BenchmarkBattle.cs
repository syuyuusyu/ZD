using Godot;
using System;
using System.Collections.Generic;

// Test-only setup bypasses construction costs and time without changing combat rules.
public sealed partial class UnitWorld
{
    internal static UnitType FinalWaveType(int index) => Waves[^1].TypeAt(index);
    internal void ResetBenchmarkFields()
    {
        _assaultFields.Clear();
        ResetWideFields();
    }

    internal Building AddBenchmarkTower(Vector2I origin)
    {
        var tower = new Building(checked(++_lastEntityId), 1, BuildingDefinition.Tower, origin)
        {
            ProgressTicks = BuildingDefinition.Tower.BuildTicks
        };
        _buildings.Add(tower.Id, tower);
        _map.SetBuilding(origin, tower.Definition.Size, tower.Id, Tick);
        return tower;
    }

    internal bool BenchmarkCanSee(Building tower, Vector2 point) =>
        CanFireThrough(tower.Center, point, tower.Id, blocksOnWalls: false);
}

internal static class BenchmarkBattle
{
    internal static void Towers(UnitWorld world, TestMap map)
    {
        var towers = new List<Building>();
        for (int y = 0; y < 10; y++)
        for (int x = 0; x < 10; x++)
        {
            var nominal = new Vector2I(6 + 12 * x, 6 + 12 * y);
            Vector2I? origin = null;
            for (int radius = 0; radius <= 16 && origin == null; radius++)
            for (int dy = -radius; dy <= radius && origin == null; dy++)
            for (int dx = -radius; dx <= radius; dx++)
            {
                if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != radius) continue;
                var cell = nominal + new Vector2I(dx, dy);
                if (TowerFits(map, cell)) { origin = cell; break; }
            }
            if (origin == null) throw new InvalidOperationException("No tower location");
            towers.Add(world.AddBenchmarkTower(origin.Value));
        }

        foreach (var tower in towers)
        {
            var candidates = new List<Vector2>();
            var center = (Vector2I)tower.Center;
            for (int dy = -8; dy <= 8; dy++)
            for (int dx = -8; dx <= 8; dx++)
            {
                var cell = center + new Vector2I(dx, dy);
                var point = (Vector2)cell + Vector2.One * 0.5f;
                float distance = point.DistanceSquaredTo(tower.Center);
                if (!map.IsWalkable(cell) || distance < 36 || distance > 64 ||
                    !world.BenchmarkCanSee(tower, point)) continue;
                candidates.Add(point);
            }
            // If terrain limits the outer ring, include the inner part of the range.
            if (candidates.Count < 50)
                for (int dy = -5; dy <= 5; dy++)
                for (int dx = -5; dx <= 5; dx++)
                {
                    var cell = center + new Vector2I(dx, dy);
                    var point = (Vector2)cell + Vector2.One * 0.5f;
                    float distance = point.DistanceSquaredTo(tower.Center);
                    if (distance >= 9 && distance < 36 && map.IsWalkable(cell) &&
                        world.BenchmarkCanSee(tower, point)) candidates.Add(point);
                }
            if (candidates.Count == 0) throw new InvalidOperationException("No tower targets");
            candidates.Sort((a, b) => (a - tower.Center).Angle().CompareTo((b - tower.Center).Angle()));
            for (int i = 0; i < 50; i++) world.SpawnZombie(candidates[i * candidates.Count / 50]);
        }
    }

    private static bool TowerFits(TestMap map, Vector2I origin)
    {
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 2; x++)
        {
            var cell = origin + new Vector2I(x, y);
            if (!TestMap.Contains(cell) || map[cell] != Terrain.Grass || map.BuildingAt(cell) != 0)
                return false;
        }
        return true;
    }

    // Visit cells in a fixed permutation, skipping blocked terrain.
    private static IEnumerable<Vector2> Positions(TestMap map)
    {
        const int cells = TestMap.Size * TestMap.Size;
        for (int i = 0; i < cells; i++)
        {
            int index = i * 4051 % cells;
            var cell = new Vector2I(index % TestMap.Size, index / TestMap.Size);
            if (map.IsWalkable(cell)) yield return (Vector2)cell + Vector2.One * 0.5f;
        }
    }

    internal const int NoiseRadius = 12;

    internal static void Noise(UnitWorld world, TestMap map, int sources, bool mixed = false)
    {
        if (sources is not (1 or 8 or 32)) throw new ArgumentOutOfRangeException(nameof(sources));
        int count = 0;
        foreach (var point in Positions(map))
        {
            var type = mixed ? (count % 10) switch
            {
                0 => UnitType.Behemoth,
                1 => UnitType.Giant,
                _ => UnitType.Runner
            } : UnitType.Runner;
            if (type == UnitType.Giant && !world.CanStandWide(point)) continue;
            world.SpawnZombie(point, type: type);
            if (++count == (mixed ? 10000 : 5000)) return;
        }
        throw new InvalidOperationException("Insufficient walkable cells");
    }

    internal static void Emit(UnitWorld world, int sources)
    {
        if (sources == 1)
        {
            world.EmitNoise(-1, new Vector2(64.5f, 82.5f), NoiseRadius);
            return;
        }
        if (sources is not (8 or 32)) throw new ArgumentOutOfRangeException(nameof(sources));
        int columns = sources == 8 ? 4 : 8;
        int rows = sources / columns;
        for (int y = 0; y < rows; y++)
        for (int x = 0; x < columns; x++)
            world.EmitNoise(-(y * columns + x + 1),
                new Vector2((x + 0.5f) * TestMap.Size / columns, (y + 0.5f) * TestMap.Size / rows), NoiseRadius);
    }

    internal static void Deaths(UnitWorld world, TestMap map)
    {
        var positions = new List<Vector2>();
        foreach (var point in Positions(map))
        {
            positions.Add(point);
            if (positions.Count == 1000) break;
        }
        if (positions.Count != 1000) throw new InvalidOperationException("Insufficient walkable cells");
        // Soldiers receive lower IDs and each has a unique zombie at zero distance.
        foreach (var point in positions) world.Spawn(1, point);
        foreach (var point in positions) world.SpawnZombie(point).Health = 1;
    }
}
