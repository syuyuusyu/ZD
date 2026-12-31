using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct CooperativeCamps(CoopLayout Layout, Vector2I First, Vector2I Second, int Rotation)
{
    internal const int SafeRadius = 26;
    private const int CampRadius = 17;

    internal static CooperativeCamps Create(int seed, int side, CoopLayout layout)
    {
        int rotation = (int)(unchecked((uint)seed * 2654435761u) >> 30);
        var axis = rotation switch
        {
            0 => Vector2I.Right, 1 => Vector2I.Down, 2 => Vector2I.Left, _ => Vector2I.Up
        };
        int distance = layout == CoopLayout.Shared ? 18 : (side + 1) / 2;
        var center = Vector2I.One * (side / 2 + RandomMapGenerator.Margin);
        return new(layout, center - axis * (distance / 2), center + axis * (distance - distance / 2), rotation);
    }

    internal bool ProtectsTerrain(Vector2I cell, int mapCenter) =>
        Around(First, CampRadius).HasPoint(cell) || Around(Second, CampRadius).HasPoint(cell) ||
        Math.Abs(cell.X - mapCenter) <= 2 || Math.Abs(cell.Y - mapCenter) <= 2;

    internal int DistanceSquaredFromCell(Vector2I cell) => Math.Min(
        ((cell - First) * 2 + Vector2I.One).LengthSquared(),
        ((cell - Second) * 2 + Vector2I.One).LengthSquared());

    internal void PlaceResources(Terrain[,] cells, int seed)
    {
        var rotation = Rotation;
        uint variation = unchecked((uint)seed * 2246822519u) >> 23;
        bool mirror = (variation & 1) != 0;
        int woodOffset = (int)((variation >> 1) % 3) - 1;
        int oreOffset = (int)((variation >> 3) % 3) - 1;
        int waterOffset = (int)((variation >> 5) % 3) - 1;
        int meadowOffset = (int)((variation >> 7) % 3) - 1;
        foreach (var center in new[] { First, Second })
        {
            // Each camp can fit its sawmill and quarry beside these banks within
            // its own power radius. The lake has a grass shore for the fisher.
            Paint(center, Terrain.Forest, -8, -7 + woodOffset, ".###.", "#####", "#####", ".####");
            Paint(center, Terrain.Stone, 3, -8 + oreOffset, ".####", "#####", "#####");
            Paint(center, Terrain.Iron, 4, -5 + oreOffset, "####", "####", ".###");
            Paint(center, Terrain.Oil, -1, -11, "##", "##");
            Paint(center, Terrain.Water, -8, 4 + waterOffset, ".###", "####", "####", ".###");
            Paint(center, Terrain.Grass, -4, 4 + waterOffset, "##", "##", "##", "##");
            Paint(center, Terrain.Grass, -2, 5 + meadowOffset, "######", "######", "######", "######",
                "######", "######", ".####.");
            Paint(center, Terrain.Gold, 6, 4 + oreOffset, "##", "##", ".#");
        }

        void Paint(Vector2I center, Terrain terrain, int startX, int startY, params string[] rows)
        {
            for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
            {
                if (rows[y][x] != '#') continue;
                int u = startX + x, v = startY + y;
                if (mirror) u = -u - 1;
                for (int i = 0; i < rotation; i++) (u, v) = (-v - 1, u);
                cells[center.X + u, center.Y + v] = terrain;
            }
        }
    }

    internal Vector2I MiddlePackOrigin(int seed, Rect2I area)
    {
        int offset = (int)(unchecked((uint)seed * 2654435761u) % 3) - 1;
        var across = (Rotation & 1) == 0 ? Vector2I.Down : Vector2I.Right;
        return area.GetCenter() + across * offset;
    }

    // Check the finished terrain, including the space occupied by both bases and
    // the town lots. The same reachability mask is then used to place wild units.
    internal bool CheckConnections(Terrain[,] cells, Rect2I area, DoomTownLayout town, bool[,] reached)
    {
        int extent = cells.GetLength(0);
        var firstBase = Around(First, 2);
        var secondBase = Around(Second, 2);
        var firstSpawn = First + Vector2I.Down * 2;
        var secondSpawn = Second + Vector2I.Down * 2;
        var blocked = new bool[extent, extent];
        foreach (var lot in town.Lots)
        {
            int size = DoomRules.Size(lot.Kind);
            for (int y = lot.Origin.Y; y < lot.Origin.Y + size; y++)
            for (int x = lot.Origin.X; x < lot.Origin.X + size; x++)
                blocked[x, y] = true;
        }

        Array.Clear(reached);
        var queue = new Queue<Vector2I>();
        Visit(firstSpawn);
        int edges = 0;
        while (queue.TryDequeue(out var cell))
        {
            if (cell.Y == area.Position.Y - 1) edges |= 1;
            if (cell.X == area.End.X) edges |= 2;
            if (cell.Y == area.End.Y) edges |= 4;
            if (cell.X == area.Position.X - 1) edges |= 8;
            Visit(cell + Vector2I.Left);
            Visit(cell + Vector2I.Right);
            Visit(cell + Vector2I.Up);
            Visit(cell + Vector2I.Down);
        }

        if (edges != 15 || !reached[secondSpawn.X, secondSpawn.Y]) return false;
        foreach (var center in new[] { First, Second })
        {
            for (int y = -2; y < 2; y++)
            for (int x = -2; x < 2; x++)
                if (!TestMap.IsBuildable(cells[center.X + x, center.Y + y])) return false;
            for (int x = -2; x < 2; x++)
                if (!reached[center.X + x, center.Y + 3]) return false;
        }
        return true;

        void Visit(Vector2I cell)
        {
            int x = cell.X, y = cell.Y;
            if ((uint)x >= extent || (uint)y >= extent || reached[x, y] || blocked[x, y] ||
                firstBase.HasPoint(cell) || secondBase.HasPoint(cell) ||
                cells[x, y] is not (Terrain.Grass or Terrain.Dirt or Terrain.Bridge or Terrain.Stone or
                    Terrain.Iron or Terrain.Gold or Terrain.Oil)) return;
            reached[x, y] = true;
            queue.Enqueue(cell);
        }
    }

    private static Rect2I Around(Vector2I center, int radius) =>
        new(center - Vector2I.One * radius, Vector2I.One * (radius * 2));
}
