using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct WildSpawn(Vector2I Cell, UnitType Type, bool InStandard);

internal static partial class RandomMapGenerator
{
    internal static WildSpawn[] PlaceWildZombies(int seed, Rect2I inner, Terrain[,] cells, bool[,] reached,
        Rect2I town, CooperativeCamps? camps = null)
    {
        // The terrain pass sealed isolated land and left a walkable bypass around
        // every later grove. Check the final terrain too, after all resources and lots.
        var center = inner.GetCenter();
        int near = Math.Max(38, inner.Size.X / 4), middle = inner.Size.X * 2 / 5;
        List<Vector2I>[] bands = [new(), new(), new()];
        var available = new byte[cells.GetLength(0), cells.GetLength(1)];
        for (int y = inner.Position.Y; y < inner.End.Y; y++)
        for (int x = inner.Position.X; x < inner.End.X; x++)
        {
            var cell = new Vector2I(x, y);
            if (!reached[x, y] || !TestMap.IsBuildable(cells[x, y]) || town.HasPoint(cell)) continue;
            // Double coordinates to measure cell centers from the center of the 4x4 HQ.
            int d = camps?.DistanceSquaredFromCell(cell) ?? ((cell - center) * 2 + Vector2I.One).LengthSquared();
            if (d < 4 * CooperativeCamps.SafeRadius * CooperativeCamps.SafeRadius) continue;
            int band = d < 4 * near * near ? 0 : d < 4 * middle * middle ? 1 : 2;
            bands[band].Add(cell);
            available[x, y] = (byte)(band + 1);
        }

        var random = new Random(unchecked(seed * 977 + 521));
        // Highest population: about 20k active zombies at 200x200. Keep the
        // density on larger maps instead of capping the population.
        ReadOnlySpan<int> maximumPercent = [16, 64, 94];
        ReadOnlySpan<int> standardPercent = [1, 3, 6];
        Span<Vector2I> middlePack = stackalloc Vector2I[4];
        Span<int> middleCounts = stackalloc int[3];
        middleCounts.Clear();
        int middleCount = 0;
        if (camps is { Layout: CoopLayout.Separate } split)
        {
            var origin = split.MiddlePackOrigin(seed, inner);
            for (int y = 0; y < 2; y++)
            for (int x = 0; x < 2; x++)
            {
                var cell = origin + new Vector2I(x, y);
                int band = available[cell.X, cell.Y] - 1;
                if (band < 0) continue;
                middlePack[middleCount++] = cell;
                middleCounts[band]++;
            }
        }
        Span<int> quota = stackalloc int[3];
        for (int i = 0; i < bands.Length; i++)
            quota[i] = Math.Max(middleCounts[i], (bands[i].Count * maximumPercent[i] + 50) / 100);
        var spawns = new WildSpawn[quota[0] + quota[1] + quota[2]];
        int written = 0;
        var frontier = new List<Vector2I>();
        for (int band = 0; band < bands.Length; band++)
        {
            var candidates = bands[band];
            int remaining = quota[band];
            // Keep the first packs in each band at standard difficulty. Taking a
            // single prefix of the entire map would leave the outer bands empty.
            int standardEnd = written + Math.Max(middleCounts[band], (candidates.Count * standardPercent[band] + 50) / 100);
            for (int i = 0; i < middleCount; i++)
            {
                var cell = middlePack[i];
                if (available[cell.X, cell.Y] != band + 1) continue;
                available[cell.X, cell.Y] = 0;
                spawns[written++] = new(cell, WildType(band, random.Next(100)), InStandard: true);
                remaining--;
            }
            // Sample without replacement. A blocked pack simply leaves more of
            // this band's quota for later packs, never spilling into a safer band.
            for (int n = candidates.Count; remaining > 0; n--)
            {
                int index = random.Next(n);
                var start = candidates[index];
                candidates[index] = candidates[n - 1];
                if (available[start.X, start.Y] == 0) continue;

                int size = random.Next(100) switch
                {
                    < 40 => 1,
                    < 85 => random.Next(3, 8),
                    _ when band == 0 => random.Next(3, 6),
                    _ => random.Next(12, 23)
                };
                frontier.Clear();
                frontier.Add(start);
                while (size > 0 && remaining > 0 && frontier.Count > 0)
                {
                    int pick = random.Next(frontier.Count);
                    var p = frontier[pick];
                    frontier[pick] = frontier[^1];
                    frontier.RemoveAt(frontier.Count - 1);
                    if (available[p.X, p.Y] != band + 1) continue;
                    available[p.X, p.Y] = 0;
                    spawns[written] = new(p, WildType(band, random.Next(100)), written < standardEnd);
                    written++;
                    remaining--;
                    size--;
                    frontier.Add(p + Vector2I.Left);
                    frontier.Add(p + Vector2I.Right);
                    frontier.Add(p + Vector2I.Up);
                    frontier.Add(p + Vector2I.Down);
                }
            }
        }
        return spawns;
    }

    // Use the final wild population, after the town has claimed its outskirts.
    // Pick the shared standard subset first, then fill only the maximum-tier deficit.
    private static void PlaceWildVaulters(WildSpawn[] spawns, int seed, Rect2I inner, CooperativeCamps? camps)
    {
        var center = inner.GetCenter();
        int outer = inner.Size.X * 2 / 5;
        int[] counts = new int[4];
        List<int>[] candidates = [new(), new(), new(), new()];
        for (int i = 0; i < spawns.Length; i++)
        {
            var spawn = spawns[i];
            int d = camps?.DistanceSquaredFromCell(spawn.Cell) ??
                ((spawn.Cell - center) * 2 + Vector2I.One).LengthSquared();
            if (d <= 4 * 50 * 50) continue;
            int group = (d >= 4 * outer * outer ? 2 : 0) + (spawn.InStandard ? 0 : 1);
            counts[group]++;
            if (spawn.Type is UnitType.Walker or UnitType.Runner) candidates[group].Add(i);
        }

        // A separate stream leaves terrain, pack positions and other special types unchanged.
        var random = new Random(unchecked(seed * 977 + 523));
        for (int band = 0; band < 4; band += 2)
        {
            int percent = band == 0 ? 2 : 15;
            int standard = (counts[band] * percent + 50) / 100;
            int maximum = ((counts[band] + counts[band + 1]) * percent + 50) / 100;
            Replace(candidates[band], standard);
            Replace(candidates[band + 1], maximum - standard);
        }

        void Replace(List<int> pool, int count)
        {
            for (int i = 0; i < count && i < pool.Count; i++)
            {
                int pick = random.Next(i, pool.Count);
                int index = pool[pick];
                pool[pick] = pool[i];
                spawns[index] = spawns[index] with { Type = UnitType.Vaulter };
            }
        }
    }

    private static UnitType WildType(int band, int roll) => band switch
    {
        0 => UnitType.Walker,
        1 => roll < 55 ? UnitType.Walker : roll < 92 ? UnitType.Runner : UnitType.Executive,
        _ => roll switch
        {
            < 20 => UnitType.Walker,
            < 72 => UnitType.Runner,
            < 90 => UnitType.Executive,
            < 96 => UnitType.Chubby,
            < 98 => UnitType.Runner,
            _ => UnitType.Spitter
        }
    };
}
