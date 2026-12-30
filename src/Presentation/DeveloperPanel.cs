using Godot;
using System;

/// <summary>Small, local-only controls for developer trial sessions.</summary>
public partial class DeveloperPanel : CanvasLayer
{
    private static readonly Color Ink = new("101e21ef");
    private static readonly Color Surface = new("1a2d2b");
    private static readonly Color Raised = new("263d38");
    private static readonly Color Border = new("49685d");
    private static readonly Color Lime = new("d2f871");
    private static readonly Color White = new("f1f6e8");
    private static readonly Color Muted = new("b1c5bd");
    private Control _panel;
    private VBoxContainer _body;
    private Button _toggle;
    private Label _notice;
    private Label _speedLabel;
    private Label _stats;
    private int _tick = -1, _zombies = -1;
    private OptionButton _unit;
    private OptionButton _amount;
    private CheckButton _instant, _free;
    private readonly System.Collections.Generic.Dictionary<int, Button> _speeds = new();
    private double _noticeSeconds;
    private CheckButton _routesCheck;
    private int _speed = 1;
    private bool _spawning;
    private bool _showCollision;
    private bool _showRange;
    private bool _showRoutes;
    private bool _showAggro;
    private string _noticeMessage = "";

    internal event Action<int> SpeedRequested;
    internal event Action StepRequested;
    internal event Action FillRequested;
    internal event Action UnlockRequested;
    internal event Action SaveRequested;
    internal event Action LoadRequested;
    internal event Action<bool> InstantRequested;
    internal event Action<bool> FreeRequested;
    internal event Action<UnitType, int> SpawnRequested;

    internal bool ShowCollision => _showCollision;
    internal bool ShowRange => _showRange;
    internal bool ShowRoutes => _showRoutes;
    internal bool ShowAggro => _showAggro;

