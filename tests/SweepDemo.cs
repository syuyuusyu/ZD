using Godot;
using System.Collections.Generic;
using System.Linq;

// Isolated giant-infected lanes for inspecting sweep attacks and wide-path access.
public partial class SweepDemo : Node2D
{
    private sealed record Lane(UnitWorld World, TestMap Map, Unit Attacker, Unit[] Guards,
        Building[] Walls, UnitView View, BuildingView Buildings, int Row, bool Traversal)
    {
        public readonly List<Vector2> Trail = new();
    }

    private readonly List<Lane> _lanes = new();
    private readonly MapCamera _camera = new();
    private UnitRules _rules;
    private readonly int[] _steps = new int[2];
    private bool _playing;
    private int _page;
    private int LastTick => _page == 0 ? 105 : 220;

    public override void _Ready()
    {
        _rules = UnitRuleFile.LoadDemo();
        AddChild(_camera);
        _camera.ToggleProjection();
        _camera.SetProcess(false);
        _camera.SetProcessInput(false);
        AddCombatLane(UnitType.Behemoth, 8, 1);
        AddCombatLane(UnitType.Giant, 14, 2);
        AddPassageLane(UnitType.Behemoth, 50);
        AddPassageLane(UnitType.Giant, 64);
        SetPage(0);
    }

