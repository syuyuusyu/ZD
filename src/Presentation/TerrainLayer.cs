using Godot;

// Shared grid, projection and display controls. Only the theme knows the artwork.
public partial class TerrainLayer : Polygon2D
{
    private static readonly StringName MotionTime = "motion_time";
    private ShaderMaterial _surface;
    private ShaderMaterial _detailMaterial;
    internal Node2D Details { get; private set; }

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
        const int size = TestMap.Size;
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
        terrain.AddChild(terrain.Details);
        return terrain;
    }
}
