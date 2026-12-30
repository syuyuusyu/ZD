using Godot;

// Shared grid, projection and display controls. Only the theme knows the artwork.
public partial class TerrainLayer : Polygon2D
{
    private static readonly StringName MotionTime = "motion_time";
    private ShaderMaterial _surface;
    private ShaderMaterial _detailMaterial;
    internal Node2D Details { get; private set; }
    // Built once per projection. UnitView interleaves these with sorted actor feet.
    internal readonly System.Collections.Generic.List<(Vector2 Feet, System.Action<Node2D> Draw)> Landmarks = new();

    internal void SetTime(float seconds)
    {
        _surface.SetShaderParameter(MotionTime, seconds);
        _detailMaterial?.SetShaderParameter(MotionTime, seconds);
    }

    internal void SetGrid(bool visible)
    {
        _surface.SetShaderParameter("show_grid", visible);
        Details.Modulate = new Color(1, 1, 1, visible ? 0.32f : 1f);
    }

    internal static TerrainLayer Create(MapLayout layout, MapProjection projection, string name,
        ShaderMaterial material, ShaderMaterial detailMaterial = null)
    {
        int size = layout.Extent;
        var data = new byte[size * size * 4];
        bool hasGrass = false;
        bool hasRock = false;
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            int index = 4 * (x + y * size);
            switch (layout[x, y])
            {
                case Terrain.Grass: data[index + 3] = 128; hasGrass = true; break;
                case Terrain.Rock when layout.Sites.IsBlocked(x, y): data[index + 3] = 64; break;
                case Terrain.Rock: data[index] = 255; hasRock = true; break;
                case Terrain.Water: data[index + 1] = 255; break;
                case Terrain.Forest: data[index + 2] = 255; break;
                case Terrain.Stone:
                case Terrain.Iron:
                case Terrain.Gold:
                case Terrain.Oil: data[index + 3] = 255; break;
            }
        }
        using var mask = Image.CreateFromData(size, size, false, Image.Format.Rgba8, data);
        material.SetShaderParameter("cells", ImageTexture.CreateFromImage(mask));
        material.SetShaderParameter("isometric", projection.Isometric);
        material.SetShaderParameter("has_grass", hasGrass);
        material.SetShaderParameter("has_rock", hasRock);
        if (layout.DoomTown is { } town)
        {
            var center = town.Area.GetCenter();
            material.SetShaderParameter("town_bounds", new Vector4(center.X, center.Y, town.Area.Size.X / 2f, town.Area.Size.Y / 2f));
            material.SetShaderParameter("town_paving", GD.Load<Texture2D>("res://assets/terrain/city/asphalt.png"));
        }

        Vector2 right = projection.ToWorld(Vector2.Right * size);
        Vector2 left = projection.ToWorld(Vector2.Down * size);
        var terrain = new TerrainLayer
        {
            Name = name,
            Polygon = [Vector2.Zero, right, right + left, left],
            Material = material,
            _surface = material,
            _detailMaterial = detailMaterial,
            Details = new Node2D
            {
                Name = "Details",
                Material = detailMaterial,
                TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps
            }
        };
        if (layout.BuildMargin > 0)
        {
            float near = layout.BuildMargin, far = size - near;
            var a = projection.ToWorld(new(near, near));
            var b = projection.ToWorld(new(far, near));
            var c = projection.ToWorld(new(far, far));
            var d = projection.ToWorld(new(near, far));
            var edge = new Node2D();
            edge.Draw += () =>
            {
                void Strip(Vector2 start, Vector2 end, Vector2 outerStart, Vector2 outerEnd)
                {
                    edge.DrawColoredPolygon([start, end, outerEnd, outerStart], new Color("180e0a55"));
                    edge.DrawDashedLine(start, end, new Color("ffca7fca"), 3, 18);
                }
                Strip(a, b, Vector2.Zero, right);
                Strip(b, c, right, right + left);
                Strip(c, d, right + left, left);
                Strip(d, a, left, Vector2.Zero);
            };
            terrain.AddChild(edge);
        }
        terrain.AddChild(terrain.Details);
        return terrain;
    }
}