    private void AddCombatLane(UnitType type, int y, int wallDepth)
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: _rules);
        for (int depth = 0; depth < wallDepth; depth++)
            world.Enqueue(new BuildCommand(1, depth + 1, BuildAction.Place, BuildingKind.Wall,
                new Vector2I(20 + depth, y)));
        for (int i = 0; i < BuildingDefinition.Wall.BuildTicks; i++) world.Step();

        // The large attacker starts just outside its footprint's wall collision.
        Vector2 origin = type == UnitType.Giant ? new(19f, y + 0.5f) : new(19.25f, y + 0.5f);
        var guards = new List<Unit>();
        for (int i = 0; i < 3; i++)
        {
            var guardPosition = new Vector2(20.25f + wallDepth, y + 0.5f + (i - 1) * 0.8f);
            var guard = world.Spawn(1, guardPosition, UnitType.Soldier);
            guard.NextAttackTick = int.MaxValue;
            guards.Add(guard);
        }
        if (type == UnitType.Giant)
            world.SpawnZombie(new Vector2(20.45f, y + 2.05f), type: UnitType.Runner);
        var attacker = world.SpawnZombie(origin, type: type);
        attacker.NextWanderTick = int.MaxValue;
        attacker.Approach = attacker.Position;
        AddLane(world, map, attacker, guards.ToArray(), y, false);
    }

    private void AddPassageLane(UnitType type, int y)
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: _rules);
        // A rock ridge leaves a one-cell shortcut. Giants cannot use it and must
        // route to the two-cell mouth, where two walls need to be cleared.
        for (int rockY = y - 5; rockY <= y + 5; rockY++)
        {
            if (rockY == y) continue;
            if (type == UnitType.Giant && (rockY == y + 3 || rockY == y + 4)) continue;
            world.EnqueueEdit(new Vector2I(30, rockY), TerrainEdit.PlaceRock);
        }
        if (type == UnitType.Giant)
        {
            world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall,
                new Vector2I(30, y + 3)));
            world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Wall,
                new Vector2I(30, y + 4)));
        }
        var baseOrigin = new Vector2I(40, y - 2);
        world.Enqueue(new BuildCommand(1, type == UnitType.Giant ? 3 : 1,
            BuildAction.Place, BuildingKind.Headquarters, baseOrigin));
        for (int i = 0; i < BuildingDefinition.Headquarters.BuildTicks; i++) world.Step();
        var zombie = world.SpawnZombie(new Vector2(20.5f, y + 0.5f), assault: true, type: type);
        zombie.NextWanderTick = int.MaxValue;
        zombie.Approach = zombie.Position;
        AddLane(world, map, zombie, [], y, true);
    }

    private void AddLane(UnitWorld world, TestMap map, Unit attacker, Unit[] guards, int row, bool traversal)
    {
        var buildings = new BuildingView();
        AddChild(buildings);
        buildings.Setup(world, _camera);
        var view = new UnitView { InterpolateMovement = false };
        AddChild(view);
        view.Setup(world, _camera, new UnitOrders(world, _camera, 1));
        var walls = world.Buildings.Values.Where(b => b.Definition.Kind == BuildingKind.Wall).ToArray();
        _lanes.Add(new Lane(world, map, attacker, guards, walls, view, buildings, row, traversal));
    }

    private void SetPage(int page)
    {
        _page = page;
        _playing = false;
        foreach (var lane in _lanes)
            lane.View.Visible = lane.Buildings.Visible = lane.Traversal == (page == 1);
        _camera.Zoom = Vector2.One * (page == 1 ? 0.4f : 0.9f);
        _camera.GlobalPosition = _camera.Projection.ToWorld(page == 1 ? new(31, 57.5f) : new(20.5f, 11.5f));
        _camera.ForceUpdateScroll();
        QueueRedraw();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_playing) Advance();
    }

    public override void _UnhandledKeyInput(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (key.Keycode == Key.Tab) SetPage(1 - _page);
        if (key.Keycode == Key.R || (key.Keycode == Key.Space && _steps[_page] == LastTick))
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
        if (_steps[_page] >= LastTick) return;
        foreach (var lane in _lanes)
        {
            if (lane.Traversal != (_page == 1)) continue;
            if (lane.Traversal && (lane.Trail.Count == 0 ||
                lane.Trail[^1].DistanceTo(lane.Attacker.Position) >= 0.6f))
                lane.Trail.Add(lane.Attacker.Position);
            lane.World.Step();
            lane.View.CaptureEvents();
        }
        if (++_steps[_page] == LastTick) _playing = false;
        QueueRedraw();
    }

    private Vector2 Screen(Vector2 p) =>
        new Vector2(576, 324) + (_camera.Projection.ToWorld(p) - _camera.GlobalPosition) * _camera.Zoom;

    public override void _Draw()
    {
        DrawSetTransform(_camera.GlobalPosition - new Vector2(576, 324) / _camera.Zoom, 0,
            Vector2.One / _camera.Zoom);
        Color white = new("edf5ef"), muted = new("aac0ba"), gold = new("f3d479");
        void Text(float x, float y, string value, int size, Color color) =>
            DrawString(ThemeDB.FallbackFont, new Vector2(x, y), value, HorizontalAlignment.Left, -1, size, color);
        int step = _steps[_page];
        bool route = _page == 1;
        DrawRect(new Rect2(0, 0, 1152, 648), new Color("0e191d"));
        Text(38, 49, route ? "窄口通行与拆墙" : "巨型感染者横扫", 27, white);
        Text(39, 78, route ? "02   /   02       Tab  返回横扫" : "01   /   02       Tab  查看窄口通行", 15, gold);
        string action = step == LastTick ? "重置" : _playing ? "暂停" : "播放";
        Text(767, 48, $"空格  {action}          .  单步          R  重置", 17, white);
        Text(767, 77, $"第 {step:D3} / {LastTick} 步", 15, muted);
        DrawRect(new Rect2(908, 69, 202, 4), new Color("304444"));
        DrawRect(new Rect2(908, 69, 202f * step / LastTick, 4), gold);

        for (int i = 0; i < 2; i++)
        {
            var lane = _lanes[_page * 2 + i];
            var weapon = lane.Attacker.Weapon;
            float y = Screen(new Vector2(0, lane.Row + 0.5f)).Y;
            Color accent = i == 0 ? new("ffd08a") : new("69e0c4");
            DrawRect(new Rect2(38, y - 98, 1076, 196), new Color("192c30"));
            DrawRect(new Rect2(38, y - 98, 4, 196), accent);
            DrawGround(lane, accent);
            Text(66, y - 46, i == 0 ? "巨兽" : "巨人", 23, accent);
            string width = i == 0 ? "可通过 1 格缺口" : "至少需要 2 格宽";
            Text(66, y - 9, route ? width : $"半径  {weapon.Radius:0.##} 格    /    {weapon.ArcDegrees}°", 16, white);
            Text(66, y + 23, route ? (i == 0 ? "穿过岩脊" : "绕到下方拆墙") :
                $"伤害  {weapon.Damage}    /    射程  {weapon.AttackRange:0.##}", 15, muted);
            Text(66, y + 55, route ? "目标   右侧指挥中心" : i == 0 ? "单墙后有 3 名守军" : "双墙后有 3 名守军", 15, muted);

            int hp = lane.Walls.Sum(w => w.Health);
            int max = lane.Walls.Sum(w => w.Definition.MaxHealth);
            if (route)
            {
                var hq = lane.World.Buildings.Values.FirstOrDefault(b => b.Definition.Kind == BuildingKind.Headquarters);
                Text(884, y - 35, lane.Attacker.Position.X > 31 ? "已穿过岩脊" : "尚未通过", 19, white);
                Text(884, y + 4, $"基地生命    {hq?.Health ?? 0}", 16, muted);
                Text(884, y + 43, max == 0 ? "缺口无墙" : $"墙耐久    {hp} / {max}", 16, accent);
            }
            else
            {
                int remaining = lane.Guards.Sum(g => g.Health);
                int total = lane.Guards.Sum(g => g.Definition.MaxHealth);
                Text(884, y - 49, $"守军生命    {remaining} / {total}", 16, white);
                DrawRect(new Rect2(884, y - 33, 198, 5), new Color("394e53"));
                DrawRect(new Rect2(884, y - 33, 198f * remaining / total, 5), accent);
                Text(884, y + 9, $"墙耐久    {hp} / {max}", 16, white);
                string runner = lane.World.ZombieCount == 1 ? "跑尸已被误伤击杀" : "跑尸存活";
                Text(884, y + 55, i == 0 ? "不会误伤感染者" : runner, 15, muted);
            }
        }
        Text(40, 604, route ? "灰色格是岩石。沿虚线查看实际路线，巨人必须先清出两格宽的通道。"
            : "守军暂停开火。横扫可穿过低墙，命中范围内的墙体和守军。巨人也会误伤附近的感染者。", 16, muted);
    }

    private void DrawGround(Lane lane, Color accent)
    {
        int half = lane.Traversal ? 5 : 2;
        int x0 = lane.Traversal ? 14 : 13;
        int width = lane.Traversal ? 34 : 15;
        float size = _camera.Zoom.X * 40;
        for (int y = lane.Row - half; y <= lane.Row + half; y++)
        for (int x = x0; x < x0 + width; x++)
        {
            var cell = new Vector2I(x, y);
            var point = Screen(cell);
            bool rock = lane.Map[cell] == Terrain.Rock;
            DrawRect(new Rect2(point, Vector2.One * (size - 1)), rock ? new("8b9694") :
                (x + y) % 2 == 0 ? new("324c42") : new Color("365146"));
            if (rock) DrawLine(point + new Vector2(2, 3), point + new Vector2(size - 3, 3), new Color("bac1bc"), 2);
        }
        foreach (var point in lane.Trail) DrawCircle(Screen(point), 2, accent);
        if (!lane.Traversal) return;
        var halfSize = Vector2.One * size * (lane.Attacker.Definition.NeedsWidePath ? 1 : 0.5f);
        DrawRect(new Rect2(Screen(lane.Attacker.Position) - halfSize, halfSize * 2), accent, false, 1.5f);
    }
}
