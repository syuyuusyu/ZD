using Godot;
using System.Collections.Generic;

internal sealed class LastLightsTheme : MapTheme
{
    private const string Art = "res://assets/terrain/last-lights/";
    internal override string Title => "最后的灯火";
    internal override string ViewLabels => "1 全景   2 断桥   3 超市   4 车站   0 河湾";

    // district.png, eight columns per row.
    private enum Sprite
    {
        Quay, Corner, Inlet, Steps, Reeds, Pilings, Truss, BrokenSpan,
        Street, Bend, Crossing, Bus, Wall, Ruin, Cars, Depot,
        Tree, Grove, Snag, Shrubs, Stone, Steel, Gold, Oil,
        Hospital, Market, School, Police, Parking, Firehouse, Library, Cinema,
        Power, Substation, Warehouse, Freight, Tower, Pipes, Boiler, Signal,
        Lamp, Trash, Hydrant, Billboard, Wire, Bench, Shelter, Bike
    }

    internal override TerrainLayer Build(MapLayout layout, MapProjection projection)
    {
        var sites = layout.Sites;
        var material = new ShaderMaterial { Shader = GD.Load<Shader>(Art + "terrain.gdshader") };
        material.SetShaderParameter("ground", GD.Load<Texture2D>(Art + "ground.png"));
        material.SetShaderParameter("river", GD.Load<Texture2D>(Art + "water.png"));
        material.SetShaderParameter("road", new Vector4(sites.RoadStart.X, sites.RoadStart.Y,
            sites.RoadEnd.X, sites.RoadEnd.Y) + Vector4.One * 0.5f);
        material.SetShaderParameter("fronts", new Vector4(sites.SmallRoadside.X, sites.SmallRoadside.Y,
            sites.LargeRoadside.X, sites.LargeRoadside.Y) + Vector4.One * 0.5f);
        var wind = new ShaderMaterial { Shader = GD.Load<Shader>(Art + "wind.gdshader") };
        var layer = TerrainLayer.Create(layout, projection, "LastLights", material, wind);
        var atlas = GD.Load<Texture2D>(Art + "district.png");
        layer.Details.Draw += () => Draw(layer.Details, layout, projection, atlas);
        return layer;
    }

