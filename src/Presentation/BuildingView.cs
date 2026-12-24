using Godot;
using System;
using System.Linq;

public partial class BuildingView : Node2D
{
    private UnitWorld _world;
    private MapCamera _camera;
    private BuildingDefinition _preview;
    private Vector2I? _origin;
    private bool _valid;
    private int _lastTick;
    private Transform2D _canvas;
    private bool _isometric;
    public int LocalPlayer { get; set; }

    private readonly Color _ink = new("233638"), _stone = new("778984");
    private readonly Color _light = new("b9c6a8"), _shade = new("4a605d");
    private readonly Color _roof = new("405e57"), _trim = new("d0b879");
    private readonly Color _steel = new("34494b"), _glass = new("75c5bd");

    public void Setup(UnitWorld world, MapCamera camera)
    {
        _world = world;
        _camera = camera;
        world.BuildResolved += (_, result) =>
        {
            if (result == CommandResult.Success) QueueRedraw();
        };
        QueueRedraw();
    }

    public void Preview(BuildingDefinition definition, Vector2I? origin, bool valid)
    {
        if (_preview == definition && _origin == origin && _valid == valid) return;
        _preview = definition;
        _origin = origin;
        _valid = valid;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        // Even the last building disappearing needs one redraw to clear the old canvas commands.
        if (_world != null && (_isometric != _camera.Projection.Isometric ||
            _lastTick != _world.Tick || _canvas != GetCanvasTransform()))
            QueueRedraw();
    }

    public override void _Draw()
    {
        if (_world == null || _camera == null) return;
        _isometric = _camera.Projection.Isometric;
        _lastTick = _world.Tick;
        _canvas = GetCanvasTransform();
        var inverse = _canvas.AffineInverse();
        var viewport = GetViewportRect();
        var a = inverse * viewport.Position;
        var end = inverse * viewport.End;
        var visible = new Rect2(a, end - a).Abs().Grow(160);
        foreach (var b in _world.Buildings.Values.OrderBy(b => b.Origin.X + b.Origin.Y + b.Definition.Size * 2)
                     .ThenBy(b => b.Id))
        {
            if (!visible.HasPoint(_camera.Projection.ToWorld((Vector2)b.Origin +
                Vector2.One * b.Definition.Size / 2))) continue;
            var corners = Footprint(b.Origin, b.Definition.Size);
            if (b.Clearing)
            {
                var reservation = b.Paused ? new Color("e3a465") : new Color("9bdd82");
                Polygon(corners, new Color(reservation.R, reservation.G, reservation.B, 0.16f));
                Outline(corners, new Color(reservation.R, reservation.G, reservation.B, 0.65f), 1.5f);
                continue;
            }
            Polygon(corners, new Color("203a3380"));
            Outline(corners, _ink, 1.5f);
            float progress = (float)b.ProgressTicks / b.Definition.BuildTicks;
            if (b.Complete)
            {
                switch (b.Definition.Kind)
                {
                    case BuildingKind.Headquarters: Headquarters(corners); break;
                    case BuildingKind.Wall: Wall(corners); break;
                    case BuildingKind.Tower: Tower(corners); break;
                }
            }
            else
            {
                Scaffold(corners, progress);
            }

            if (!b.Complete || b.Health < b.Definition.MaxHealth)
            {
                float width = Math.Min(42, Math.Max(24, (corners[1] - corners[3]).Length() * 0.45f));
                Vector2 pos = At(corners, _isometric ? 0.88f : 0.5f, 0.88f) + new Vector2(-width / 2, 3);
                DrawRect(new Rect2(pos, new Vector2(width, 5)), _ink);
                float value = b.Complete ? (float)b.Health / b.Definition.MaxHealth : progress;
                DrawRect(new Rect2(pos + Vector2.One, new Vector2((width - 2) * value, 3)),
                    b.Paused ? new Color("e3a465") : new Color("9bdd82"));
                if (b.Paused)
                {
                    DrawLine(pos + new Vector2(width + 3, 0), pos + new Vector2(width + 3, 5), _trim, 2);
                    DrawLine(pos + new Vector2(width + 7, 0), pos + new Vector2(width + 7, 5), _trim, 2);
                }
            }
            if (LocalPlayer != 0)
            {
                Color owner = b.OwnerId == LocalPlayer ? new Color("4ca3eb") : new Color("f0a45e");
                Outline(corners, owner with { A = 0.9f }, 2.5f);
            }
        }

        if (_preview != null && _origin is Vector2I origin)
        {
            var corners = Footprint(origin, _preview.Size);
            Color tint = _valid ? new Color("81ed8e") : new Color("ff6659");
            Polygon(corners, new Color(tint.R, tint.G, tint.B, 0.32f));
            Outline(corners, tint, 2.5f);
            for (int i = 0; i < 4; i++) DrawCircle(corners[i], 2.5f, tint);
        }
    }

    private Vector2[] Footprint(Vector2I origin, int size)
    {
        var p = _camera.Projection;
        Vector2 a = origin;
        return [p.ToWorld(a), p.ToWorld(a + new Vector2(size, 0)),
            p.ToWorld(a + Vector2.One * size), p.ToWorld(a + new Vector2(0, size))];
    }

    private void Polygon(Vector2[] points, Color color) => DrawColoredPolygon(points, color);

    private void Outline(Vector2[] points, Color color, float width)
    {
        for (int i = 0; i < points.Length; i++)
            DrawLine(points[i], points[(i + 1) % points.Length], color, width, true);
    }

    private static Vector2 At(Vector2[] c, float x, float y) =>
        c[0] + (c[1] - c[0]) * x + (c[3] - c[0]) * y;

