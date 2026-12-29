using Godot;

// World-space diagnostics. Never run pathfinding or targeting from a draw callback.
public partial class DeveloperOverlay : Node2D
{
    private UnitWorld _world;
    private MapCamera _camera;
    private DeveloperPanel _panel;
    private UnitOrders _orders;
    private int _buildingId;
    private Vector2I? _hover;
    private int _footprint;
    private readonly Vector2[] _circle = new Vector2[41];
    private readonly Vector2[] _square = new Vector2[5];
    private static readonly Color Friendly = new("81f7ff");
    private static readonly Color Hostile = new("ff9069");
    private static readonly Color Aggro = new("ff466a");

    internal void UpdateView(UnitWorld world, UnitOrders orders, MapCamera camera, DeveloperPanel panel,
        int buildingId, Vector2I? hover, int footprint)
    {
        _world = world;
        _orders = orders;
        _panel = panel;
        _camera = camera;
        _buildingId = buildingId;
        _hover = hover;
        _footprint = footprint;
        Visible = footprint > 0 || panel.ShowCollision || panel.ShowRange || panel.ShowAggro || panel.ShowRoutes;
        if (Visible) QueueRedraw();
    }

    public override void _Draw()
    {
        if (_world == null) return;
        var projection = _camera.Projection;
        var canvas = GetCanvasTransform();
        var bounds = GetViewportRect().Grow(32);
        if (_hover is Vector2I cell && _footprint > 0)
            Square(cell, _footprint, new Color("f8d77e"), true);

        if (_panel.ShowRange && _world.Buildings.TryGetValue(_buildingId, out var site) &&
            site.Definition.Weapon is { } tower)
            Range(site.Center, tower, Friendly);

        int collisions = 0, links = 0, ranges = 0, routes = 0;
        foreach (var unit in _world.Units.Values)
        {
            bool focused = _orders.Selected.Contains(unit.Id) || _hover == (Vector2I)unit.Position;
            var position = unit.Position;
            var point = projection.ToWorld(position);
            if (!bounds.HasPoint(canvas * point)) continue;
            var color = unit.IsZombie ? Hostile : Friendly;
            if (_panel.ShowCollision && (focused || collisions++ < 1000))
            {
                if (unit.Definition.NeedsWidePath) Square(position - Vector2.One, 2, color, false);
                else Circle(position, UnitWorld.UnitRadius, color, 1.4f, _smallCircle);
            }
            if (_panel.ShowRange && unit.Weapon is { } weapon &&
                (focused || (_orders.Selected.Count == 0 && _buildingId == 0 && ranges++ < 12)))
                Range(position, weapon, color, _world.GarrisonBonus(unit));

            if (!unit.IsZombie) continue;
            if (_panel.ShowRoutes && (focused || routes++ < 80))
            {
                Vector2? goal = unit.State switch
                {
                    ZombieState.Chase or ZombieState.Wander or ZombieState.Vaulting => unit.Approach,
                    ZombieState.Investigate => unit.Investigation,
                    _ => null
                };
                if (goal is Vector2 end && end != position)
                    DrawDashedLine(point, projection.ToWorld(end), new Color("f3da80bf"), 1.5f, 5);
            }
            if (!_panel.ShowAggro || !focused && links++ >= 160) continue;
            if (unit.TargetId != 0) Link(point, unit.TargetId, Hostile);
            if (unit.AggroSourceId != 0 && unit.AggroUntilTick > _world.Tick)
                Link(point, unit.AggroSourceId, Aggro);
        }
    }

    private void Link(Vector2 from, int targetId, Color color)
    {
        Vector2 target;
        if (_world.Units.TryGetValue(targetId, out var unit)) target = unit.Position;
        else if (_world.Buildings.TryGetValue(targetId, out var site)) target = site.Center;
        else return;
        var to = _camera.Projection.ToWorld(target);
        DrawLine(from, to, color, 2, true);
        DrawCircle(to, 3, color);
    }

    private void Range(Vector2 center, WeaponDefinition weapon, Color color, int bonus = 0)
    {
        Circle(center, weapon.AttackRange + bonus, color with { A = 0.7f }, 1.7f, _circle);
        if (weapon.MinRange > 0) Circle(center, weapon.MinRange, new Color("ffce70"), 1, _circle);
    }

    private void Circle(Vector2 center, float radius, Color color, float width, Vector2[] points)
    {
        if (radius <= 0) return;
        for (int i = 0; i < points.Length - 1; i++)
            points[i] = _camera.Projection.ToWorld(center + Vector2.FromAngle(i * Mathf.Tau / (points.Length - 1)) * radius);
        points[^1] = points[0];
        DrawPolyline(points, color, width, true);
    }

    private readonly Vector2[] _smallCircle = new Vector2[13];

    private void Square(Vector2 origin, int size, Color color, bool fill)
    {
        var projection = _camera.Projection;
        _square[0] = _square[4] = projection.ToWorld(origin);
        _square[1] = projection.ToWorld(origin + Vector2.Right * size);
        _square[2] = projection.ToWorld(origin + Vector2.One * size);
        _square[3] = projection.ToWorld(origin + Vector2.Down * size);
        if (fill) DrawColoredPolygon(_square[..4], color with { A = 0.3f });
        DrawPolyline(_square, color, 2, true);
    }
}
