using Godot;

internal sealed class WastelandTheme(float cliffScale = 1f) : MapTheme
{
    private const string Art = "res://assets/terrain/wasteland/";
    private enum Prop { None, Station, Factory, Tower, Fallen, Ship }

    internal override string Title => "盐海搁浅港";
    internal override string ViewLabels => "1 全景   2 货轮   3 油站   4 厂房   0 河谷";

    // This theme uses a single sprite per footprint. Other themes can assemble several.
    private static Prop[,] SelectProps(MapSites sites, int size)
    {
        var props = new Prop[size, size];
        foreach (var area in sites.Footprints)
        {
            var (x, y) = area.Center;
            props[x, y] = area.Width != area.Height ? Prop.Ship
                : area.Width == 3 ? Prop.Station : Prop.Factory;
        }
        if (sites.VergeStart.X >= 0)
        {
            props[sites.VergeStart.X, sites.VergeStart.Y] = Prop.Tower;
            props[sites.VergeEnd.X, sites.VergeEnd.Y] = Prop.Fallen;
        }
        return props;
    }

    internal override TerrainLayer Build(MapLayout layout, MapProjection projection)
    {
        int size = layout.Extent;
        int seed = layout.Seed;
        var sites = layout.Sites;
        var props = SelectProps(sites, size);
        var material = new ShaderMaterial { Shader = GD.Load<Shader>(Art + "terrain.gdshader") };
        material.SetShaderParameter("road", new Vector4(sites.RoadStart.X, sites.RoadStart.Y,
            sites.RoadEnd.X, sites.RoadEnd.Y) + Vector4.One * 0.5f);
        material.SetShaderParameter("buildings", new Vector4(sites.SmallRoadside.X, sites.SmallRoadside.Y,
            sites.LargeRoadside.X, sites.LargeRoadside.Y) + Vector4.One * 0.5f);
        material.SetShaderParameter("hull", new Vector2(sites.Waterfront.X + 0.5f, sites.Waterfront.Y + 0.5f));
        material.SetShaderParameter("along_x", sites.WaterfrontAlongX);
        material.SetShaderParameter("cliff_scale", cliffScale);
        foreach (var name in new[] { "salt", "brine", "mesa", "cliff", "asphalt" })
            material.SetShaderParameter(name, GD.Load<Texture2D>(Art + name + ".png"));

        var wind = new ShaderMaterial { Shader = GD.Load<Shader>(Art + "wind.gdshader") };
        var terrain = TerrainLayer.Create(layout, projection, "Wasteland", material, wind);
        var details = terrain.Details;
        var tufts = GD.Load<Texture2D>(Art + "tufts.png");
        var grove = GD.Load<Texture2D>(Art + "grove.png");
        var deposits = GD.Load<Texture2D>(Art + "deposits.png");
        var wrecks = GD.Load<Texture2D>(Art + "wrecks.png");
        var station = GD.Load<Texture2D>(Art + "station.png");
        var factory = GD.Load<Texture2D>(Art + "factory.png");
        var ship = GD.Load<Texture2D>(Art + "freighter.png");
        var pylons = GD.Load<Texture2D>(Art + "pylons.png");
        bool roadAlongX = sites.RoadStart.Y == sites.RoadEnd.Y;
        float scale = projection.Isometric ? 1f : 0.72f;
        void DrawProp(Node2D canvas, Vector2 feet, Prop prop)
        {
            switch (prop)
            {
                case Prop.Station:
                    Landmark(canvas, station, feet, new Vector2(253, 225) * scale, 0.73f, !roadAlongX);
                    break;
                case Prop.Factory:
                    Landmark(canvas, factory, feet, new Vector2(350, 304) * scale, 0.77f, roadAlongX);
                    break;
                case Prop.Ship:
                    if (projection.Isometric)
                        Landmark(canvas, ship, feet, new Vector2(495, 295), 0.66f, !sites.WaterfrontAlongX);
                    else
                    {
                        // Align the painted keel to the long axis of the footprint.
                        canvas.DrawSetTransform(feet, sites.WaterfrontAlongX ? -0.39f : Mathf.Pi / 2 - 0.39f);
                        Landmark(canvas, ship, Vector2.Zero, new Vector2(470, 277), 0.66f, false);
                        canvas.DrawSetTransform(Vector2.Zero);
                    }
                    break;
                case Prop.Tower:
                    Landmark(canvas, pylons, feet, new Vector2(144, 144), 0.90f, false, 0);
                    break;
                case Prop.Fallen:
                    Landmark(canvas, pylons, feet, new Vector2(166, 166), 0.82f, !roadAlongX, 1);
                    break;
            }
        }

        bool solidDebris = sites.Wrecks != null;
        if (solidDebris)
        {
            void AddProp((int X, int Y) cell)
            {
                var feet = projection.ToWorld(new Vector2(cell.X + 0.5f, cell.Y + 0.5f));
                var prop = props[cell.X, cell.Y];
                terrain.Landmarks.Add((feet, canvas => DrawProp(canvas, feet, prop)));
            }
            foreach (var area in sites.Footprints) AddProp(area.Center);
            if (sites.VergeStart.X >= 0)
            {
                AddProp(sites.VergeStart);
                AddProp(sites.VergeEnd);
            }
            foreach (var wreck in sites.Wrecks)
            {
                var area = wreck.Footprint;
                var feet = projection.ToWorld(new Vector2(area.Left + area.Width * 0.5f, area.Top + area.Height * 0.5f));
                bool alongX = area.Width == 2;
                int sprite = (wreck.Container ? 2 : 0) + (alongX ? 1 : 0);
                float width = wreck.Container ? 108 : 85;
                terrain.Landmarks.Add((feet, canvas =>
                {
                    if (projection.Isometric) Blit(canvas, wrecks, sprite, feet, width, 0.66f);
                    else
                    {
                        canvas.DrawSetTransform(feet, alongX ? -0.52f : -1.05f);
                        Blit(canvas, wrecks, sprite, Vector2.Zero, width * 0.85f, 0.66f);
                        canvas.DrawSetTransform(Vector2.Zero);
                    }
                }));
            }
            terrain.Landmarks.Sort(static (a, b) => a.Feet.Y.CompareTo(b.Feet.Y));
        }

        details.Draw += () =>
        {
            var random = new System.Random(seed);
            var ruins = solidDebris || layout.BuildMargin > 0 ? null : PlaceWrecks(layout, new System.Random(seed ^ 357));
            // Back to front by projected foot Y, including overlaps across grid rows.
            for (int row = 0; row < 2 * size - 1; row++)
            for (int x = Mathf.Max(0, row - size + 1); x <= Mathf.Min(row, size - 1); x++)
            {
                int y = row - x;
                Vector2 feet = projection.ToWorld(new Vector2(x + 0.5f, y + 0.5f));
                var prop = props[x, y];
                if (prop != Prop.None)
                {
                    if (!solidDebris) DrawProp(details, feet, prop);
                    if (prop == Prop.Tower)
                    {
                        var end = new Vector2(sites.VergeEnd.X + 0.5f, sites.VergeEnd.Y + 0.5f);
                        DrawCables(details, feet, projection.ToWorld(end), roadAlongX);
                    }
                    continue;
                }
                Terrain cell = layout[x, y];
                if (cell == Terrain.Forest)
                {
                    int tree = random.Next(10) switch { < 2 => 0, < 5 => 1, < 9 => 2, _ => 3 };
                    float baseY = tree switch { 0 => 0.92f, 1 => 0.82f, _ => 0.85f };
                    feet += new Vector2(random.Next(-7, 8), random.Next(-4, 5));
                    // Mark only trees for wind and pass the atlas row without splitting the depth order.
                    Blit(details, grove, tree, feet, random.Next(60, 89), baseY, random.Next(2) == 0,
                        new Color(tree / 2, 0, 0));
                    continue;
                }
                int resource = cell switch
                {
                    Terrain.Stone => 0, Terrain.Iron => 1, Terrain.Gold => 2, Terrain.Oil => 3, _ => -1
                };
                if (resource >= 0)
                {
                    // Pull shoreline outcrops inland while keeping the mineral under its grid marker.
                    Vector2 offset = Vector2.Zero;
                    foreach (var direction in Directions)
                    {
                        int u = x + direction.X, v = y + direction.Y;
                        if ((uint)u < size && (uint)v < size && layout[u, v] == Terrain.Water)
                            offset -= direction;
                    }
                    feet += projection.ToWorld(offset * 0.18f);
                    float oreWidth = offset == Vector2.Zero ? random.Next(62, 77) : random.Next(48, 57);
                    if (layout.IsBuildingTrial && cell != Terrain.Oil)
                    {
                        feet += new Vector2(random.Next(-5, 6), random.Next(-5, 6));
                        oreWidth *= 0.81f + random.NextSingle() * 0.23f;
                    }
                    Blit(details, deposits, resource, feet, oreWidth, 0.59f, random.Next(2) == 0);
                    continue;
                }
                if (cell != Terrain.Grass && cell != Terrain.Dirt) continue;
                if (ruins != null && ruins[x, y] != 0)
                {
                    int wreck = ruins[x, y] - 1;
                    Blit(details, wrecks, wreck, feet, wreck < 2 ? 85 : 108, 0.66f);
                    continue;
                }
                if (sites.IsReserved(x, y)) continue;
                if (x < 1 || y < 1 || x >= size - 2 || y >= size - 2 ||
                    layout[x + 1, y] == Terrain.Rock || layout[x, y + 1] == Terrain.Rock ||
                    layout[x + 1, y + 1] == Terrain.Rock || layout[x + 2, y + 2] == Terrain.Rock) continue;
                bool shore = layout[x - 1, y] == Terrain.Water || layout[x, y - 1] == Terrain.Water ||
                    layout[x + 1, y] == Terrain.Water || layout[x, y + 1] == Terrain.Water;
                bool foot = layout[x - 1, y] == Terrain.Rock || layout[x, y - 1] == Terrain.Rock;
                if (random.NextSingle() > (shore ? 0.32f : foot ? 0.42f : 0.025f)) continue;
                int sprite = shore ? random.Next(2) : foot ? 2 : random.Next(1, 4);
                float width = (sprite == 0 ? 38 : 28) * (0.7f + random.NextSingle() * 0.65f);
                Blit(details, tufts, sprite, feet, width, 0.79f);
            }
        };
        return terrain;
    }

