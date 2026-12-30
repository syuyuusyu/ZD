using Godot;
using System.Collections.Generic;

internal sealed class CityTheme : MapTheme
{
    private const string Art = "res://assets/terrain/city/";
    internal override string Title => "末日城市 · 折楼河湾";
    internal override string ViewLabels => "1 全景   2 连廊   3 商铺   4 车站   0 河湾";

    internal override TerrainLayer Build(MapLayout layout, MapProjection projection)
    {
        int extent = layout.Extent;
        var surface = new ShaderMaterial { Shader = GD.Load<Shader>(Art + "terrain.gdshader") };
        var sites = layout.Sites;
        surface.SetShaderParameter("road", new Vector4(sites.RoadStart.X, sites.RoadStart.Y,
            sites.RoadEnd.X, sites.RoadEnd.Y) + Vector4.One * 0.5f);
        surface.SetShaderParameter("fronts", new Vector4(sites.SmallRoadside.X, sites.SmallRoadside.Y,
            sites.LargeRoadside.X, sites.LargeRoadside.Y) + Vector4.One * 0.5f);
        foreach (var name in new[] { "paving", "canal", "slabs", "asphalt" })
            surface.SetShaderParameter(name, GD.Load<Texture2D>(Art + name + ".png"));
        var wind = new ShaderMaterial { Shader = GD.Load<Shader>(Art + "wind.gdshader") };
        var layer = TerrainLayer.Create(layout, projection, "City", surface, wind);
        AddBlocks(layer.Details, layout, projection);
        var props = new CityDetails(layout, projection);
        var gallery = GD.Load<Texture2D>(Art + "gallery.png");
        var terminal = GD.Load<Texture2D>(Art + "terminal.png");
        var shop = GD.Load<Texture2D>(Art + "shop.png");
        var lots = new Dictionary<(int, int), MapSites.Area>();
        foreach (var footprint in sites.Footprints) lots.Add(footprint.Center, footprint);
        layer.Details.Draw += () =>
        {
            for (int row = 0; row < (projection.Isometric ? 2 * extent - 1 : extent); row++)
            for (int x = 0; x < extent; x++)
            {
                int y = projection.Isometric ? row - x : row;
                if ((uint)y >= extent) continue;
                Vector2 feet = projection.ToWorld(new Vector2(x + 0.5f, y + 0.5f));
                if (!lots.TryGetValue((x, y), out var area))
                {
                    props.Draw(layer.Details, x, y, feet);
                    continue;
                }

                // Sprite bounds include transparent margins. Align the painted base, not the canvas.
                bool span = area.Width != area.Height;
                bool small = area.Width == 3 && !span;
                var sprite = span ? gallery : small ? shop : terminal;
                bool flip = span ? area.Width < area.Height : sites.RoadStart.X == sites.RoadEnd.X;
                float width = (area.Width + area.Height) * 32f;
                Vector2 size = span ? new Vector2(width, width * 0.60f)
                    : small ? new Vector2(width / 0.63f, width * 0.74f)
                    : new Vector2(width / 0.82f, width * 0.66f);
                float anchor = span ? 0.546f : small ? 0.70f : 0.625f;
                if (!projection.Isometric)
                {
                    size *= span ? new Vector2(1.04f, 0.83f) : Vector2.One * 0.71f;
                    anchor = span ? 0.50f : 0.55f;
                }
                float angle = !projection.Isometric && span ? (flip ? -1.18f : -0.36f) : 0;
                layer.Details.DrawSetTransform(feet, angle, new Vector2(flip ? -1 : 1, 1));
                layer.Details.DrawTextureRect(sprite, new Rect2(-size * new Vector2(0.5f, anchor), size), false);
                layer.Details.DrawSetTransform(Vector2.Zero);
            }
        };
        return layer;
    }

