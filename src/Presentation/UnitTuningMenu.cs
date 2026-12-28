using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>Opening rules editor. Persistence and scene transitions belong to the caller.</summary>
public partial class UnitTuningMenu : CanvasLayer
{
    private static readonly Color Background = new("081411");
    private static readonly Color Panel = new("14241e");
    private static readonly Color PanelRaised = new("1b3027");
    private static readonly Color Border = new("355144");
    private static readonly Color Lime = new("d2f871");
    private static readonly Color Text = new("e7efe3");
    private static readonly Color Muted = new("9db2a4");
    private static readonly (UnitType Type, string Name, string Node)[] Units =
    [
        (UnitType.Soldier, "士兵", "Soldier"), (UnitType.Ranger, "游侠", "Ranger"),
        (UnitType.Sniper, "狙击手", "Sniper"), (UnitType.Flamer, "喷火兵", "Flamer"),
        (UnitType.RocketTrooper, "火箭兵", "RocketTrooper"), (UnitType.Mech, "机甲", "Mech"),
        (UnitType.Mutant, "变种人", "Mutant"), (UnitType.Walker, "行尸", "Walker"),
        (UnitType.Runner, "跑尸", "Runner"), (UnitType.Executive, "高管", "Executive"),
        (UnitType.Chubby, "胖子", "Chubby"), (UnitType.Vaulter, "跃尸", "Vaulter"),
        (UnitType.Spitter, "酸液感染者", "Spitter"), (UnitType.Behemoth, "巨兽", "Behemoth"),
        (UnitType.Giant, "巨人", "Giant")
    ];

    private readonly Dictionary<string, LineEdit> _inputs = new();
    private readonly Dictionary<UnitType, Button> _unitButtons = new();
    private Button _gridButton;
    private bool _editingGrid;
    private Control _root;
    private VBoxContainer _fieldList;
    private ScrollContainer _fieldScroll;
    private Label _status;
    private Label _dirtyLabel;
    private Label _selectedTitle;
    private UnitRules _savedRules;
    private UnitRules _draftRules;
    private UnitType _selectedType = UnitType.Soldier;

    internal event Action<UnitRules, int> Requested;
    internal void OpenLan() => Submit(3);

    public override void _Ready()
    {
        Layer = 30;
        ProcessMode = ProcessModeEnum.Always;
        BuildUi();
        Visible = false;
    }

    internal void Open(UnitRules rules, string warning)
    {
        _savedRules = rules ?? UnitRules.Default;
        _draftRules = _savedRules;
        Visible = true;
        RefreshFields();
        SetStatus(string.IsNullOrWhiteSpace(warning) ? "保存位置   user://units.json     ·     开始对局时自动保存修改。" : warning, false);
        RefreshDirty();
    }

    internal void Saved(UnitRules rules)
    {
        _savedRules = rules ?? _draftRules;
        _draftRules = _savedRules;
        RefreshFields();
        RefreshDirty();
        SetStatus("配置已保存到 user://units.json。", false);
    }

    internal void ShowError(string message) => SetStatus(message, true);

