using Godot;

// Draws resources and park growth on top of a shared MapLayout. All variation is derived
// from the layout seed and cell coordinate, so changing the theme cannot perturb the map.
internal sealed class CityDetails
{
    private const string Art = "res://assets/terrain/city/";
    private readonly MapLayout _layout;
    private readonly float _scale;
    private readonly Texture2D _park = GD.Load<Texture2D>(Art + "park.png");
    private readonly Texture2D _materials = GD.Load<Texture2D>(Art + "materials.png");
    private readonly Texture2D _litter = GD.Load<Texture2D>(Art + "litter.png");
    private readonly Texture2D _edges = GD.Load<Texture2D>(Art + "edges.png");

    internal CityDetails(MapLayout layout, MapProjection projection)
    {
        _layout = layout;
        _scale = projection.Isometric ? 1f : 0.74f;
    }

    internal void Draw(Node2D node, int x, int y, Vector2 feet)
    {
        Terrain terrain = _layout[x, y];
        if (terrain == Terrain.Forest)
        {
            DrawTree(node, x, y, feet);
            return;
        }

        int material = terrain switch
        {
            Terrain.Stone => 0,
            Terrain.Iron => 1,
            Terrain.Gold => 2,
            Terrain.Oil => 3,
            _ => -1
        };
        if (material >= 0)
        {
            DrawMaterial(node, x, y, feet, material);
            return;
        }

        if (_layout.IsOpenLot(x, y)) DrawLitter(node, x, y, feet);
    }

    private void DrawTree(Node2D node, int x, int y, Vector2 feet)
    {
        uint variation = Hash(_layout.Seed, x, y, 0x1B873593);
        int sprite = (int)(variation & 3);
        int width = (int)((64 + (variation >> 3) % 17) * _scale);
        feet += new Vector2((int)((variation >> 8) % 9) - 4, (int)((variation >> 12) % 7) - 3);
        // Red stores the atlas row for the wind shader.
        Blit(node, _park, sprite, feet, width, 0.92f, new Color(sprite / 2, 0, 0, 1));
    }

    private void DrawMaterial(Node2D node, int x, int y, Vector2 feet, int material)
    {
        uint variation = Hash(_layout.Seed, x, y, 0x85EBCA6B);
        int width = (int)((56 + (variation >> 4) % 12) * _scale);
        feet += new Vector2((int)((variation >> 9) % 7) - 3, (int)((variation >> 14) % 5) - 2);
        Blit(node, _materials, material, feet, width, 0.64f);
    }

    private void DrawLitter(Node2D node, int x, int y, Vector2 feet)
    {
        uint variation = Hash(_layout.Seed, x, y, 0xC2B2AE35);
        if (x > 0 && y > 0 && x + 1 < _layout.Extent && y + 1 < _layout.Extent)
        {
            bool water = _layout[x - 1, y] == Terrain.Water || _layout[x, y - 1] == Terrain.Water ||
                _layout[x + 1, y] == Terrain.Water || _layout[x, y + 1] == Terrain.Water;
            bool wall = _layout[x - 1, y] == Terrain.Rock || _layout[x, y - 1] == Terrain.Rock;
            if ((water || wall) && variation % 3 != 0)
            {
                int edge = water ? 2 : (int)(variation >> 8) % 2;
                Blit(node, _edges, edge, feet, (34 + variation % 17) * _scale, 0.65f);
                return;
            }
        }
        if (variation % 37 != 0) return;
        int sprite = (int)((variation >> 6) & 3);
        feet += new Vector2((int)((variation >> 14) % 13) - 6, (int)((variation >> 18) % 9) - 4);
        if (variation % 5 == 0) Blit(node, _edges, 3, feet, 37 * _scale, 0.58f);
        else Blit(node, _litter, sprite, feet, (24 + (variation >> 10) % 9) * _scale, 0.56f,
            new Color(1, 1, 1, 0.58f));
    }

    private static void Blit(Node2D node, Texture2D atlas, int sprite, Vector2 feet, float width,
        float anchor, Color? tint = null)
    {
        Vector2 cell = atlas.GetSize() * 0.5f;
        var source = new Rect2(new Vector2(sprite % 2, sprite / 2) * cell, cell);
        var destination = new Rect2(feet - new Vector2(0.5f, anchor) * width, Vector2.One * width);
        node.DrawTextureRectRegion(atlas, destination, source, tint);
    }

    private static uint Hash(int seed, int x, int y, uint salt)
    {
        uint value = unchecked((uint)seed) ^ salt;
        value ^= unchecked((uint)x) * 0x9E3779B9u;
        value = (value ^ (value >> 16)) * 0x85EBCA6Bu;
        value ^= unchecked((uint)y) * 0xC2B2AE35u;
        value = (value ^ (value >> 13)) * 0x27D4EB2Fu;
        return value ^ (value >> 15);
    }
}
