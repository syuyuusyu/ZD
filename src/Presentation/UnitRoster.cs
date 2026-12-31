using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class MapHud
{
    internal static readonly UnitType[] UnitRank = [UnitType.Mutant, UnitType.Mech, UnitType.RocketTrooper,
        UnitType.Flamer, UnitType.Sniper, UnitType.Soldier, UnitType.Ranger];
    private static readonly string[] UnitNames = ["变种人", "重型机甲", "火箭兵", "喷火兵", "狙击手", "士兵", "游侠"];
    private static int Rank(Unit unit) => Array.IndexOf(UnitRank, unit.Definition.Type);
    private readonly List<Unit> _members = [];
    private readonly List<(Rect2 Area, int Id)> _portraits = [];
    private readonly List<int> _filteredFrom = [];
    private readonly HashSet<int> _filteredSelection = [];
    private readonly Texture2D _rosterUnitAtlas = GD.Load<Texture2D>("res://assets/units/combat-eight.png");
    private int _rosterRow, _maxRow;

    private static Rect2 GroupRect(int n, float y) => new(280 + (n - 1) * 90, y - 53, 84, 50);
    public int GroupAt(Vector2 point)
    {
        if (_orders == null) return 0;
        var p = ToDeck(point);
        if (p.Y < DeckTop - 53 || p.Y >= DeckTop) return 0;
        int n = (int)((p.X - 280) / 90) + 1;
        return n is >= 1 and <= 9 && (n <= 3 || _orders.GroupCount(n) > 0) && GroupRect(n, DeckTop).HasPoint(p) ? n : 0;
    }

    private void DrawGroups(float y)
    {
        for (int n = 1; n <= 9; n++)
        {
            int count = _orders.GroupCount(n);
            if (count == 0 && n > 3) continue;
            var rect = GroupRect(n, y);
            Panel(rect, n == _orders.ActiveGroup);
            Text(rect.Position.X + 9, y - 21, n.ToString(), count > 0 ? MatchGold : Edge, 18);
            Unit leader = null;
            foreach (int id in _orders.GroupMembers(n))
                if (_economyWorld.Units.TryGetValue(id, out var unit) && (leader == null || Rank(unit) < Rank(leader)))
                    leader = unit;
            if (leader != null) HudIcon(new Rect2(rect.Position.X + 32, y - 49, 42, 42), leader.Definition.Type.ToString());
            AddSlot(rect, 0, count > 0 ? $"编队 {n} · {count} 人 · 双击定位" : $"Ctrl + {n} 保存当前编队");
        }
    }

    private static string ReadOrder(Unit u) => u.Burning ? "燃烧中" : u.Waiting ? "等待开路" :
        u.Holding ? "坚守" : u.TargetId != 0 ? "交战中" : OrderLabel(u.Orders.TryPeek(out var order) ? order : null);

    private void DrawRoster(float y)
    {
        _members.Clear();
        _portraits.Clear();
        foreach (int id in _orders.Selected)
            if (_economyWorld.Units.TryGetValue(id, out var unit)) _members.Add(unit);
        _holding = _members.Count > 0 && _members[0].Holding;
        _mixed = false;
        foreach (var member in _members)
            if (member.Holding != _holding) _mixed = true;
        if (_members.Count == 0)
        {
            if (_orders.InspectedEnemy is Unit current)
            {
                _filteredFrom.Clear();
                _filteredSelection.Clear();
                DrawInfected(current, y);
                return;
            }
            Text(308, y + 58, "未选中单位", _white, 24);
            Text(308, y + 100, "拖框优先选守军和防御建筑，双击选同类，Shift 追加，右键移动。", _muted, 17);
            Text(308, y + 139, "B 建造    Ctrl + 数字 编队    双按数字定位    Tab 切类型    F1 视角    按住 Alt 显示血条", MatchMint, 16);
            string room = LocalPlayer != 0 ? $"P{LocalPlayer} · F2 房间" :
                _overviewMap.RandomEconomy ? "Shift + R 返回设置" :
                _overviewMap.BattleLayout != null ? "Shift + R 重新部署" :
                _economyWorld.DeveloperEnabled ? "Shift + F1 试玩工具" : "F2 联机";
            if (_overviewMap.RandomEconomy)
                Text(308, y + 184, $"地图 {_overviewMap.BuildArea.Size.X} 格   ·   种子 {_overviewMap.BattleLayout.Seed}   ·   {room}", _muted, 15);
            else Text(308, y + 184, $"守军  {_unitCount}    ·    {(_mutedAudio ? "V 开启声音" : "V 静音")}    ·    {room}    ·    F11 全屏", _muted, 15);
            if (_economyMode) DrawEconomyHover(new Vector2(758, y + 149));
            return;
        }
        if (_members.Count == 1)
        {
            DrawSoldier(_members[0], y);
            if (_filteredFrom.Count > 0)
            {
                var back = new Rect2(907, y + 171, 151, 30);
                Panel(back);
                Text(920, y + 192, "返回混编小队", MatchMint, 15);
                _portraits.Add((back, 0));
            }
            return;
        }
        _members.Sort((a, b) => Rank(a) != Rank(b) ? Rank(a).CompareTo(Rank(b)) : a.Id.CompareTo(b.Id));
        Text(298, y + 42, $"部队  {_members.Count}", _white, 19);
        float x = 401;
        for (int i = 0; i < _members.Count;)
        {
            int rank = Rank(_members[i]), start = i++;
            while (i < _members.Count && Rank(_members[i]) == rank) i++;
            string label = $"{UnitNames[rank]} {i - start}";
            float w = _font.GetStringSize(label, fontSize: 15).X + 14;
            var filter = new Rect2(x, y + 20, w, 30);
            bool active = _selectionUnitType == UnitRank[rank];
            Panel(filter, active);
            Text(x + 7, y + 41, label, active ? MatchGold : MatchMint, 15);
            _portraits.Add((filter, -1 - rank));
            x += w + 6;
        }
        int columns = _members.Count <= 26 ? 13 : _members.Count <= 57 ? 19 : 25;
        int rows = columns == 13 ? 2 : columns == 19 ? 3 : 4;
        _maxRow = Math.Max(0, (_members.Count + columns - 1) / columns - rows);
        _rosterRow = Math.Min(_rosterRow, _maxRow);
        float step = 764f / columns, height = 144f / rows;
        if (_maxRow > 0) Text(960, y + 42, $"滚轮 {_rosterRow + 1}/{_maxRow + 1}", MatchGold, 14);
        for (int j = 0; j < rows * columns && j + _rosterRow * columns < _members.Count; j++)
        {
            var unit = _members[j + _rosterRow * columns];
            var r = new Rect2(298 + j % columns * step, y + 56 + j / columns * height, step - 3, height - 3);
            DrawRect(r, new Color("0e1d21"));
            float side = Mathf.Min(r.Size.X - 4, r.Size.Y - 9);
            HudIcon(new Rect2(r.GetCenter().X - side / 2, r.Position.Y + 2, side, side), unit.Definition.Type.ToString());
            var bar = new Rect2(r.Position.X + 2, r.End.Y - 5, r.Size.X - 4, 4);
            Meter(bar, unit.Health, unit.Definition.MaxHealth, MatchMint);
            _portraits.Add((r, unit.Id));
        }
    }

    private void DrawSelectionType(float y)
    {
        if (_selectionTypeCount < 2 || _mode != CommandMode.Normal) return;
        string name = _selectionUnitType is UnitType type ? UnitNames[Array.IndexOf(UnitRank, type)] :
            EconomyBuildingName(_selectionBuildingType.Value);
        Text(1110, y + 151, name, MatchGold, 17);
        Text(1110, y + 185, $"Tab 切换  {_selectionTypeIndex + 1}/{_selectionTypeCount}", MatchMint, 15);
    }

    private void Meter(Rect2 area, int current, int maximum, Color color, Color? background = null)
    {
        DrawRect(area, background ?? new Color("bb413c"));
        float amount = Mathf.Clamp((float)current / Math.Max(1, maximum), 0, 1);
        if (amount > 0) DrawRect(new Rect2(area.Position, new Vector2(area.Size.X * amount, area.Size.Y)), color);
    }

    private void DrawSoldier(Unit u, float y)
    {
        var d = u.Definition;
        HudIcon(new Rect2(297, y + 29, 162, 162), d.Type.ToString());
        Text(478, y + 54, UnitNames[Rank(u)], _white, 26);
        Text(603, y + 53, (u.Veteran ? "老兵 · " : "") + ReadOrder(u), MatchMint, 16);
        HudIcon(new Rect2(478, y + 72, 21, 21), "hp");
        Text(507, y + 89, $"生命      {u.Health} / {d.MaxHealth}", _white, 17);
        Meter(new Rect2(478, y + 102, 237, 9), u.Health, d.MaxHealth, MatchMint);
        if (d.VeteranThreshold > 0)
        {
            HudIcon(new Rect2(478, y + 128, 21, 21), "xp");
            Text(507, y + 145, $"经验      {u.Experience} / {d.VeteranThreshold}", MatchGold, 17);
            DrawRect(new Rect2(478, y + 157, 237, 8), _ink);
            DrawRect(new Rect2(478, y + 157, 237 * Mathf.Min(1, (float)u.Experience / d.VeteranThreshold), 8), MatchGold);
        }
        Text(478, y + 192, d.Type == UnitType.Sniper ? "优先攻击高威胁目标" : "优先攻击最近目标", _muted, 15);
        DrawUnitStats(u, y);
    }

    private void DrawUnitStats(Unit u, float y)
    {
        var d = u.Definition;
        var weapon = u.Weapon;
        void Stat(int i, string icon, string label, string value)
        {
            float x = 743 + i % 2 * 163, top = y + 32 + i / 2 * 55;
            if (icon == "sight")
            {
                var center = new Vector2(x + 12, top + 12);
                DrawArc(center + Vector2.Down * 6, 12, -2.62f, -0.52f, 16, _muted, 2, true);
                DrawArc(center + Vector2.Up * 6, 12, 0.52f, 2.62f, 16, _muted, 2, true);
                DrawCircle(center, 3, _muted);
            }
            else HudIcon(new Rect2(x, top, 24, 24), icon);
            Text(x + 31, top + 19, label, _muted, 15);
            Text(x + 75, top + 19, value, _white, 17);
        }
        Stat(0, "dmg", "伤害", weapon.Damage.ToString());
        Stat(1, "armor", "护甲", $"{d.Defense.Physical}%");
        int bonus = _economyWorld.GarrisonBonus(u);
        Stat(2, "target", "射程", bonus > 0 ? $"{weapon.AttackRange + bonus:0.##} (+{bonus})" : $"{weapon.AttackRange:0.##}");
        Stat(3, "speed", "移速", $"{d.MoveSpeed:0.##}");
        Stat(4, "rate", "攻速", $"{UnitWorld.TicksPerSecond / (float)weapon.AttackTicks:0.##}/秒");
        if (u.IsZombie) Stat(5, "sight", "视野", $"{d.SightRange:0.##}");
        else Stat(5, "noise", "噪音", $"{weapon.NoiseRadius:0.##}");
    }

    private void DrawInfected(Unit u, float y)
    {
        var d = u.Definition;
        DrawRect(new Rect2(291, y + 20, 773, 182), new Color("1c171b"));
        DrawRect(new Rect2(291, y + 20, 5, 182), new Color("c65a58"));
        var portrait = new Rect2(305, y + 31, 150, 150);
        DrawRect(portrait, new Color("302126"));
        int column = UnitArt.Column(0, UnitArt.Facing.DownRight);
        int row = UnitArt.Row(d.Type, u.Id);
        var source = new Rect2(column * UnitArt.Cell, row * UnitArt.Cell, UnitArt.Cell, UnitArt.Cell);
        DrawTextureRectRegion(_rosterUnitAtlas, portrait, source);

        Text(474, y + 52, UnitTuningMenu.UnitName(d.Type), _white, 25);
        Text(474, y + 76, $"感染者  ·  {InfectedState(u)}", new Color("e58b83"), 16);
        HudIcon(new Rect2(474, y + 88, 21, 21), "hp");
        Text(503, y + 105, $"生命      {u.Health} / {d.MaxHealth}", _white, 17);
        Meter(new Rect2(474, y + 118, 237, 9), u.Health, d.MaxHealth, new Color("ff7054"), new Color("513337"));
        Text(474, y + 151, u.Assailant ? "来源  ·  尸潮进攻" : "来源  ·  游荡感染者", _muted, 16);
        Text(474, y + 181, "Esc  取消选择", new Color("e58b83"), 14);

        DrawUnitStats(u, y);
    }

    private static string InfectedState(Unit u)
    {
        string state = u.State switch
        {
            ZombieState.Idle => "静止",
            ZombieState.Wander => "游荡",
            ZombieState.Investigate => "调查",
            ZombieState.Chase => "追击",
            ZombieState.Attack => "攻击",
            ZombieState.Assault => "进攻",
            ZombieState.Windup => "攻击准备",
            ZombieState.Vaulting => "跳跃",
            _ => "活动中"
        };
        return u.Burning ? $"燃烧 · {state}" : state;
    }

    internal void ScrollRoster(Vector2 screen, int delta)
    {
        if (!new Rect2(280, DeckTop + 10, 800, 202).HasPoint(ToDeck(screen))) return;
        _rosterRow = Math.Clamp(_rosterRow + delta, 0, _maxRow);
        QueueRedraw();
    }

    internal bool SelectMember(Vector2 screen)
    {
        if (_buildingSelectionCount != 0 || !_selection.SetEquals(_orders.Selected)) return false;
        var p = ToDeck(screen);
        foreach (var (area, id) in _portraits)
        {
            if (!area.HasPoint(p)) continue;
            if (id > 0)
            {
                if (!_orders.Selected.Contains(id)) return false;
                _orders.SelectMembers([id]);
                _filteredFrom.Clear();
            }
            else
            {
                int rank = -id - 1;
                if (_filteredFrom.Count > 0 && (id == 0 || _members.All(u => Rank(u) == rank)))
                {
                    _orders.SelectMembers(_filteredFrom);
                    _filteredFrom.Clear();
                }
                else if (id < 0 && _members.Any(u => Rank(u) != rank))
                {
                    _filteredFrom.Clear();
                    _filteredFrom.AddRange(_orders.Selected);
                    _filteredSelection.Clear();
                    foreach (var unit in _members) if (Rank(unit) == rank) _filteredSelection.Add(unit.Id);
                    _orders.SelectMembers(_filteredSelection);
                }
            }
            return true;
        }
        return false;
    }
}