    private void BuildUi()
    {
        _root = new Control { Name = "UnitTuningRoot", AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.Theme = new Theme { DefaultFont = new SystemFont { FontNames = ["PingFang SC", "Microsoft YaHei", "Noto Sans CJK SC"] } };
        AddChild(_root);
        var backdrop = new ColorRect { Name = "Backdrop", Color = Background, AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.AddChild(backdrop);
        var tint = new ColorRect { Name = "BackdropTint", Color = new Color("10241c55"), AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Ignore };
        _root.AddChild(tint);

        var margin = new MarginContainer { Name = "Page", AnchorRight = 1, AnchorBottom = 1 };
        margin.AddThemeConstantOverride("margin_left", 22); margin.AddThemeConstantOverride("margin_right", 22);
        margin.AddThemeConstantOverride("margin_top", 16); margin.AddThemeConstantOverride("margin_bottom", 16);
        _root.AddChild(margin);
        var page = new VBoxContainer(); page.AddThemeConstantOverride("separation", 12); margin.AddChild(page);

        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        header.AddThemeConstantOverride("separation", 16); page.AddChild(header);
        var titleStack = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        titleStack.AddThemeConstantOverride("separation", 1); header.AddChild(titleStack);
        var title = new Label { Text = "开局设置", Name = "Title" }; title.AddThemeFontSizeOverride("font_size", 25); title.AddThemeColorOverride("font_color", Lime); titleStack.AddChild(title);
        var subtitle = new Label { Text = "经济建设与五波防守   /   开局后锁定单位与电网参数", Name = "Subtitle" };
        subtitle.AddThemeFontSizeOverride("font_size", 12); subtitle.AddThemeColorOverride("font_color", Muted); titleStack.AddChild(subtitle);
        _dirtyLabel = new Label { Name = "Dirty", Text = "已保存", VerticalAlignment = VerticalAlignment.Center };
        _dirtyLabel.AddThemeColorOverride("font_color", Muted); header.AddChild(_dirtyLabel);

        var columns = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
        columns.AddThemeConstantOverride("separation", 12); page.AddChild(columns);
        columns.AddChild(BuildCard("规则分类", "7 种守军  ·  8 种感染者", 205));
        var unitCard = (PanelContainer)columns.GetChild(0);
        var unitBody = (VBoxContainer)unitCard.GetChild(0);
        _gridButton = MakeButton("PowerGrid", "电网覆盖", PanelRaised, false);
        _gridButton.Pressed += () => SelectUnit(_selectedType, grid: true);
        unitBody.AddChild(_gridButton);
        var unitScroll = new ScrollContainer { Name = "UnitScroll", SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        unitBody.AddChild(unitScroll);
        var unitList = new VBoxContainer(); unitList.AddThemeConstantOverride("separation", 4); unitList.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; unitScroll.AddChild(unitList);
        foreach (var unit in Units)
        {
            if (unit.Type is UnitType.Soldier or UnitType.Walker)
            {
                var section = new Label { Text = unit.Type == UnitType.Soldier ? "守军" : "感染者" };
                section.AddThemeColorOverride("font_color", Muted);
                section.AddThemeFontSizeOverride("font_size", 12);
                unitList.AddChild(section);
            }
            var button = new Button { Name = unit.Node, Text = unit.Name, Alignment = HorizontalAlignment.Left, CustomMinimumSize = new Vector2(0, 34), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, FocusMode = Control.FocusModeEnum.None };
            button.Pressed += () => SelectUnit(unit.Type);
            _unitButtons[unit.Type] = button; unitList.AddChild(button);
        }

        var editCard = BuildCard("参数设置", "右侧显示允许范围和步长", 0);
        editCard.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        columns.AddChild(editCard);
        var editBody = (VBoxContainer)editCard.GetChild(0);
        _selectedTitle = new Label { Name = "SelectedUnit", Text = "士兵" };
        _selectedTitle.AddThemeFontSizeOverride("font_size", 18); _selectedTitle.AddThemeColorOverride("font_color", Lime); editBody.AddChild(_selectedTitle);
        _fieldScroll = new ScrollContainer { Name = "FieldScroll", SizeFlagsVertical = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        editBody.AddChild(_fieldScroll);
        _fieldList = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _fieldList.AddThemeConstantOverride("separation", 7); _fieldScroll.AddChild(_fieldList);

        var aside = new VBoxContainer { Name = "Aside", CustomMinimumSize = new Vector2(232, 0) };
        aside.AddThemeConstantOverride("separation", 12); columns.AddChild(aside);
        var noteCard = BuildCard("使用说明", "", 0); aside.AddChild(noteCard);
        var notes = (VBoxContainer)noteCard.GetChild(0);
        AddNote(notes, "01", "编辑单位", "切换分类会保留修改。回血比例 0.04 表示每秒恢复 4% 生命。");
        AddNote(notes, "02", "保存和撤销", "开始时自动保存修改。恢复默认值后，仍可撤销。");
        AddNote(notes, "03", "局域网", "本局使用房主的设置，不会覆盖来宾的本地配置。");
        var spacer = new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill }; aside.AddChild(spacer);
        var save = MakeButton("Save", "保存配置", Lime, true); save.Pressed += () => Submit(0); aside.AddChild(save);
        var reset = MakeButton("Reset", "恢复默认值", new Color("243b30"), false); reset.Pressed += ResetDraft; aside.AddChild(reset);
        var undo = MakeButton("UndoDraft", "撤销修改", new Color("243b30"), false); undo.Pressed += UndoDraft; aside.AddChild(undo);

        var footer = new VBoxContainer { Name = "Footer" }; footer.AddThemeConstantOverride("separation", 7); page.AddChild(footer);
        _status = new Label { Name = "Status", Text = "", CustomMinimumSize = new Vector2(0, 22), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _status.AddThemeFontSizeOverride("font_size", 13); footer.AddChild(_status);
        var actions = new HBoxContainer { Name = "Actions" }; actions.AddThemeConstantOverride("separation", 9); footer.AddChild(actions);
        var economy = MakeButton("Economy", "经济与生产", Lime, true); economy.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; economy.Pressed += () => Submit(4); actions.AddChild(economy);
        var developer = MakeButton("Developer", "开发者试玩", new Color("35584b"), false); developer.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; developer.Pressed += () => Submit(5); actions.AddChild(developer);
        var buildingEconomy = MakeButton("BuildingEconomy", "建筑测试地图", new Color("35584b"), false);
        buildingEconomy.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        buildingEconomy.TooltipText = $"营地运营 · {EconomyRules.Initial.Gold} 金、{EconomyRules.Initial.Wood} 木 · 正常费用、科技与工期 · 使用开局电网参数";
        buildingEconomy.Pressed += () => Submit(7);
        actions.AddChild(buildingEconomy);
        var start = MakeButton("Start", "常规五波防守", new Color("243b30"), false); start.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; start.Pressed += () => Submit(1); actions.AddChild(start);
        var heavy = MakeButton("Heavy", "重装试玩", new Color("243b30"), false); heavy.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; heavy.Pressed += () => Submit(2); actions.AddChild(heavy);
        var lan = MakeButton("Lan", "局域网   F2", new Color("243b30"), false); lan.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; lan.Pressed += () => Submit(3); actions.AddChild(lan);
        var trial = MakeButton("BuildingTrial", "满资源试摆", new Color("57452d"), false);
        trial.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        trial.TooltipText = "建筑测试地图 · 满资源、全图供电、全科技、免费建造、瞬时生产 · F7 按规划建造";
        trial.Pressed += () => Submit(6);
        actions.AddChild(trial);
    }

    private PanelContainer BuildCard(string heading, string description, float width)
    {
        var card = new PanelContainer { CustomMinimumSize = new Vector2(width, 0), MouseFilter = Control.MouseFilterEnum.Stop };
        card.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Panel, BorderColor = Border, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8, ContentMarginLeft = 12, ContentMarginRight = 12, ContentMarginTop = 10, ContentMarginBottom = 10 });
        var body = new VBoxContainer(); body.AddThemeConstantOverride("separation", 8); card.AddChild(body);
        var title = new Label { Text = heading }; title.AddThemeFontSizeOverride("font_size", 15); title.AddThemeColorOverride("font_color", Lime); body.AddChild(title);
        if (!string.IsNullOrEmpty(description)) { var detail = new Label { Text = description, AutowrapMode = TextServer.AutowrapMode.WordSmart }; detail.AddThemeFontSizeOverride("font_size", 11); detail.AddThemeColorOverride("font_color", Muted); body.AddChild(detail); }
        return card;
    }

    private static void AddNote(VBoxContainer parent, string number, string heading, string body)
    {
        var box = new VBoxContainer(); box.AddThemeConstantOverride("separation", 2); parent.AddChild(box);
        var title = new Label { Text = number + "   " + heading }; title.AddThemeColorOverride("font_color", Lime); box.AddChild(title);
        var detail = new Label { Text = body, AutowrapMode = TextServer.AutowrapMode.WordSmart }; detail.AddThemeFontSizeOverride("font_size", 12); detail.AddThemeColorOverride("font_color", Muted); box.AddChild(detail);
    }

    private Button MakeButton(string name, string text, Color color, bool primary)
    {
        var button = new Button { Name = name, Text = text, CustomMinimumSize = new Vector2(0, primary ? 42 : 36), FocusMode = Control.FocusModeEnum.All };
        button.AddThemeColorOverride("font_color", primary ? new Color("142116") : Text);
        button.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = color, BorderColor = primary ? Lime : Border, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, CornerRadiusTopLeft = 5, CornerRadiusTopRight = 5, CornerRadiusBottomLeft = 5, CornerRadiusBottomRight = 5, ContentMarginLeft = 10, ContentMarginRight = 10 });
        button.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = primary ? new Color("e0ff8e") : PanelRaised, BorderColor = Lime, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, CornerRadiusTopLeft = 5, CornerRadiusTopRight = 5, CornerRadiusBottomLeft = 5, CornerRadiusBottomRight = 5 });
        return button;
    }

    private void SelectUnit(UnitType type, bool grid = false)
    {
        _draftRules = ReadDraft(out string error);
        if (!string.IsNullOrEmpty(error)) { SetStatus(error, true); return; }
        _selectedType = type;
        _editingGrid = grid;
        SetStatus("切换分类会保留修改，开始对局时自动保存。", false);
        RefreshFields();
        RefreshDirty();
    }

    private IReadOnlyList<UnitStat> CurrentFields() => _editingGrid
        ? [
            new(nameof(PowerGridRules.HeadquartersRadius), "指挥中心（格）", "供电半径", _draftRules.PowerGrid.HeadquartersRadius, 1, UnitRules.MaxPowerRadius, 1),
            new(nameof(PowerGridRules.RelayRadius), "输电塔（格）", "供电半径", _draftRules.PowerGrid.RelayRadius, 1, UnitRules.MaxPowerRadius, 1)
        ]
        : _draftRules.Fields(_selectedType);

    private void RefreshFields()
    {
        _fieldScroll.ScrollVertical = 0;
        foreach (Node child in _fieldList.GetChildren())
        {
            _fieldList.RemoveChild(child);
            child.QueueFree();
        }
        _inputs.Clear();
        var unit = Units.FirstOrDefault(item => item.Type == _selectedType);
        _selectedTitle.Text = _editingGrid ? "电网覆盖" : unit.Name ?? _selectedType.ToString();
        _gridButton.AddThemeColorOverride("font_color", _editingGrid ? Lime : Text);
        foreach (var item in Units)
        {
            var button = _unitButtons[item.Type];
            bool selected = !_editingGrid && item.Type == _selectedType;
            button.AddThemeColorOverride("font_color", selected ? Lime : Text);
            button.AddThemeStyleboxOverride("normal", new StyleBoxFlat
            {
                BgColor = selected ? new Color("294430") : PanelRaised,
                BorderWidthLeft = 3, BorderColor = selected ? Lime : Border, ContentMarginLeft = 12
            });
        }

        var fields = CurrentFields();
        foreach (var group in fields.GroupBy(field => field.Group))
        {
            var heading = new Label { Text = group.Key, Name = "Group_" + SafeName(group.Key) };
            heading.AddThemeColorOverride("font_color", Muted); heading.AddThemeFontSizeOverride("font_size", 12); _fieldList.AddChild(heading);
            foreach (var stat in group)
            {
                var row = new HBoxContainer { Name = "Field_" + SafeName(stat.Key) }; row.AddThemeConstantOverride("separation", 8); _fieldList.AddChild(row);
                var label = new Label { Text = stat.Label, CustomMinimumSize = new Vector2(112, 0), VerticalAlignment = VerticalAlignment.Center, TooltipText = $"范围 {stat.Min}–{stat.Max}，步长 {stat.Step}" };
                label.AddThemeColorOverride("font_color", Text); row.AddChild(label);
                var input = new LineEdit { Name = SafeName(stat.Key), Text = Format(stat.Value), MaxLength = 16, CustomMinimumSize = new Vector2(86, 32), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = HorizontalAlignment.Right, SelectAllOnFocus = true };
                input.AddThemeStyleboxOverride("normal", InputStyle(PanelRaised)); input.AddThemeStyleboxOverride("focus", InputStyle(new Color("243d30")));
                input.TextChanged += _ =>
                {
                    _draftRules = ReadDraft(out string error);
                    RefreshDirty();
                    if (error.Length != 0)
                    {
                        _dirtyLabel.Text = "输入有误";
                        SetStatus(error, true);
                    }
                    else SetStatus("开始对局时自动保存修改。对局过程中无法调参。", false);
                };
                row.AddChild(input);
                var unitText = new Label { Text = $"{Format(stat.Min)}–{Format(stat.Max)} / {Format(stat.Step)}", CustomMinimumSize = new Vector2(104, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
                unitText.AddThemeFontSizeOverride("font_size", 10); unitText.AddThemeColorOverride("font_color", Muted); row.AddChild(unitText);
                _inputs[stat.Key] = input;
            }
        }
        if (_editingGrid)
        {
            AddNote(_fieldList, "01", "经济模式", "除墙外，建筑的每一格都要接入电网。双人共用覆盖，各自结算电量。");
            AddNote(_fieldList, "02", "扩展电网", "输电塔须接入现有电网，完工后延伸覆盖。太阳能站增加 30 电量，不扩大范围。");
            AddNote(_fieldList, "03", "半径限制", "指挥中心半径低于 3 格时无法向外接电。输电塔之间要留 4 格，半径至少 5 格才能逐塔延伸。");
        }
    }

    private static StyleBoxFlat InputStyle(Color fill) => new() { BgColor = fill, BorderColor = Border, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4, ContentMarginLeft = 8, ContentMarginRight = 8 };

    private UnitRules ReadDraft(out string error)
    {
        error = "";
        var changes = new Dictionary<(UnitType Type, string Key), decimal>();
        var grid = _draftRules.PowerGrid;
        foreach (var stat in CurrentFields())
        {
            if (!_inputs.TryGetValue(stat.Key, out var input)) continue;
            string raw = input.Text.Trim();
            if (raw.Length == 0) { error = $"{_selectedTitle.Text} · {stat.Label}不能为空。"; return _draftRules; }
            if (!decimal.TryParse(raw.Replace(',', '.'), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out decimal value))
            { error = $"{_selectedTitle.Text} · {stat.Label}不是有效数字。"; return _draftRules; }
            if (value < stat.Min || value > stat.Max)
            { error = $"{_selectedTitle.Text} · {stat.Label}超出范围（{Format(stat.Min)} 至 {Format(stat.Max)}）。"; return _draftRules; }
            if (stat.Step <= 0 || (value - stat.Min) % stat.Step != 0)
            { error = $"{_selectedTitle.Text} · {stat.Label}不符合步长 {Format(stat.Step)}。"; return _draftRules; }
            if (value == stat.Value) continue;
            if (!_editingGrid) changes[(_selectedType, stat.Key)] = value;
            else if (stat.Key == nameof(PowerGridRules.HeadquartersRadius)) grid = grid with { HeadquartersRadius = (int)value };
            else grid = grid with { RelayRadius = (int)value };
        }
        try
        {
            if (grid != _draftRules.PowerGrid) return _draftRules.WithPowerGrid(grid);
            return changes.Count == 0 ? _draftRules : _draftRules.WithChanges(changes);
        }
        catch (System.IO.InvalidDataException exception) { error = exception.Message; return _draftRules; }
        catch (ArgumentException exception) { error = exception.Message; return _draftRules; }
    }

    private void Submit(int mode)
    {
        _draftRules = ReadDraft(out string error);
        if (!string.IsNullOrEmpty(error)) { SetStatus(error, true); return; }
        RefreshDirty();
        Requested?.Invoke(_draftRules, mode);
    }

    private void ResetDraft()
    {
        _draftRules = UnitRules.Default;
        RefreshFields(); RefreshDirty(); SetStatus("已恢复默认值。保存或开始对局时写入文件。", false);
    }

    private void UndoDraft()
    {
        _draftRules = _savedRules;
        RefreshFields(); RefreshDirty(); SetStatus("草稿已撤销，恢复为最近一次已保存配置。", false);
    }

    private void RefreshDirty()
    {
        if (_dirtyLabel == null) return;
        bool dirty = !RulesMatch(_draftRules, _savedRules);
        _dirtyLabel.Text = dirty ? "● 草稿未保存" : "已保存";
        _dirtyLabel.AddThemeColorOverride("font_color", dirty ? new Color("f4c66a") : Lime);
    }

    private static bool RulesMatch(UnitRules left, UnitRules right)
    {
        if (left.PowerGrid != right.PowerGrid) return false;
        foreach (var unit in Units)
        {
            var a = left.Fields(unit.Type);
            var b = right.Fields(unit.Type);
            if (a.Count != b.Count) return false;
            for (int index = 0; index < a.Count; index++)
                if (a[index].Key != b[index].Key || a[index].Value != b[index].Value) return false;
        }
        return true;
    }

    private void SetStatus(string message, bool isError)
    {
        if (_status == null) return;
        _status.Text = message;
        _status.AddThemeColorOverride("font_color", isError ? new Color("ff9b83") : Muted);
    }

    private static string Format(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    private static string SafeName(string value) => new(value.Select(character => char.IsLetterOrDigit(character) || character == '_' ? character : '_').ToArray());
}
