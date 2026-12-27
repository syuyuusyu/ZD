using Godot;
using System;
using System.Collections.Generic;

// Bake terrain for the current projection. Panning and zooming only move the camera.
public static class TerrainMesh
{
    public static ArrayMesh Build(TestMap map, MapProjection projection)
    {
        var points = new List<Vector2>();
        var colors = new List<Color>();
        var random = new Random(128);
        void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color)
        {
            points.Add(a); points.Add(b); points.Add(c);
            colors.Add(color); colors.Add(color); colors.Add(color);
        }
        void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
        {
            Triangle(a, b, c, color);
            Triangle(a, c, d, color);
        }

        Vector2 u = projection.ToWorld(Vector2.Right);
        Vector2 v = projection.ToWorld(Vector2.Down);
        Color grass = new("829e59"), dirt = new("98805d"), gold = new("94764b"), oil = new("423947");
        Color water = new("317c8a"), rock = new("48534b");
        Color forest = new("496b43"), stone = new("73827f"), iron = new("805b49");
        Color sun = new("c2cd76"), shade = new("506d42"), foam = new("8fd1bb");
        Vector2I[] neighbors = [Vector2I.Up, Vector2I.Right, Vector2I.Down, Vector2I.Left];
        for (int y = 0; y < TestMap.Size; y++)
        for (int x = 0; x < TestMap.Size; x++)
        {
            var cell = new Vector2I(x, y);
            var terrain = map[cell];
            var a = projection.ToWorld(cell);
            var center = a + (u + v) / 2;
            var tint = terrain switch
            {
                Terrain.Water or Terrain.Bridge => water,
                Terrain.Rock => rock,
                Terrain.Forest => forest,
                Terrain.Stone => stone,
                Terrain.Iron => iron,
                Terrain.Dirt => dirt,
                Terrain.Gold => gold,
                Terrain.Oil => oil,
                _ => grass
            };
            float light = 0.95f + 0.05f * MathF.Sin(x * 0.57f + y * 0.31f)
                + 0.045f * MathF.Cos(y * 0.79f) + 0.09f * random.NextSingle();
            tint = (tint * light) with { A = 1 };
            Quad(a, a + u, a + u + v, a + v, tint);
            // Two thin seams expose cell boundaries without drawing each edge twice.
            Quad(a, a + u, a + u + v * 0.032f, a + v * 0.032f, tint.Darkened(0.13f));
            Quad(a, a + v, a + v + u * 0.032f, a + u * 0.032f, tint.Darkened(0.13f));

            // Consume the same random stream per cell so edits do not move distant details.
            bool tuft = random.Next(3) == 0;
            float offsetX = random.NextSingle(), offsetY = random.NextSingle();
            if (terrain == Terrain.Grass)
            {
                if (tuft)
                {
                    var p = a + u * (0.2f + offsetX * 0.6f) + v * (0.2f + offsetY * 0.6f);
                    Triangle(p, p + new Vector2(-4, -5), p + new Vector2(-2, 0), shade);
                    Triangle(p, p + new Vector2(2, -7), p + new Vector2(2, 0), shade);
                    Triangle(p, p + new Vector2(6, -4), p + new Vector2(3, 0), sun);
                }
            }
            else if (terrain == Terrain.Dirt)
            {
                // Distinct bare-earth flecks keep buildable soil readable as terrain.
                for (int fleck = 0; fleck < 3; fleck++)
                {
                    var p = a + u * (0.15f + ((offsetX + fleck * 0.4f) % 1) * 0.62f) +
                        v * (0.18f + ((offsetY + fleck * 0.27f) % 1) * 0.64f);
                    Vector2 span = new(3 + offsetX * 3, 0.6f);
                    Quad(p, p + span, p + span + new Vector2(1, 1), p + new Vector2(1, 1),
                        new Color("ad9472"));
                }
            }
            else if (terrain == Terrain.Forest)
            {
                // Keep the crowns inside each tile so later rows do not cut across them.
                for (int tree = 0; tree < 3; tree++)
                {
                    int side = tree == 0 ? -1 : tree == 1 ? 1 : 0;
                    var p = center + new Vector2(side * (projection.Isometric ? 12 : 9) + offsetX * 3 - 1.5f,
                        tree == 2 ? 9 : 4);
                    float height = (tree == 2 ? 19 : 12) + offsetY * 4;
                    float width = height * 0.42f;
                    Quad(p + new Vector2(-2, 0), p + new Vector2(2, 0), p + new Vector2(2, 4), p + new Vector2(-2, 4), new Color("49372b"));
                    for (int tier = 0; tier < 2; tier++)
                    {
                        var top = p + Vector2.Up * (height * (0.71f + tier * 0.29f));
                        var basePoint = p + Vector2.Up * (tier * height * 0.34f);
                        var span = Vector2.Right * (width * (1 - tier * 0.26f));
                        Triangle(top, basePoint - span, basePoint, tier == 0 ? new Color("377249") : new Color("75a652"));
                        Triangle(top, basePoint, basePoint + span, tier == 0 ? new Color("173e32") : new Color("28583a"));
                    }
                }
            }
            else if (terrain == Terrain.Stone || terrain == Terrain.Iron)
            {
                Color oreBase = terrain == Terrain.Stone ? new Color("788582") : new Color("9a6549");
                Color oreLight = terrain == Terrain.Stone ? new Color("b8c2b2") : new Color("e2a06b");
                Color oreShade = terrain == Terrain.Stone ? new Color("4d5c60") : new Color("573f39");
                for (int chunk = 0; chunk < 3; chunk++)
                {
                    var p = center + new Vector2((chunk - 1) * 10 + offsetX * 5 - 2.5f, chunk == 1 ? -3 : offsetY * 5);
                    float r = chunk == 1 ? 7 + offsetY * 2 : 4 + offsetX * 2;
                    var left = p + new Vector2(-r, 1);
                    var right = p + new Vector2(r, 0);
                    var peak = p + new Vector2(-r * 0.2f, -r);
                    var face = p + new Vector2(r * 0.3f, -1);
                    var foot = p + new Vector2(0, r * 0.7f);
                    Quad(left, peak, p + new Vector2(r * 0.65f, -r * 0.7f), face, oreLight);
                    Triangle(left, face, foot, oreBase.Darkened(0.16f));
                    Quad(face, p + new Vector2(r * 0.65f, -r * 0.7f), right, foot, oreShade);
                }
            }
            else if (terrain == Terrain.Gold)
            {
                for (int nugget = 0; nugget < 3; nugget++)
                {
                    var p = center + new Vector2((nugget - 1) * 8 + offsetX * 4 - 2, offsetY * 5 - 2);
                    float r = 3 + offsetY * 2;
                    var bright = new Color("e7c66e");
                    var shaded = new Color("9b753e");
                    Triangle(p + new Vector2(-r, 1), p + new Vector2(0, -r), p + new Vector2(r, 0), bright);
                    Triangle(p + new Vector2(-r, 1), p + new Vector2(r, 0), p + new Vector2(0, r), shaded);
                }
            }
            else if (terrain == Terrain.Oil)
            {
                var pool = new Color("272331");
                var sheen = new Color("867780");
                var p = a + u * (0.17f + offsetX * 0.16f) + v * (0.28f + offsetY * 0.14f);
                Quad(p - u * 0.1f, p + u * 0.48f, p + u * 0.63f + v * 0.28f, p + v * 0.46f, pool);
                Triangle(p, p + u * 0.35f + v * 0.02f, p + u * 0.15f + v * 0.12f, sheen);
                Triangle(p + v * 0.29f, p + u * 0.43f + v * 0.26f, p + u * 0.21f + v * 0.36f, tint.Lightened(0.2f));
            }
            else if (terrain is Terrain.Water or Terrain.Bridge)
            {
                Vector2[] corners = [a, a + u, a + u + v, a + v];
                for (int i = 0; i < 4; i++)
                {
                    var neighbor = cell + neighbors[i];
                    if (TestMap.Contains(neighbor) && map[neighbor] is Terrain.Water or Terrain.Bridge) continue;
                    var p = corners[i];
                    var q = corners[(i + 1) % 4];
                    var inward = corners[(i + 3) % 4] - p;
                    Quad(p, q, q + inward * 0.18f, p + inward * 0.18f, new Color("53a79b"));
                    Quad(p, q, q + inward * 0.06f, p + inward * 0.06f, foam);
                }
                var ripple = center + new Vector2(offsetX * 14 - 9, offsetY * 13 - 6);
                Triangle(ripple, ripple + new Vector2(12, 0), ripple + new Vector2(5, 1.6f), foam);
            }
            else
            {
                // Low faceted boulders stay inside the footprint used for picking.
                float scale = 0.72f + offsetX * 0.26f;
                var back = center - (u * 0.34f + v * 0.47f) * scale;
                var right = center + (u * 0.46f - v * 0.30f) * scale;
                var front = center + (u * 0.32f + v * 0.45f) * scale;
                var side = center - (u * 0.47f - v * 0.41f) * scale;
                var peak = center + new Vector2(random.Next(-6, 6), random.Next(-6, 2));
                Triangle(back, right, peak, new Color("bec0a2"));
                Triangle(peak, right, front, new Color("747e78"));
                Triangle(peak, front, side, new Color("566366"));
                Triangle(side, back, peak, new Color("98a294"));
            }
            if (terrain == Terrain.Bridge)
            {
                // Planks span the deck, with dark beams along its two sides.
                var wood = new Color("b68a54");
                var beam = new Color("65472e");
                for (int plank = 0; plank < 5; plank++)
                {
                    var p = a + u * (plank * 0.2f + 0.012f) + v * 0.08f;
                    var span = u * 0.176f;
                    var length = v * 0.84f;
                    Quad(p, p + span, p + span + length, p + length,
                        wood.Darkened(plank % 2 == 0 ? 0.05f : 0.16f));
                    Quad(p + v * 0.14f, p + span + v * 0.14f,
                        p + span + v * 0.16f, p + v * 0.16f, wood.Lightened(0.15f));
                }
                foreach (float edge in new[] { 0.04f, 0.88f })
                {
                    var p = a + v * edge;
                    Quad(p, p + u, p + u + v * 0.08f, p + v * 0.08f, beam);
                    Quad(p, p + u, p + u + v * 0.025f, p + v * 0.025f, wood);
                }
            }
        }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = points.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }
}
