using Godot;
using System.Collections.Generic;

// Each lane has its own world so targets and construction noise cannot leak between examples.
public partial class VaultDemo : Node2D
{
    private sealed record Lane(string Title, int Y, UnitWorld World, Unit Zombie, Building Wall,
        Unit Defender, bool RockBlocked, UnitView View);
    private readonly List<Lane> _lanes = new();
    private readonly MapCamera _camera = new();
    private UnitRules _rules;
    private const int LastStep = 30;
    private bool _playing;
    private int _step;

    public override void _Ready()
    {
        _rules = UnitRuleFile.LoadDemo();
        AddChild(_camera);
        _camera.ToggleProjection();
        _camera.SetProcess(false);
        _camera.SetProcessInput(false);
        _camera.Zoom = Vector2.One * 1.5f;
        _camera.CenterOn(_camera.Projection.ToWorld(new Vector2(15.5f, 15)));
        AddLane("单层墙", 1, defender: true);
        AddLane("双层墙 · 守军贴墙", 2, defender: true);
        AddLane("双层墙 · 岩石封堵", 2, rockBlocked: true);
        AddLane("普通跑尸", 1, runner: true);
        QueueRedraw();
    }

    private void AddLane(string title, int layers, bool defender = false, bool rockBlocked = false, bool runner = false)
    {
        int y = 12 + _lanes.Count * 2;
        var map = new TestMap();
        var world = new UnitWorld(map, rules: _rules);
        for (int i = 0; i < layers; i++)
            world.Enqueue(new BuildCommand(1, i + 1, BuildAction.Place, BuildingKind.Wall, new(15 + i, y)));
        if (rockBlocked) world.EnqueueEdit(new Vector2I(15 + layers, y), TerrainEdit.PlaceRock);
        for (int i = 0; i < BuildingDefinition.Wall.BuildTicks; i++) world.Step();
        var zombie = world.SpawnZombie(new Vector2(12.5f, y + 0.5f), type: runner ? UnitType.Runner : UnitType.Vaulter);
        var guard = defender ? world.Spawn(1, new Vector2(layers == 2 ? 17.5f : 18.5f, y + 0.5f)) : null;
        var buildings = new BuildingView();
        AddChild(buildings);
        buildings.Setup(world, _camera);
        var view = new UnitView { InterpolateMovement = false };
        AddChild(view);
        view.Setup(world, _camera, new UnitOrders(world, _camera, 1));
        _lanes.Add(new Lane(title, y, world, zombie, world.Buildings[map.BuildingAt(new(15, y))], guard,
            rockBlocked, view));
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
        if (_step == LastStep) return;
        foreach (var lane in _lanes)
        {
            lane.World.Step();
            lane.View.CaptureEvents();
        }
        if (++_step == LastStep) _playing = false;
        QueueRedraw();
    }

    public override void _Draw()
    {
        var white = new Color("ebf2e6");
        var muted = new Color("9ab3ac");
        var gold = new Color("f3d479");
        var green = new Color("a4e4a2");
        void Text(float x, float y, string text, int size, Color color) =>
            DrawString(ThemeDB.FallbackFont, new Vector2(x, y), text, HorizontalAlignment.Left, -1, size, color);

        Text(275, 425, "跃尸翻墙", 21, white);
        Text(275, 448, "防线测试    /    20 TPS", 11, muted);
        string action = _step == LastStep ? "复位" : _playing ? "暂停" : "播放";
        Text(610, 424, $"空格  {action}       .  单步       R  重置", 12, white);
        Text(894, 424, $"第  {_step:D2}  /  {LastStep}  步", 12, gold);
        DrawRect(new Rect2(610, 440, 355, 3), new Color("304444"));
        DrawRect(new Rect2(610, 440, 355f * _step / LastStep, 3), gold);
        foreach (var lane in _lanes)
        {
            int y = lane.Y * 40;
            DrawLine(new Vector2(275, y - 15), new Vector2(965, y - 15), new Color("304444"));
            Text(275, y + 18, lane.Title, 14, white);
            Text(275, y + 36, lane.Zombie.Definition.Type == UnitType.Runner ? "普通近战" : "跃尸", 11, muted);
            for (int x = 10; x <= 19; x++)
                DrawRect(new Rect2(x * 40, y, 39, 40), new Color("263b38"));
            if (lane.RockBlocked)
            {
                var rockCell = new Rect2(17 * 40 + 5, y + 5, 30, 30);
                DrawRect(rockCell, new Color("766f61"));
                DrawRect(new Rect2(rockCell.Position + new Vector2(5, 5), new Vector2(20, 20)),
                    new Color("aaa08a"));
                DrawString(ThemeDB.FallbackFont, new Vector2(rockCell.Position.X + 8, rockCell.Position.Y + 21),
                    "岩", HorizontalAlignment.Left, -1, 13, new Color("303633"));
            }
            bool jumped = lane.Zombie.Position.X > 16;
            bool hit = lane.Wall.Health < lane.Wall.Definition.MaxHealth;
            bool melee = lane.Defender != null && lane.Zombie.TargetId == lane.Defender.Id &&
                lane.Zombie.State is ZombieState.Windup or ZombieState.Attack;
            string status = melee ? "近战攻击守军" : jumped ? "已翻越" : hit ? "正在破墙" : lane.Zombie.State switch
            {
                ZombieState.Vaulting => "蓄力中",
                ZombieState.Windup => "近战前摇",
                _ => _step == 0 ? "就绪" : "接近中"
            };
            Text(835, y + 18, status, 14, jumped ? green : hit ? gold : white);
            string health = lane.Defender is { } defender
                ? $"守军生命   {defender.Health} / {defender.Definition.MaxHealth}"
                : $"首墙耐久   {lane.Wall.Health} / {lane.Wall.Definition.MaxHealth}";
            Text(835, y + 36, health, 11, muted);
        }
    }
}