    private static readonly Vector2I[] Directions = [Vector2I.Up, Vector2I.Right, Vector2I.Down, Vector2I.Left];

    // Place the first abandoned cargo stop in the preview area, then scatter more across the map.
    private static byte[,] PlaceWrecks(MapLayout layout, System.Random random)
    {
        int size = layout.Extent;
        var sites = layout.Sites;
        int count = layout.IsBuildingTrial ? 26 : 55;
        var ruins = new byte[size, size];
        for (int i = 0; i < count; i++)
        {
            int margin = i == 0 ? size / 2 - 10 : 4;
            for (int attempt = 0; attempt < (i == 0 ? 150 : 2); attempt++)
            {
                int x = random.Next(margin, size - margin), y = random.Next(margin, size - margin);
                bool free = true;
                for (int u = x - 3; free && u <= x + 3; u++)
                for (int v = y - 3; free && v <= y + 3; v++)
                    free = layout.IsOpenLot(u, v) && ruins[u, v] == 0;
                if (!free) continue;
                ruins[x - 1, y + 1] = (byte)random.Next(1, 3);
                if (i == 0 || random.Next(2) == 0)
                    ruins[x + 1, y - 1] = (byte)random.Next(3, 5);
                break;
            }
        }
        if (sites.RoadStart.X >= 0)
        {
            var (x, y) = sites.RoadStart;
            if (x == sites.RoadEnd.X) ruins[x, y + 2] = 1;
            else ruins[x + 2, y] = 2;
        }
        return ruins;
    }