    // Build one ordered mesh. Adjacent cells share the same lifted corner positions
    // and continuous roof UVs. Only outward-facing edges receive a facade.
    private static void AddBlocks(Node2D details, MapLayout layout, MapProjection projection)
    {
        int extent = layout.Extent;
        bool Block(int x, int y) => (uint)x < extent && (uint)y < extent &&
            layout[x, y] == Terrain.Rock && !layout.Sites.IsBlocked(x, y);
        if (layout.ObstacleCount == layout.Sites.BlockedCount) return;
        var vertices = new List<Vector2>();
        var uv = new List<Vector2>();
        var colors = new List<Color>();
        var indices = new List<int>();
        var random = new System.Random(layout.Seed ^ 0x43B1);
        var lift = new float[extent + 1, extent + 1];
        for (int y = 0; y <= extent; y++)
        for (int x = 0; x <= extent; x++)
        {
            // Recede at the rear lip to leave the lane behind the block visible.
            float depth = !Block(x - 1, y - 1) ? 15 : !Block(x - 2, y - 2) ? 31 : 43;
            float variation = 4 * Mathf.Sin(x * 0.73f + y * 0.52f) + random.Next(-3, 4);
            lift[x, y] = projection.Isometric ? depth + variation : 0;
        }

        void Vertex(Vector2 position, Vector2 tex, Color color)
        {
            vertices.Add(position);
            uv.Add(tex);
            colors.Add(color);
        }

        void Quad()
        {
            int i = vertices.Count - 4;
            indices.Add(i); indices.Add(i + 1); indices.Add(i + 2);
            indices.Add(i); indices.Add(i + 2); indices.Add(i + 3);
        }

        Vector2 Ground(int x, int y) => projection.ToWorld(new Vector2(x, y));
        Vector2 Roof(int x, int y) => Ground(x, y) + Vector2.Up * lift[x, y];

        void Corner(int x, int y)
        {
            Vertex(Roof(x, y), new Vector2(x, y) / 7f, Colors.White);
        }

        void Wall(int x, int y, int dx, int dy)
        {
            int along = dx == 1 ? x : y;
            int across = dx == 1 ? y : x;
            // Alternate complete bays in a run. A short return gets a brick end wall.
            int bays = 1;
            for (int sign = -1; sign <= 1; sign += 2)
                if (Block(x - dy + sign * dx, y - dx + sign * dy) &&
                    !Block(x + sign * dx, y + sign * dy)) bays++;
            int strip = bays == 1 ? 0 : (across + along / 8) % 3;
            int count = strip == 0 ? 6 : 4;
            float start = (along % count) / (float)count;
            float end = start + 1f / count;
            float top = (strip + 0.02f) / 3f, bottom = (strip + 0.98f) / 3f;
            var tint = new Color(dx == 1 ? 0.98f : 0.71f, 0, 0);
            Vertex(Roof(x, y), new Vector2(start, top), tint);
            Vertex(Roof(x + dx, y + dy), new Vector2(end, top), tint);
            Vertex(Ground(x + dx, y + dy), new Vector2(end, bottom), tint);
            Vertex(Ground(x, y), new Vector2(start, bottom), tint);
            Quad();
        }

        for (int row = 0; row < 2 * extent - 1; row++)
        for (int x = Mathf.Max(0, row - extent + 1); x <= Mathf.Min(row, extent - 1); x++)
        {
            int y = row - x;
            if (!Block(x, y)) continue;
            Corner(x, y);
            Corner(x + 1, y);
            Corner(x + 1, y + 1);
            Corner(x, y + 1);
            Quad();
            if (!projection.Isometric) continue;
            if (!Block(x, y + 1)) Wall(x, y + 1, 1, 0);
            if (!Block(x + 1, y)) Wall(x + 1, y, 0, 1);
        }

        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = colors.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        var material = new ShaderMaterial { Shader = GD.Load<Shader>(Art + "blocks.gdshader") };
        material.SetShaderParameter("slabs", GD.Load<Texture2D>(Art + "slabs.png"));
        material.SetShaderParameter("facades", GD.Load<Texture2D>(Art + "facades.png"));
        details.AddChild(new MeshInstance2D { Mesh = mesh, Material = material, ShowBehindParent = true });
    }
}