    public override void _Ready()
    {
        Layer = 30;
        var root = new Control { Name = "DeveloperRoot", AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(root);
        _panel = new PanelContainer
        {
            Name = "DeveloperPanel", AnchorLeft = 0.825f, AnchorRight = 0.825f, AnchorTop = 0,
            OffsetLeft = -322, OffsetRight = -14, OffsetTop = 108, OffsetBottom = 414,
            MouseFilter = Control.MouseFilterEnum.Stop
        };
        _panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat
        {
            BgColor = Ink, BorderColor = Border, BorderWidthLeft = 1, BorderWidthTop = 1,
            BorderWidthRight = 1, BorderWidthBottom = 1, CornerRadiusTopLeft = 8,
            CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8,
            ContentMarginLeft = 10, ContentMarginRight = 10, ContentMarginTop = 8, ContentMarginBottom = 8
        });
        root.AddChild(_panel);
        _body = new VBoxContainer { Name = "DeveloperControls" };
        _body.AddThemeConstantOverride("separation", 5);
        _panel.AddChild(_body);

        var header = new HBoxContainer();
        _body.AddChild(header);
        var title = new Label { Text = "开发者试玩", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        title.AddThemeColorOverride("font_color", Lime); title.AddThemeFontSizeOverride("font_size", 15); header.AddChild(title);
        _speedLabel = new Label { Text = "1×", Name = "CurrentSpeed" };
        _speedLabel.AddThemeColorOverride("font_color", White);
        _speedLabel.AddThemeFontSizeOverride("font_size", 12);
        header.AddChild(_speedLabel);
        var collapse = Button("Fold", "收起 Shift+F1", () => SetExpanded(false));
        collapse.CustomMinimumSize = new Vector2(56, 26); header.AddChild(collapse);

        var speeds = new HBoxContainer { Name = "SpeedControls" };
        speeds.AddThemeConstantOverride("separation", 4); _body.AddChild(speeds);
        AddSpeed(speeds, "Pause", "暂停", 0);
        AddSpeed(speeds, "Speed1", "1×", 1);
        AddSpeed(speeds, "Speed2", "2×", 2);
        AddSpeed(speeds, "Speed4", "4×", 4);
        AddSpeed(speeds, "Speed8", "8×", 8);

        var actions = new HBoxContainer(); actions.AddThemeConstantOverride("separation", 4); _body.AddChild(actions);
        AddAction(actions, "Fill", "填充库存", () => FillRequested?.Invoke());
        AddAction(actions, "Unlock", "解锁科技", () => UnlockRequested?.Invoke());
        AddAction(actions, "Save", "快存", () => SaveRequested?.Invoke());
        AddAction(actions, "Load", "快读", () => LoadRequested?.Invoke());

        var display = new HBoxContainer(); display.AddThemeConstantOverride("separation", 4); _body.AddChild(display);
        AddCheck(display, "碰撞", value => _showCollision = value);
        AddCheck(display, "射程", value => _showRange = value);
        _routesCheck = AddCheck(display, "路径", value => _showRoutes = value);
        AddCheck(display, "仇恨", value => _showAggro = value);

        var spawnRow = new HBoxContainer(); spawnRow.AddThemeConstantOverride("separation", 5); _body.AddChild(spawnRow);
        _unit = new OptionButton { FocusMode = Control.FocusModeEnum.None, Name = "SpawnType", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var (type, text) in new (UnitType, string)[]
        {
            (UnitType.Walker, "行尸"), (UnitType.Runner, "跑尸"), (UnitType.Executive, "高管"),
            (UnitType.Chubby, "胖子"), (UnitType.Vaulter, "跃尸"), (UnitType.Spitter, "酸液感染者"),
            (UnitType.Behemoth, "巨兽"), (UnitType.Giant, "巨人")
        }) _unit.AddItem(text, (int)type);
        _unit.AddThemeFontSizeOverride("font_size", 13);
        spawnRow.AddChild(_unit);
        _amount = new OptionButton { FocusMode = Control.FocusModeEnum.None, Name = "SpawnAmount", CustomMinimumSize = new Vector2(58, 0) };
        foreach (int amount in new[] { 1, 5, 10, 20, 50, 100 }) _amount.AddItem(amount.ToString(), amount);
        _amount.AddThemeFontSizeOverride("font_size", 13);
        _amount.Select(2); spawnRow.AddChild(_amount);
        var spawn = Button("Spawn", "放置", () =>
        {
            SpawnRequested?.Invoke((UnitType)_unit.GetSelectedId(), _amount.GetSelectedId());
        });
        spawn.CustomMinimumSize = new Vector2(66, 30);
        spawnRow.AddChild(spawn);

        var options = new HBoxContainer(); options.AddThemeConstantOverride("separation", 4); _body.AddChild(options);
        _instant = AddCheck(options, "瞬时生产", value => InstantRequested?.Invoke(value));
        _instant.Name = "Instant";
        _instant.TooltipText = "下一有效步完成建造、升级、研究和训练。暂停时需要先恢复时间。";
        _free = AddCheck(options, "自由建造", value => FreeRequested?.Invoke(value));
        _free.Name = "FreeBuild";
        _free.TooltipText = "免费建造、升级、训练，跳过产能及科技前置。仍需合法选址和电网覆盖。";
        var time = new HBoxContainer();
        _body.AddChild(time);
        _stats = new Label { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _stats.AddThemeFontSizeOverride("font_size", 12);
        _stats.AddThemeColorOverride("font_color", White);
        time.AddChild(_stats);
        var step = Button("Step", "单步  .", () => StepRequested?.Invoke());
        step.CustomMinimumSize = new Vector2(66, 26);
        time.AddChild(step);
        var legend = new Label { Text = "青色 守军     橙色 感染者 / 目标     红色 反击来源" };
        legend.AddThemeColorOverride("font_color", Muted);
        legend.AddThemeFontSizeOverride("font_size", 11);
        _body.AddChild(legend);
        var shortcuts = new Label { Name = "ShortcutHelp", Text = "P 选兵巡逻 / 未选兵暂停    F4 路径    F5 快存    F9 快读" };
        shortcuts.AddThemeColorOverride("font_color", Muted); shortcuts.AddThemeFontSizeOverride("font_size", 11); _body.AddChild(shortcuts);
        _notice = new Label { Name = "Notice", Text = "", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _notice.AddThemeColorOverride("font_color", Lime); _notice.AddThemeFontSizeOverride("font_size", 12); _body.AddChild(_notice);

        _toggle = Button("DeveloperToggle", "开发者面板", () => SetExpanded(true));
        _toggle.AnchorLeft = 0.825f; _toggle.AnchorRight = 0.825f; _toggle.AnchorTop = 0;
        _toggle.OffsetLeft = -322; _toggle.OffsetRight = -14; _toggle.OffsetTop = 86; _toggle.OffsetBottom = 122;
        _toggle.Visible = false; root.AddChild(_toggle);
        Sync(_speed, false, false, false);
    }

    private string _summary = "开发者试玩";

    internal void AddBuildingTools(Action toggle, Action build, bool economy)
    {
        _summary = economy ? "营地运营   F6 规划线" : "F6 规划线   F7 按图建造";
        var row = new HBoxContainer();
        _body.AddChild(row);
        AddAction(row, "TogglePlan", "规划线  F6", toggle);
        AddAction(row, "BuildPlan", "按图建造  F7", build);
        RefreshFold();
    }

    internal void Sync(int speed, bool instant, bool spawning, bool free)
    {
        _speed = speed;
        _spawning = spawning;
        _speedLabel.Text = spawning ? "正在放置" : speed == 0 ? "已暂停" : $"{speed}×";
        _instant.SetPressedNoSignal(instant);
        _free.SetPressedNoSignal(free);
        foreach (var (rate, button) in _speeds)
            button.SetPressedNoSignal(rate == speed);
        RefreshFold();
    }

    private void RefreshFold()
    {
        string speed = _speed == 0 ? "暂停" : $"{_speed}×";
        string summary = _noticeSeconds > 0 ? _noticeMessage : _spawning ? "放置感染者 · 右键退出" : _summary;
        _toggle.Text = $"{summary}    {speed}   ·   Shift+F1 展开";
    }

    public override void _Process(double delta)
    {
        if (_noticeSeconds <= 0) return;
        _noticeSeconds -= delta;
        if (_noticeSeconds <= 0)
        {
            _notice.Text = _spawning ? "左键放置，右键或 Esc 取消" : "";
            RefreshFold();
        }
    }

    internal void TogglePanel() => SetExpanded(!_panel.Visible);

    internal void UpdateStats(int tick, int zombies)
    {
        if (_tick == tick && _zombies == zombies) return;
        (_tick, _zombies) = (tick, zombies);
        int seconds = tick / UnitWorld.TicksPerSecond;
        _stats.Text = $"{seconds / 60:00}:{seconds % 60:00}    第 {tick} 步    感染者 {zombies}";
    }

    internal void ToggleRoutes()
    {
        _showRoutes = !_showRoutes;
        _routesCheck?.SetPressedNoSignal(_showRoutes);
    }

    internal void Notice(string message)
    {
        _noticeMessage = message;
        _notice.Text = message;
        _noticeSeconds = 3;
        RefreshFold();
    }

    internal bool Contains(Vector2 screen) => Visible && ((_panel.Visible && _panel.GetGlobalRect().HasPoint(screen)) ||
        (_toggle.Visible && _toggle.GetGlobalRect().HasPoint(screen)));

    private void SetExpanded(bool expanded)
    {
        _panel.Visible = expanded;
        _toggle.Visible = !expanded;
    }

    private void AddSpeed(HBoxContainer parent, string name, string label, int speed)
    {
        var button = Button(name, label, () => SpeedRequested?.Invoke(speed));
        button.ToggleMode = true;
        button.AddThemeStyleboxOverride("pressed", new StyleBoxFlat { BgColor = Lime, CornerRadiusTopLeft = 4,
            CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
        button.AddThemeColorOverride("font_pressed_color", Ink);
        _speeds.Add(speed, button);
        button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; parent.AddChild(button);
    }

    private void AddAction(HBoxContainer parent, string name, string label, Action action)
    {
        var button = Button(name, label, action); button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; parent.AddChild(button);
    }

    private CheckButton AddCheck(HBoxContainer parent, string label, Action<bool> changed)
    {
        var check = new CheckButton { FocusMode = Control.FocusModeEnum.None, Text = label, ButtonPressed = false, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        check.AddThemeFontSizeOverride("font_size", 11); check.Toggled += value => changed(value); parent.AddChild(check);
        return check;
    }

    private Button Button(string name, string text, Action pressed)
    {
        var button = new Button { Name = name, Text = text, CustomMinimumSize = new Vector2(0, 27), FocusMode = Control.FocusModeEnum.None,
            MouseFilter = Control.MouseFilterEnum.Stop };
        button.AddThemeFontSizeOverride("font_size", 12);
        button.AddThemeColorOverride("font_color", White);
        button.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = Raised, BorderColor = Border, BorderWidthLeft = 1,
            BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
        button.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = Surface, BorderColor = Lime, BorderWidthLeft = 1,
            BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4,
            CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4 });
        button.Pressed += pressed;
        return button;
    }
}