    private static void Landmark(Node2D node, Texture2D texture, Vector2 feet, Vector2 size,
        float baseY, bool flip, int half = -1)
    {
        Vector2 src = texture.GetSize();
        if (half >= 0) src.X *= 0.5f;
        var origin = feet - size * new Vector2(0.5f, baseY);
        if (flip) size.X = -size.X;
        node.DrawTextureRectRegion(texture, new Rect2(origin, size),
            new Rect2(new Vector2(half > 0 ? src.X : 0, 0), src));
    }

    private static void DrawCables(Node2D node, Vector2 tower, Vector2 fallen, bool alongX)
    {
        float side = Mathf.Sign(fallen.X - tower.X);
        for (int i = 0; i < 2; i++)
        {
            Vector2 start = tower + new Vector2(side * (25 + 12 * i), -91 + 27 * i);
            Vector2 end = fallen + new Vector2((alongX ? -1 : 1) * (28 - i * 25), -60 + 22 * i);
            var wire = new Vector2[21];
            for (int j = 0; j < wire.Length; j++)
            {
                float t = j / 20f;
                wire[j] = start.Lerp(end, t) + Vector2.Down * (155 * t * (1 - t));
            }
            node.DrawPolyline(wire, new Color("352721"), 1.5f, true);
        }
    }

    private static void Blit(Node2D node, Texture2D atlas, int sprite, Vector2 feet, float width, float baseY,
        bool flip = false, Color? tint = null)
    {
        Vector2 half = atlas.GetSize() * 0.5f;
        Vector2 source = new Vector2(sprite % 2, sprite / 2) * half;
        node.DrawTextureRectRegion(atlas, new Rect2(feet - new Vector2(0.5f, baseY) * width,
            new Vector2(flip ? -width : width, width)), new Rect2(source, half), tint);
    }
}
