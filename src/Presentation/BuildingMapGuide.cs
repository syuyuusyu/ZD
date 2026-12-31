using Godot;

// Placement hints are drawn under the buildings and never reserve a cell.
public partial class BuildingMapGuide : Node2D
{
    private readonly Font _font = new SystemFont
    {
        FontNames = ["PingFang SC", "Microsoft YaHei", "Noto Sans CJK SC"]
    };
    private TestMap _map;
    private MapCamera _camera;
    private int _version;
    private bool _isometric;
    private float _zoom;

    internal void Setup(TestMap map, MapCamera camera)
    {
        if (_map != null) _map.BuildingChanged -= OnBuildingChanged;
        _map = map;
        _map.BuildingChanged += OnBuildingChanged;
        _camera = camera;
        QueueRedraw();
    }

    // A trap reserves a building site without changing the navigation version.
    private void OnBuildingChanged(BuildingChange change) => QueueRedraw();

    public override void _Process(double delta)
    {
        if (Visible && (_version != _map.Version || _isometric != _camera.Projection.Isometric || _zoom != _camera.Zoom.X))
            QueueRedraw();
    }

    public override void _Draw()
    {
        _version = _map.Version;
        _isometric = _camera.Projection.Isometric;
        _zoom = _camera.Zoom.X;
        DrawDefenseArea();
        foreach (var (kind, origin) in BuildingTestMap.Sites)
        {
            int size = EconomyRules.Building(kind).Definition.Size;
            if (Occupied(origin, size)) continue;
            Color color = kind switch
            {
                BuildingKind.Tent or BuildingKind.Cottage or BuildingKind.StoneHouse => new("ffe2a0"),
                BuildingKind.Farm or BuildingKind.AdvancedFarm or BuildingKind.Sawmill => new("c1f99c"),
                BuildingKind.Quarry or BuildingKind.AdvancedQuarry or BuildingKind.OilPlatform => new("afe1ff"),
                BuildingKind.Market or BuildingKind.Bank => new("ebc8ff"),
                BuildingKind.Mill or BuildingKind.AdvancedMill or BuildingKind.Relay => new("a6f5ea"),
                _ => new("ffbf85")
            };
            if (ResourceCollection.IsFarm(kind))
            {
                var field = ResourceCollection.Bounds(kind, origin);
                Outline(Diamond(field.Position, field.Size.X), color with { A = 0.7f });
            }
            var footprint = Diamond(origin, size);
            DrawColoredPolygon(footprint, color with { A = 0.23f });
            Outline(footprint, color);
            if (kind is BuildingKind.Tent or BuildingKind.Wall or BuildingKind.Farm) continue;
            if (_zoom < 0.48f && (size == 1 || EconomyRules.IsHousing(kind))) continue;
            string label = kind is BuildingKind.Quarry or BuildingKind.AdvancedQuarry
                ? _map[origin - Vector2I.One] switch
                {
                    Terrain.Stone => "石矿", Terrain.Iron => "铁矿", Terrain.Gold => "金矿",
                    _ => MapHud.EconomyBuildingName(kind)
                }
                : MapHud.EconomyBuildingName(kind);
            DrawLabel(label, (footprint[0] + footprint[2]) / 2, color);
        }
    }

    private void DrawDefenseArea()
    {
        var area = BuildingTestMap.DefenseArea;
        if (_map[area.Position] != Terrain.Dirt) return; // Saves from before the extension.
        var corners = Diamond(area.Position, area.Size.X);
        var gold = new Color("ffe2a0");
        Outline(corners, gold with { A = 0.6f });
        for (int i = 1; i < area.Size.X; i++)
        {
            float t = (float)i / area.Size.X;
            var line = gold with { A = 0.32f };
            DrawLine(corners[0].Lerp(corners[1], t), corners[3].Lerp(corners[2], t), line);
            DrawLine(corners[0].Lerp(corners[3], t), corners[1].Lerp(corners[2], t), line);
        }
        DrawLine(corners[0], corners[1], gold, 2f / _zoom, true);
        DrawLabel("防御区 10×10", _camera.Projection.ToWorld(area.Position + new Vector2(5, -2)), gold);
    }

    private bool Occupied(Vector2I origin, int size)
    {
        for (int y = origin.Y; y < origin.Y + size; y++)
        for (int x = origin.X; x < origin.X + size; x++)
            if (_map.BuildingAt(new Vector2I(x, y)) != 0) return true;
        return false;
    }

    private Vector2[] Diamond(Vector2I origin, int size)
    {
        var p = _camera.Projection;
        Vector2 at = origin;
        return [p.ToWorld(at), p.ToWorld(at + new Vector2(size, 0)),
            p.ToWorld(at + Vector2.One * size), p.ToWorld(at + new Vector2(0, size))];
    }

    private void DrawLabel(string text, Vector2 center, Color color)
    {
        int fontSize = Mathf.Clamp(Mathf.RoundToInt(11 / _zoom), 12, 32);
        var size = _font.GetStringSize(text, fontSize: fontSize);
        var start = center - size / 2;
        DrawRect(new Rect2(start, size).Grow(3), new Color("172322e6"));
        DrawString(_font, start + Vector2.Down * _font.GetAscent(fontSize), text, fontSize: fontSize, modulate: color);
    }

    private void Outline(Vector2[] points, Color color)
    {
        for (int i = 0; i < 4; i++)
            DrawLine(points[i], points[(i + 1) % 4], color, Mathf.Max(1.5f, 1f / _zoom), true);
    }
}
