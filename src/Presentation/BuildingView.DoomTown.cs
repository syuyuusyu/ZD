using Godot;
using System;

public partial class BuildingView
{
    private static readonly Rect2[] DoomRegions =
    [
        new(48, 53, 413, 398), new(541, 44, 459, 395), new(1093, 15, 375, 456),
        new(28, 543, 461, 423), new(545, 463, 445, 525), new(1030, 597, 479, 370)
    ];
    private Texture2D _doomAtlas;
    private Texture2D _doomTop;
    private Image _doomAlpha;
    private System.Collections.Generic.IReadOnlyList<DoomBuilding> _doomSource;
    private DoomBuilding[] _doomDrawOrder = Array.Empty<DoomBuilding>();

    private void EnsureDoomAtlas()
    {
        if (!_isometric)
        {
            _doomTop ??= GD.Load<Texture2D>("res://assets/buildings/doom-town-top.png");
            return;
        }
        if (_doomAtlas != null) return;
        _doomAtlas = GD.Load<Texture2D>("res://assets/buildings/doom-town.png");
        _doomAlpha = _doomAtlas.GetImage();
    }

    private DoomBuilding[] DoomDrawOrder()
    {
        var source = _world.DoomBuildings;
        if (!ReferenceEquals(source, _doomSource) || _doomDrawOrder.Length != source.Count)
        {
            _doomSource = source;
            _doomDrawOrder = new DoomBuilding[source.Count];
            for (int i = 0; i < source.Count; i++) _doomDrawOrder[i] = source[i];
            Array.Sort(_doomDrawOrder, static (a, b) =>
            {
                int order = (a.Origin.X + a.Origin.Y + a.Size * 2)
                    .CompareTo(b.Origin.X + b.Origin.Y + b.Size * 2);
                return order != 0 ? order : a.Id.CompareTo(b.Id);
            });
        }
        return _doomDrawOrder;
    }

    private Rect2 DoomSpriteRect(DoomBuilding building, out Rect2 source)
    {
        var projection = _camera.Projection;
        if (!_isometric)
        {
            int index = (int)building.Kind;
            source = new Rect2(index % 3 * 512, index / 3 * 512, 512, 512).Grow(-4);
            return new Rect2(projection.ToWorld(building.Origin), projection.ToWorld(Vector2.One * building.Size));
        }
        source = DoomRegions[(int)building.Kind];
        float width = building.Size * 64f;
        float height = width * source.Size.Y / source.Size.X;
        var anchor = projection.ToWorld((Vector2)building.Origin + Vector2.One * building.Size);
        return new Rect2(anchor.X - width / 2, anchor.Y - height, width, height);
    }

    private void DrawDoomTown(Rect2 visible)
    {
        var town = DoomDrawOrder();
        if (town.Length == 0) return;
        EnsureDoomAtlas();

        foreach (var building in town)
        {
            if (_world.Fog?.IsVisible(building) == false) continue;
            var rect = DoomSpriteRect(building, out var source);
            if (!visible.Intersects(rect)) continue;

            DrawTextureRectRegion(_isometric ? _doomAtlas : _doomTop, rect, source);
            if (!_isometric) DrawTopBorder(rect);
            DrawDoomMeters(building, rect);
        }
    }

    private bool DoomPixelHit(Vector2 point, Rect2 destination, Rect2 source)
    {
        if (!destination.HasPoint(point)) return false;
        int x = (int)(source.Position.X + (point.X - destination.Position.X) / destination.Size.X * source.Size.X);
        int y = (int)(source.Position.Y + (point.Y - destination.Position.Y) / destination.Size.Y * source.Size.Y);
        x = Math.Clamp(x, 0, _doomAlpha.GetWidth() - 1);
        y = Math.Clamp(y, 0, _doomAlpha.GetHeight() - 1);
        return _doomAlpha.GetPixel(x, y).A > 0.08f;
    }

    private void DrawDoomMeters(DoomBuilding building, Rect2 sprite)
    {
        float scale = _isometric ? 1f : 0.65f;
        float width = Math.Clamp(building.Size * (_isometric ? 18f : 14f), 28f, 62f) * scale;
        var origin = new Vector2(sprite.GetCenter().X - width / 2, sprite.End.Y - 13 * scale);
        DrawRect(new Rect2(origin, new Vector2(width, 4)), new Color("1b1c20e8"));
        float health = building.MaxHealth > 0 ? Math.Clamp((float)building.Health / building.MaxHealth, 0, 1) : 0;
        DrawRect(new Rect2(origin + Vector2.One, new Vector2((width - 2) * health, 2)),
            new Color("a9c7a0"));
        origin.Y += 5 * scale;
        DrawRect(new Rect2(origin, new Vector2(width, 4)), new Color("1b1c20e8"));
        float stored = building.Capacity > 0 ? Math.Clamp((float)building.Remaining / building.Capacity, 0, 1) : 0;
        DrawRect(new Rect2(origin + Vector2.One, new Vector2((width - 2) * stored, 2)),
            new Color("ba5364"));
    }

    internal DoomBuilding DoomAt(Vector2 screen)
    {
        if (_world == null || _world.DoomBuildings.Count == 0) return null;
        EnsureDoomAtlas();
        Vector2 point = _canvas.AffineInverse() * screen;
        var town = DoomDrawOrder();
        for (int i = town.Length - 1; i >= 0; i--)
        {
            var building = town[i];
            if (_world.Fog?.IsVisible(building) == false) continue;
            var rect = DoomSpriteRect(building, out var source);
            if (_isometric ? DoomPixelHit(point, rect, source) : rect.HasPoint(point)) return building;
        }
        return null;
    }
}