    private static void Draw(Node2D canvas, MapLayout map, MapProjection projection, Texture2D atlas)
    {
        int size = map.Extent;
        var sites = map.Sites;
        bool iso = projection.Isometric;
        var random = new System.Random(map.Seed ^ 0x4E494748);
        var items = new List<(Vector2 Feet, Sprite Sprite, float Width, float Anchor, bool Flip)>();
        Vector2 World(float x, float y) => projection.ToWorld(new Vector2(x + 0.5f, y + 0.5f));
        void Place(float x, float y, Sprite sprite, float width, float anchor = 0.73f, bool flip = false)
        {
            items.Add((World(x, y), sprite, iso ? width : width * 0.72f, anchor, flip));
        }

        // The waterfront lot is solid. Leave a visible gap instead of spanning any water cells.
        bool alongX = sites.RoadStart.Y == sites.RoadEnd.Y;
        int variant = random.Next(16);
        foreach (var lot in sites.Footprints)
        {
            var (x, y) = lot.Center;
            if (lot.Center == sites.Waterfront)
            {
                bool horizontal = sites.WaterfrontAlongX;
                int dx = horizontal ? 1 : 0, dy = 1 - dx;
                Place(x - 2 * dx, y - 2 * dy, Sprite.Truss, iso ? 277 : 356, 0.64f, horizontal);
                Place(x + 4 * dx, y + 4 * dy, Sprite.BrokenSpan, iso ? 158 : 182, 0.62f, !horizontal);
                continue;
            }
            Sprite sprite = lot.Center == sites.SmallRoadside ? Sprite.Market :
                lot.Center == sites.LargeRoadside ? Sprite.Depot : Sprite.Hospital + (variant++ % 16);
            Place(x, y, sprite, lot.Width * 64, 0.67f, !alongX);
        }
        if (sites.RoadStart.X >= 0)
        {
            void Road(float offset, float side, Sprite sprite, float width, float anchor)
            {
                Place(sites.RoadStart.X + (alongX ? offset : side),
                    sites.RoadStart.Y + (alongX ? side : offset), sprite, width, anchor, alongX);
            }
            if (iso)
            {
                Road(0, 0, Sprite.Bend, 220, 0.43f);
                Road(11, 0, Sprite.Crossing, 252, 0.53f);
                Road(20, 0, Sprite.Street, 248, 0.57f);
            }
            for (int i = 1; i < 22; i += 5)
            {
                if (iso && i == 11) continue; // The crossing has its own lights.
                Road(i, -1.65f, Sprite.Lamp, 79, 0.88f);
                Road(i, 1.65f, Sprite.Lamp, 79, 0.88f);
            }
            Road(5, 1.7f, Sprite.Shelter, 87, 0.81f);
            Road(7, 1.3f, Sprite.Bus, 98, 0.69f);
            Road(14, -1.8f, Sprite.Billboard, 86, 0.85f);
            Road(19, 1.9f, Sprite.Bike, 46, 0.72f);
        }

        // Pack larger ruins only into contiguous rock. Never extend their footprint into a lane.
        var occupied = new bool[size, size];
        bool Fits(int x, int y, int span, Terrain tile)
        {
            if (x + span > size || y + span > size) return false;
            for (int j = y; j < y + span; j++)
            for (int i = x; i < x + span; i++)
                if (map[i, j] != tile || sites.IsBlocked(i, j) || occupied[i, j]) return false;
            return true;
        }
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            Terrain tile = map[x, y];
            if (occupied[x, y] || sites.IsBlocked(x, y)) continue;
            if (tile == Terrain.Rock)
            {
                int span = 4;
                while (span > 1 && !Fits(x, y, span, tile)) span--;
                for (int j = y; j < y + span; j++)
                for (int i = x; i < x + span; i++) occupied[i, j] = true;
                Sprite ruin = span >= 3 ? Sprite.Hospital + variant++ % 16 :
                    span == 2 ? Sprite.Ruin + random.Next(2) : Sprite.Wall;
                float center = (span - 1) * 0.5f;
                Place(x + center, y + center, ruin, span * 64, 0.64f, random.Next(2) == 1);
            }
            else if (tile == Terrain.Forest)
            {
                Place(x + random.Next(-12, 13) * 0.01f, y + random.Next(-12, 13) * 0.01f,
                    random.Next(3) == 0 ? Sprite.Grove : Sprite.Tree, random.Next(75, 115), 0.83f);
            }
            else if (tile == Terrain.Oil && Fits(x, y, 2, tile))
            {
                // A complete oil site takes one well, so mark it with one pair of tanks.
                occupied[x + 1, y] = occupied[x, y + 1] = occupied[x + 1, y + 1] = true;
                Place(x + 0.5f, y + 0.5f, Sprite.Oil, 124, 0.60f);
            }
            else if (tile is Terrain.Stone or Terrain.Iron or Terrain.Gold or Terrain.Oil)
            {
                var deposit = tile switch
                {
                    Terrain.Stone => Sprite.Stone,
                    Terrain.Iron => Sprite.Steel,
                    Terrain.Gold => Sprite.Gold,
                    _ => Sprite.Oil
                };
                Place(x, y, deposit, 63, 0.60f);
            }
            else if (tile == Terrain.Water)
            {
                bool west = x > 0 && map[x - 1, y] != Terrain.Water;
                bool north = y > 0 && map[x, y - 1] != Terrain.Water;
                if ((west || north) && random.Next(4) == 0)
                    Place(west ? x - 0.38f : x, north ? y - 0.38f : y,
                        west && north ? Sprite.Corner : Sprite.Quay + random.Next(6), 78, 0.58f, north);
            }
            else if (map.IsOpenLot(x, y) && random.Next(36) == 0)
            {
                bool nearWall = (x > 0 && map[x - 1, y] == Terrain.Rock) ||
                    (y > 0 && map[x, y - 1] == Terrain.Rock);
                Sprite prop = nearWall ? random.Next(4) switch
                {
                    0 => Sprite.Trash, 1 => Sprite.Bench, 2 => Sprite.Hydrant, _ => Sprite.Wire
                } : random.Next(5) == 0 ? Sprite.Snag : Sprite.Shrubs;
                Place(x, y, prop, prop == Sprite.Hydrant ? 25 : 54, 0.79f);
            }
        }

        items.Sort(static (a, b) => a.Feet.Y.CompareTo(b.Feet.Y));
        foreach (var item in items)
        {
            int index = (int)item.Sprite;
            var source = new Rect2(index % 8 * 384, index / 8 * 240, 384, 240);
            var bounds = new Vector2(item.Width, item.Width * 0.625f);
            var offset = -bounds * new Vector2(0.5f, item.Anchor);
            if (item.Flip) bounds.X = -bounds.X;
            bool span = !iso && item.Sprite is Sprite.Truss or Sprite.BrokenSpan;
            if (span)
            {
                bool horizontal = sites.WaterfrontAlongX;
                canvas.DrawSetTransform(item.Feet, horizontal ? -0.39f : -1.18f);
                canvas.DrawTextureRectRegion(atlas, new Rect2(offset, bounds), source);
                canvas.DrawSetTransform(Vector2.Zero);
            }
            else canvas.DrawTextureRectRegion(atlas, new Rect2(item.Feet + offset, bounds), source);
        }
    }
}
