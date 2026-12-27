using Godot;
using System.Collections.Generic;

// One fixed sound pulse compares the hearing rules using the live simulation.
public partial class HearingDemo : Node2D
{
    private sealed record Listener(string Label, Unit Unit, Vector2 Start, Color Color);

    private const int LastStep = 105;
    private const int Radius = 12;
    private static readonly Vector2 ViewCenter = new(576, 324);
    private static readonly Vector2 Source = new(32, 66);
    private readonly List<Listener> _listeners = new();
    private readonly MapCamera _camera = new();
    private UnitWorld _world;
    private UnitView _view;
    private bool _playing;
    private int _step;

    public override void _Ready()
    {
        AddChild(_camera);
        _camera.ToggleProjection();
        _camera.SetProcess(false);
        _camera.SetProcessInput(false);
        _camera.Zoom = Vector2.One * 0.475f;
        _camera.CenterOn(_camera.Projection.ToWorld(Source) + (ViewCenter - new Vector2(376, 347)) / _camera.Zoom);

        _world = new UnitWorld(new TestMap(), rules: UnitRuleFile.LoadDemo());
        // Equal distances within each pair keep the comparison independent of the approach direction.
        AddListener("跑尸", Source + new Vector2(-6.4f, -4.8f), UnitType.Runner, new Color("92dcaa"));
        AddListener("巨人", Source + new Vector2(-6.4f, 4.8f), UnitType.Giant, new Color("8acbe8"));
        AddListener("巨兽", Source + new Vector2(14.4f, -10.8f), UnitType.Behemoth, new Color("f4aa65"));
        AddListener("跑尸", Source + new Vector2(14.4f, 10.8f), UnitType.Runner, new Color("d2a9e5"));

        _view = new UnitView { InterpolateMovement = false };
        AddChild(_view);
        _view.Setup(_world, _camera, new UnitOrders(_world, _camera, 1));
        _world.EmitNoise(0, Source, Radius);
    }

    private void AddListener(string label, Vector2 position, UnitType type, Color color)
    {
        var unit = _world.SpawnZombie(position, type: type);
        unit.NextWanderTick = int.MaxValue;
        unit.Approach = unit.Position;
        _listeners.Add(new Listener(label, unit, position, color));
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_playing) Advance();
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (key.Keycode == Key.R || (key.Keycode == Key.Space && _step == LastStep))
        {
            GetTree().ReloadCurrentScene();
            return;
        }
        if (key.Keycode == Key.Space) _playing = !_playing;
        if (key.Keycode is Key.Period or Key.KpPeriod)
        {
            _playing = false;
            Advance();
        }
        QueueRedraw();
    }

    private void Advance()
    {
        if (_step >= LastStep) return;
        _world.Step();
        // Freeze idle wandering so the endpoint remains visible for comparison.
        foreach (var listener in _listeners)
        {
            var unit = listener.Unit;
            if (unit.InvestigatedPoint != Source) continue;
            unit.Approach = unit.Position;
            unit.NextWanderTick = int.MaxValue;
        }
        _view.CaptureEvents();
        if (++_step == LastStep) _playing = false;
        QueueRedraw();
    }

    public override void _Draw()
    {
        DrawSetTransform(_camera.GlobalPosition - ViewCenter / _camera.Zoom, 0, Vector2.One / _camera.Zoom);
        Vector2 Screen(Vector2 point) =>
            ViewCenter + (_camera.Projection.ToWorld(point) - _camera.GlobalPosition) * _camera.Zoom;
        void Text(float x, float y, string value, int size, Color color) =>
            DrawString(ThemeDB.FallbackFont, new Vector2(x, y), value, HorizontalAlignment.Left, -1, size, color);

        Color white = new("edf5ef"), muted = new("a0b8b1"), gold = new("f3d479"), green = new("79dfc0");
        Text(38, 49, "特殊听觉", 28, white);
        Text(186, 47, "同一声源   /   两组等距对照", 16, muted);
        string action = _step == LastStep ? "复位" : _playing ? "暂停" : "播放";
        Text(782, 46, $"空格  {action}       .  单步       R  重置", 17, white);

        var center = Screen(Source);
        float tile = center.DistanceTo(Screen(Source + Vector2.Right));
        DrawRect(new Rect2(34, 76, 684, 542), new Color("142625"));
        var grid = new Color("1e3531");
        for (int i = -17; i <= 17; i++)
            DrawLine(new(center.X + i * tile, 77), new(center.X + i * tile, 617), grid);
        for (int i = -14; i <= 14; i++)
            DrawLine(new(35, center.Y + i * tile), new(717, center.Y + i * tile), grid);
        DrawCircle(center, Radius * tile, new Color("64d5b1", 0.09f));
        DrawArc(center, Radius * tile, 0, Mathf.Tau, 128, green, 1.5f, true);
        Text(center.X - 61, 106, $"声源半径  {Radius} 格", 15, green);
        DrawCircle(center, 5, gold);
        DrawArc(center, 12, 0, Mathf.Tau, 32, gold, 1.5f, true);
        Text(center.X + 21, center.Y + 6, "声源", 15, gold);

        for (int i = 0; i < _listeners.Count; i++)
        {
            var (name, unit, start, color) = _listeners[i];
            Vector2 origin = Screen(start), current = Screen(unit.Position);
            bool arrived = unit.InvestigatedPoint == Source;
            bool moving = unit.Investigation.HasValue;
            if (moving || arrived)
                DrawDashedLine(origin, center, color, 1.5f, 6);
            DrawArc(origin, 17, 0, Mathf.Tau, 32, color, 1.5f, true);
            if (moving && current.DistanceTo(origin) > 18)
                DrawCircle(current, 12, new Color(color, 0.26f));
            string label = $"0{i + 1}   {name}";
            Text(origin.X - 33, origin.Y + 38, label, 15, color);

            int y = 76 + i * 108;
            DrawRect(new Rect2(742, y, 376, 98), new Color("192c2b"));
            DrawRect(new Rect2(742, y, 4, 98), color);
            Text(764, y + 32, label, 19, white);
            string status = _step == 0 ? "等待发声" : arrived ? "已抵达" : moving ? "调查中" : "无响应";
            Text(1018, y + 32, status, 16, _step == 0 ? muted : color);
            int reach = unit.Definition.HearingMultiplier * Radius;
            string hearing = reach == 0 ? "忽略噪音" : $"听距 {reach} 格";
            Text(764, y + 62, $"起点 {start.DistanceTo(Source):0} 格     /     {hearing}", 15, muted);
            float remaining = arrived ? 0 : unit.Position.DistanceTo(Source);
            DrawRect(new Rect2(764, y + 78, 216, 4), new Color("354947"));
            DrawRect(new Rect2(764, y + 78, 216 * remaining / start.DistanceTo(Source), 4), color);
            Text(1018, y + 83, $"余 {remaining:0.0} 格", 14, muted);
        }
        Text(744, 537, $"第 {_step:D3} / {LastStep} 步", 15, gold);
        DrawRect(new Rect2(883, 529, 233, 4), new Color("304444"));
        DrawRect(new Rect2(883, 529, 233f * _step / LastStep, 4), gold);
        Text(744, 576, _step == 0 ? "按空格播放，观察谁会走向声源。" :
            "相同距离下，比较各兵种的反应。", 16, white);
        Text(744, 605, "小圈标记起点，虚线表示调查方向。", 15, muted);
    }
}
