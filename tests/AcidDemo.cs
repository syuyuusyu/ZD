using Godot;
using System.Collections.Generic;
using System.Linq;

// Three isolated worlds show acid crossing low walls, hitting a packed defense, and stopping at rock.
public partial class AcidDemo : Node2D
{
    private sealed record Lane(string Title, string Hint, UnitWorld World, Unit[] Guards,
        Building BackWall, Building Tower, UnitView View);

    private readonly List<Lane> _lanes = new();
    private readonly MapCamera _camera = new();
    private UnitRules _rules;
    private const int LastStep = 32;
    private bool _playing;
    private int _step;

    public override void _Ready()
    {
        _rules = UnitRuleFile.LoadDemo();
        AddChild(_camera);
        _camera.ToggleProjection();
        _camera.SetProcess(false);
        _camera.SetProcessInput(false);
        _camera.Zoom = Vector2.One * 1.25f;
        _camera.CenterOn(_camera.Projection.ToWorld(new Vector2(16, 16.5f)));
        AddLane("双层墙后", "观察邻格士兵是否受伤", 13, packed: true);
        AddLane("游侠撤离", "发射后向右移动", 16, dodge: true);
        AddLane("岩石遮挡", "岩石隔在射手与墙之间", 19, rock: true);
    }

    private void AddLane(string title, string hint, int y, bool packed = false, bool dodge = false, bool rock = false)
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: _rules);
        if (rock) world.EnqueueEdit(new Vector2I(14, y), TerrainEdit.PlaceRock);
        for (int i = 0; i < 2; i++)
            world.Enqueue(new BuildCommand(1, i + 1, BuildAction.Place, BuildingKind.Wall, new(15 + i, y)));
        if (packed)
            world.Enqueue(new BuildCommand(1, 3, BuildAction.Place, BuildingKind.Tower, new(18, y)));
        for (int i = 0; i < BuildingDefinition.Tower.BuildTicks; i++) world.Step();

        // Keep the firing lane quiet so one volley can be examined in isolation.
        var guards = new List<Unit> { world.Spawn(1, new(17.25f, y + 0.5f), dodge ? UnitType.Ranger : UnitType.Soldier) };
        if (packed)
        {
            guards.Add(world.Spawn(1, new(17.75f, y + 0.05f)));
            guards.Add(world.Spawn(1, new(17.75f, y + 1.65f)));
        }
        foreach (var guard in guards) guard.NextAttackTick = int.MaxValue;
        var tower = world.Buildings.Values.FirstOrDefault(b => b.Definition.Kind == BuildingKind.Tower);
        if (tower != null) tower.NextAttackTick = int.MaxValue;
        var spitter = world.SpawnZombie(new(13.25f, y + 0.5f), type: UnitType.Spitter);
        spitter.NextWanderTick = int.MaxValue;
        spitter.Approach = spitter.Position;
        var buildings = new BuildingView();
        AddChild(buildings);
        buildings.Setup(world, _camera);
        var view = new UnitView { InterpolateMovement = false };
        AddChild(view);
        view.Setup(world, _camera, new UnitOrders(world, _camera, 1));
        _lanes.Add(new Lane(title, hint, world, guards.ToArray(),
            world.Buildings[map.BuildingAt(new(16, y))], tower, view));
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
        foreach (var lane in _lanes)
        {
            var guard = lane.Guards[0];
            if (_step == 1 && guard.Definition.Type == UnitType.Ranger)
                lane.World.Enqueue(new MoveCommand(1, 4, [guard.Id], guard.Position + Vector2.Right * 2,
                    Kind: UnitOrderKind.ForceMove));
            lane.World.Step();
            lane.View.CaptureEvents();
        }
        if (++_step == LastStep) _playing = false;
        QueueRedraw();
    }

    public override void _Draw()
    {
        // Lay out text in viewport pixels and align the test grid to the fixed camera.
        DrawSetTransform(_camera.GlobalPosition - new Vector2(576, 324) / _camera.Zoom, 0, Vector2.One / _camera.Zoom);
        Color white = new("edf5ef"), muted = new("a0b8b1"), gold = new("f3d479"), acid = new("bbef61");
        void Text(float x, float y, string value, int size, Color color) =>
            DrawString(ThemeDB.FallbackFont, new Vector2(x, y), value, HorizontalAlignment.Left, -1, size, color);

        Text(42, 51, "酸液感染者", 28, white);
        var weapon = _rules.For(UnitType.Spitter).Weapon;
        Text(44, 80, $"射程 {weapon.AttackRange} 格     /     飞行 0.5 秒     /     半径 {weapon.Radius} 格     /     毒伤 {weapon.Damage}", 15, muted);
        string action = _step == LastStep ? "复位" : _playing ? "暂停" : "播放";
        Text(790, 51, $"空格  {action}       .  单步       R  重置", 17, white);
        Text(790, 78, $"第 {_step:D2} / {LastStep} 步", 15, gold);
        DrawRect(new Rect2(910, 70, 196, 4), new Color("304444"));
        DrawRect(new Rect2(910, 70, 196f * _step / LastStep, 4), gold);

        for (int i = 0; i < _lanes.Count; i++)
        {
            var lane = _lanes[i];
            int y = 174 + i * 150;
            DrawRect(new Rect2(40, y - 62, 1072, 138), new Color("192c2b"));
            DrawRect(new Rect2(40, y - 62, 4, 138), i == 2 ? muted : acid);
            Text(64, y - 24, $"0{i + 1}", 14, gold);
            Text(64, y + 6, lane.Title, 22, white);
            Text(64, y + 36, lane.Hint, 15, muted);
            for (int x = 10; x <= 20; x++)
                DrawRect(new Rect2(576 + (x - 16) * 50, y - 25, 49, 50), new Color("29413a"));
            if (i == 2)
            {
                DrawRect(new Rect2(480, y - 21, 42, 42), new Color("6e7774"));
                DrawRect(new Rect2(484, y - 19, 34, 33), new Color("a6afaa"));
                Text(493, y + 4, "岩", 16, new Color("303633"));
            }
            var guards = lane.Guards;
            int hp = guards.Sum(d => d.Health);
            int maximum = guards.Sum(d => d.Definition.MaxHealth);
            string status = i == 2 ? "射线受阻" : lane.World.AcidShots.Count > 0 ? "酸液飞行中" :
                _step == 0 ? "准备发射" : hp < maximum ? "溅射命中" : "守军未受伤";
            Text(855, y - 22, status, 18, i == 2 ? muted : acid);
            Text(855, y + 6, $"守军生命    {hp} / {maximum}", 15, white);
            string towerHp = lane.Tower == null ? "" : $"     塔  {lane.Tower.Health}";
            Text(855, y + 32, $"后墙耐久    {lane.BackWall.Health}{towerHp}", 14, muted);
        }
        Text(44, 598, "绿色圆圈标记落点。发射后 10 步按圈内实际位置结算伤害。", 16, acid);
        Text(945, 598, "守军暂不开火", 15, muted);
    }
}
