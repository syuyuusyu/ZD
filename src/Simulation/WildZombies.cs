using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct WildSpawn(Vector2I Cell, UnitType Type, bool InStandard);

internal static partial class RandomMapGenerator
{
    internal static WildSpawn[] PlaceWildZombies(int seed, Rect2I inner, Terrain[,] cells, bool[,] reached,
        Rect2I town)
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
            int d = ((cell - center) * 2 + Vector2I.One).LengthSquared();
            if (d < 4 * 26 * 26) continue;
            int band = d < 4 * near * near ? 0 : d < 4 * middle * middle ? 1 : 2;
            bands[band].Add(cell);
            available[x, y] = (byte)(band + 1);
        }

        var random = new Random(unchecked(seed * 977 + 521));
        // Highest population: about 20k active zombies at 200x200. Keep the
        // density on larger maps instead of capping the population.
        ReadOnlySpan<int> maximumPercent = [16, 64, 94];
        ReadOnlySpan<int> standardPercent = [1, 3, 6];
        Span<int> quota = stackalloc int[3];
        for (int i = 0; i < bands.Length; i++)
            quota[i] = (bands[i].Count * maximumPercent[i] + 50) / 100;
        var spawns = new WildSpawn[quota[0] + quota[1] + quota[2]];
        int written = 0;
        var frontier = new List<Vector2I>();
        for (int band = 0; band < bands.Length; band++)
        {
            var candidates = bands[band];
            int remaining = quota[band];
            // Keep the first packs in each band at standard difficulty. Taking a
            // single prefix of the entire map would leave the outer bands empty.
            int standardEnd = written + (candidates.Count * standardPercent[band] + 50) / 100;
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
            < 98 => UnitType.Vaulter,
            _ => UnitType.Spitter
        }
    };
}