    private Vector2[] Inset(Vector2[] c, float low, float high) =>
        [At(c, low, low), At(c, high, low), At(c, high, high), At(c, low, high)];

    private float Height(float height) => _camera.Projection.Isometric ? height : height * 0.22f;

    private void Block(Vector2[] c, float height, Color top, Color left, Color right)
    {
        Vector2 lift = Vector2.Up * Height(height);
        Vector2[] roof = [c[0] + lift, c[1] + lift, c[2] + lift, c[3] + lift];
        if (_isometric) Polygon([c[1], c[2], roof[2], roof[1]], right);
        Polygon([c[2], c[3], roof[3], roof[2]], left);
        Polygon(roof, top);
        Outline(roof, _ink, 1.3f);
        DrawLine(c[2], roof[2], _ink, 1.2f, true);
    }

    private void Headquarters(Vector2[] c)
    {
        var basePlate = Inset(c, 0.08f, 0.92f);
        Block(basePlate, 5, _stone, _shade, _steel);
        var body = Inset(c, 0.16f, 0.84f);
        Block(body, 22, _roof, _stone, _shade);
        // Recessed windows along both visible faces.
        for (int i = 0; i < 4; i++)
        {
            float t = (i + 0.18f) / 4;
            foreach (var edge in new[] { (body[1], body[2]), (body[3], body[2]) })
            {
                Vector2 p = edge.Item1.Lerp(edge.Item2, t) + Vector2.Up * Height(13);
                Vector2 q = edge.Item1.Lerp(edge.Item2, t + 0.12f) + Vector2.Up * Height(13);
                DrawLine(p, q, _ink, 5);
                DrawLine(p + Vector2.Up, q + Vector2.Up, _glass, 2);
            }
        }
        var roof = Inset(c, 0.22f, 0.78f);
        for (int i = 0; i < 4; i++)
        {
            Vector2 p = roof[i] + Vector2.Up * Height(22);
            Vector2 q = roof[(i + 1) % 4] + Vector2.Up * Height(22);
            DrawLine(p, q, _trim, 2.5f, true);
        }
        var core = Inset(c, 0.37f, 0.63f);
        for (int i = 0; i < 4; i++) core[i] += Vector2.Up * Height(22);
        Block(core, 8, _light, _shade, _steel);
        Vector2 mast = At(core, 0.5f, 0.5f) + Vector2.Up * Height(8);
        DrawLine(mast, mast + Vector2.Up * Height(17), _ink, 3);
        DrawCircle(mast + Vector2.Up * Height(17), 2.5f, _trim);
    }

    private void Wall(Vector2[] c)
    {
        var basePlate = Inset(c, 0.08f, 0.92f);
        Block(basePlate, 4, _stone, _shade, _steel);
        var body = Inset(c, 0.14f, 0.86f);
        Block(body, 14, _light, _stone, _shade);
        foreach (var edge in new[] { (body[1], body[2]), (body[3], body[2]) })
        {
            Vector2 p = edge.Item1.Lerp(edge.Item2, 0.5f);
            DrawLine(p + Vector2.Up * Height(4), p + Vector2.Up * Height(10), _shade, 1.5f);
            DrawLine(edge.Item1 + Vector2.Up * Height(8), edge.Item2 + Vector2.Up * Height(8), _shade, 1.5f);
        }
        var cap = Inset(c, 0.1f, 0.9f);
        for (int i = 0; i < 4; i++) cap[i] += Vector2.Up * Height(14);
        Block(cap, 3, _light, _stone, _shade);
    }

    private void Tower(Vector2[] c)
    {
        Block(Inset(c, 0.12f, 0.88f), 5, _stone, _shade, _steel);
        var body = Inset(c, 0.3f, 0.7f);
        Block(body, 23, _steel, _stone, _shade);
        var platform = Inset(c, 0.18f, 0.82f);
        for (int i = 0; i < 4; i++) platform[i] += Vector2.Up * Height(23);
        Block(platform, 5, _roof, _shade, _steel);
        Vector2 center = At(platform, 0.5f, 0.5f) + Vector2.Up * Height(5);
        DrawCircle(center + Vector2.Down * 2, 9, _ink);
        DrawCircle(center, 7.5f, _stone);
        DrawCircle(center + new Vector2(-2, -2), 4, _light);
        DrawLine(center, center + new Vector2(15, -5), _ink, 5, true);
        DrawLine(center, center + new Vector2(15, -5), _steel, 3, true);
        DrawCircle(center + new Vector2(15, -5), 2, _trim);
        // Twin status lights and rotating beacon distinguish the tower from walls.
        DrawCircle(At(platform, 0.2f, 0.2f) + Vector2.Up * Height(5), 2, _glass);
        DrawCircle(At(platform, 0.8f, 0.8f) + Vector2.Up * Height(5), 2, _glass);
        float blink = 0.55f + 0.45f * Mathf.Sin(_world.Tick * 0.25f);
        DrawCircle(center + new Vector2(-4, -3), 2, _trim with { A = blink });
    }

    private void Scaffold(Vector2[] c, float progress)
    {
        Block(Inset(c, 0.1f, 0.9f), 3 + 9 * progress, _stone, _shade, _steel);
        var frame = Inset(c, 0.16f, 0.84f);
        Vector2 lift = Vector2.Up * Height(12 + 12 * progress);
        for (int i = 0; i < 4; i++)
        {
            DrawLine(frame[i], frame[i] + lift, _ink, 4, true);
            DrawLine(frame[i], frame[i] + lift, _trim, 2, true);
            DrawLine(frame[i] + lift, frame[(i + 1) % 4] + lift, _trim, 2, true);
        }
        DrawLine(frame[2], frame[3] + lift, _trim, 1.5f, true);
    }
}
