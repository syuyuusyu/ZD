using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>Opening rules editor. Persistence and scene transitions belong to the caller.</summary>
public partial class UnitTuningMenu : CanvasLayer
{
    internal const int FormalGameMode = 9;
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
    private readonly Dictionary<UnitType, LineEdit> _battleInputs = new();
    private readonly Dictionary<UnitType, int> _battleForces = new()
    {
        [UnitType.Soldier] = 40, [UnitType.Ranger] = 20, [UnitType.Sniper] = 10,
        [UnitType.Flamer] = 10, [UnitType.RocketTrooper] = 8, [UnitType.Mech] = 6, [UnitType.Mutant] = 6
    };
    private Button _gridButton;
    private bool _editingGrid;
    private Control _root;
    private Control _mainPage;
    private Control _battlePage;
    private Control _randomPage;
    private Control _loadPage;
    private VBoxContainer _saveList;
    private Label _saveEmpty;
    private ScrollContainer _saveScroll;
    private PanelContainer _saveCard;
    private bool _formalSetup;
    private Label _randomTitle;
    private Button _randomStart;
    private LineEdit _mapSideInput;
    private LineEdit _mapSeedInput;
    private OptionButton _mapThemeInput;
    private OptionButton _difficultyInput;
    private Label _randomStatus;
    private Label _battleStatus;
    private VBoxContainer _fieldList;
    private ScrollContainer _fieldScroll;
    private Label _status;
    private Label _dirtyLabel;
    private Label _selectedTitle;
    private UnitRules _savedRules;
    private UnitRules _draftRules;
    private UnitType _selectedType = UnitType.Soldier;

    internal event Action<UnitRules, int> Requested;
    internal event Action<string> LoadRequested;
    internal bool CanQuickLoad => _mainPage.Visible;
    internal IReadOnlyDictionary<UnitType, int> BattleForces => _battleForces;
    internal int MapSide { get; private set; }
    internal int MapSeed { get; private set; }
    internal HordeDifficulty SelectedDifficulty => _difficultyInput == null
        ? HordeDifficulty.Maximum : (HordeDifficulty)_difficultyInput.GetSelectedId();
    internal MapTheme SelectedTheme => _mapThemeInput.GetSelectedId() switch
    {
        1 => MapTheme.City,
        2 => MapTheme.LastLights,
        _ => MapTheme.Default
    };
    internal void OpenLan()
    {
        if (!_formalSetup && !_loadPage.Visible) Submit(3);
    }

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
        SetStatus(string.IsNullOrWhiteSpace(warning) ? "测试配置   user://units.json     ·     进入测试或局域网时自动保存修改。" : warning, false);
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

    internal void ShowError(string message)
    {
        CloseBattleSetup();
        CloseRandomMapSetup();
        CloseLoadSetup();
        SetStatus(message, true);
    }

    internal void SetSaveFiles(string[] names)
    {
        foreach (Node child in _saveList.GetChildren()) child.Free();
        _saveEmpty.Visible = names.Length == 0;
        _saveScroll.Visible = names.Length != 0;
        for (int index = 0; index < names.Length; index++)
        {
            string fileName = names[index];
            var button = MakeButton("Save_" + index, fileName, PanelRaised, false);
            button.Alignment = HorizontalAlignment.Left;
            button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            button.ClipText = true;
            button.TooltipText = fileName;
            button.Pressed += () => SelectSave(fileName);
            _saveList.AddChild(button);
        }
    }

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
        _mainPage = margin;
        margin.AddThemeConstantOverride("margin_left", 22); margin.AddThemeConstantOverride("margin_right", 22);
        margin.AddThemeConstantOverride("margin_top", 16); margin.AddThemeConstantOverride("margin_bottom", 16);
        _root.AddChild(margin);
        var page = new VBoxContainer(); page.AddThemeConstantOverride("separation", 12); margin.AddChild(page);

        var header = new HBoxContainer { CustomMinimumSize = new Vector2(0, 52) };
        header.AddThemeConstantOverride("separation", 16); page.AddChild(header);
        var titleStack = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        titleStack.AddThemeConstantOverride("separation", 1); header.AddChild(titleStack);
        var title = new Label { Text = "开局设置", Name = "Title" }; title.AddThemeFontSizeOverride("font_size", 25); title.AddThemeColorOverride("font_color", Lime); titleStack.AddChild(title);
        var subtitle = new Label { Text = "正式游戏使用内置单位和电网参数，不会应用或保存下方的测试修改。", Name = "Subtitle" };
        subtitle.AddThemeFontSizeOverride("font_size", 12); subtitle.AddThemeColorOverride("font_color", Muted); titleStack.AddChild(subtitle);
        _dirtyLabel = new Label { Name = "Dirty", Text = "已保存", VerticalAlignment = VerticalAlignment.Center };
        _dirtyLabel.AddThemeColorOverride("font_color", Muted); header.AddChild(_dirtyLabel);
        var formal = MakeButton("FormalGame", "正式游戏", Lime, true);
        formal.CustomMinimumSize = new Vector2(160, 42);
        formal.TooltipText = "单人百日生存 · 随机地图 · 战争迷雾 · 10 波尸潮";
        formal.Pressed += () => OpenRandomMapSetup(formal: true);
        header.AddChild(formal);
        var load = MakeButton("LoadSave", "读取存档", new Color("35584b"), false);
        load.CustomMinimumSize = new Vector2(126, 42);
        load.Pressed += OpenLoadSetup;
        header.AddChild(load);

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
        AddNote(notes, "02", "保存和撤销", "进入测试或局域网时自动保存。恢复默认值后，仍可撤销。");
        AddNote(notes, "03", "局域网", "本局使用房主的设置，不会覆盖来宾的本地配置。");
        var spacer = new Control { SizeFlagsVertical = Control.SizeFlags.ExpandFill }; aside.AddChild(spacer);
        var save = MakeButton("Save", "保存配置", Lime, true); save.Pressed += () => Submit(0); aside.AddChild(save);
        var reset = MakeButton("Reset", "恢复默认值", new Color("243b30"), false); reset.Pressed += ResetDraft; aside.AddChild(reset);
        var undo = MakeButton("UndoDraft", "撤销修改", new Color("243b30"), false); undo.Pressed += UndoDraft; aside.AddChild(undo);

        var footer = new VBoxContainer { Name = "Footer" }; footer.AddThemeConstantOverride("separation", 7); page.AddChild(footer);
        _status = new Label { Name = "Status", Text = "", CustomMinimumSize = new Vector2(0, 22), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _status.AddThemeFontSizeOverride("font_size", 13); footer.AddChild(_status);
        var actions = new HBoxContainer { Name = "Actions" }; actions.AddThemeConstantOverride("separation", 9); footer.AddChild(actions);
        var economy = MakeButton("Economy", "经济与生产", new Color("35584b"), false);
        economy.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        economy.TooltipText = "使用自定义单位和电网参数测试百日生存";
        economy.Pressed += () => OpenRandomMapSetup(formal: false);
        actions.AddChild(economy);
        var developer = MakeButton("Developer", "开发者试玩", new Color("35584b"), false); developer.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; developer.Pressed += () => Submit(5); actions.AddChild(developer);
        var buildingEconomy = MakeButton("BuildingEconomy", "建筑测试地图", new Color("35584b"), false);
        buildingEconomy.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        buildingEconomy.TooltipText = $"营地运营 · {EconomyRules.Initial.Gold} 金、{EconomyRules.Initial.Wood} 木 · 正常费用、科技与工期 · 使用开局电网参数";
        buildingEconomy.Pressed += () => Submit(7);
        actions.AddChild(buildingEconomy);
        var start = MakeButton("Start", "常规防守测试", new Color("243b30"), false); start.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; start.Pressed += () => Submit(1); actions.AddChild(start);
        var heavy = MakeButton("Heavy", "重装试玩", new Color("243b30"), false); heavy.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; heavy.Pressed += () => Submit(2); actions.AddChild(heavy);
        var lan = MakeButton("Lan", "局域网   F2", new Color("243b30"), false); lan.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; lan.Pressed += () => Submit(3); actions.AddChild(lan);
        var trial = MakeButton("BuildingTrial", "满资源试摆", new Color("57452d"), false);
        trial.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        trial.TooltipText = "建筑测试地图 · 满资源、全图供电、全科技、免费建造、瞬时生产 · F7 按规划建造";
        trial.Pressed += () => Submit(6);
        actions.AddChild(trial);

        var battleTrial = MakeButton("BattleTrial", "战斗测试地图", new Color("57452d"), false);
        battleTrial.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        battleTrial.TooltipText = "200×200 战斗测试地图 · 随机地形 · 10,000 只游荡丧尸 · 开局暂停";
        battleTrial.Pressed += OpenBattleSetup;
        actions.AddChild(battleTrial);

        BuildBattleSetup();
        BuildRandomMapSetup();
        BuildLoadSetup();
    }

    private void BuildBattleSetup()
    {
        var center = new CenterContainer { Name = "BattleSetup", AnchorRight = 1, AnchorBottom = 1, Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _battlePage = center;
        _root.AddChild(center);
        var card = new PanelContainer { CustomMinimumSize = new Vector2(700, 0), MouseFilter = Control.MouseFilterEnum.Stop };
        card.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Panel, BorderColor = Border, BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8, ContentMarginLeft = 22, ContentMarginRight = 22, ContentMarginTop = 18, ContentMarginBottom = 18 });
        center.AddChild(card);
        var body = new VBoxContainer(); body.AddThemeConstantOverride("separation", 10); card.AddChild(body);
        var title = new Label { Text = "战斗测试地图", Name = "BattleTitle" };
        title.AddThemeFontSizeOverride("font_size", 24); title.AddThemeColorOverride("font_color", Lime); body.AddChild(title);
        var description = new Label { Text = "200×200 随机地形 · 10,000 只游荡丧尸，含巨兽 10～19 只、巨人 8～9 只", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        description.AddThemeColorOverride("font_color", Muted); body.AddChild(description);
        var deployment = new Label { Text = "守军在左下角 40×40 空地自动列阵。开局暂停，可先下达移动指令，按空格开战。", Name = "BattleHint" };
        deployment.AddThemeColorOverride("font_color", Text); body.AddChild(deployment);
        var rows = new GridContainer { Name = "BattleForces", Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        rows.AddThemeConstantOverride("h_separation", 18); rows.AddThemeConstantOverride("v_separation", 4); body.AddChild(rows);
        var icons = GD.Load<Texture2D>("res://assets/hud/command-deck.png");
        foreach (var unit in Units)
        {
            if (!_battleForces.TryGetValue(unit.Type, out int count)) continue;
            var row = new HBoxContainer { CustomMinimumSize = new Vector2(0, 38), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", 8);
            row.AddChild(new TextureRect
            {
                Texture = new AtlasTexture { Atlas = icons, Region = MapHud.IconRegion(unit.Node) },
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                CustomMinimumSize = new Vector2(38, 38), TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps
            });
            var label = new Label { Text = unit.Name, CustomMinimumSize = new Vector2(90, 0), VerticalAlignment = VerticalAlignment.Center };
            label.AddThemeColorOverride("font_color", Text); row.AddChild(label);
            var input = new LineEdit { Name = "Battle" + unit.Node, Text = count.ToString(CultureInfo.InvariantCulture), MaxLength = 6, CustomMinimumSize = new Vector2(110, 32), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = HorizontalAlignment.Right, SelectAllOnFocus = true };
            input.AddThemeStyleboxOverride("normal", InputStyle(PanelRaised)); input.AddThemeStyleboxOverride("focus", InputStyle(new Color("243d30")));
            input.TextChanged += _ => ValidateBattleForces();
            row.AddChild(input); rows.AddChild(row); _battleInputs[unit.Type] = input;
        }
        _battleStatus = new Label { Name = "BattleStatus", CustomMinimumSize = new Vector2(0, 22), AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _battleStatus.AddThemeColorOverride("font_color", Lime); body.AddChild(_battleStatus);
        var actions = new HBoxContainer(); actions.AddThemeConstantOverride("separation", 10); body.AddChild(actions);
        var back = MakeButton("BattleBack", "返回开局设置", new Color("243b30"), false);
        back.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; back.Pressed += CloseBattleSetup; actions.AddChild(back);
        var start = MakeButton("BattleStart", "进入战斗测试", Lime, true);
        start.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill; start.Pressed += () => Submit(8); actions.AddChild(start);
    }

    private void OpenBattleSetup()
    {
        _draftRules = ReadDraft(out string error);
        if (error.Length > 0) { SetStatus(error, true); return; }
        _mainPage.Visible = false;
        _battlePage.Visible = true;
        ValidateBattleForces();
    }

    private void BuildRandomMapSetup()
    {
        var center = new CenterContainer { Name = "RandomSetup", AnchorRight = 1, AnchorBottom = 1,
            Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _randomPage = center;
        _root.AddChild(center);
        var card = new PanelContainer { CustomMinimumSize = new Vector2(0, 0), MouseFilter = Control.MouseFilterEnum.Stop };
        card.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        card.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Panel, BorderColor = Border,
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8,
            CornerRadiusBottomRight = 8, ContentMarginLeft = 20, ContentMarginRight = 20,
            ContentMarginTop = 18, ContentMarginBottom = 18 });
        center.AddChild(card);
        var body = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 12);
        card.AddChild(body);
        _randomTitle = new Label { Name = "RandomTitle" };
        _randomTitle.AddThemeFontSizeOverride("font_size", 24);
        _randomTitle.AddThemeColorOverride("font_color", Lime);
        body.AddChild(_randomTitle);
        var description = new Label { Text = $"可建区边长 {RandomMapGenerator.MinSide}～{RandomMapGenerator.MaxSide} 格。每边另留 {RandomMapGenerator.Margin} 格，可通行、禁建。",
            AutowrapMode = TextServer.AutowrapMode.WordSmart };
        description.AddThemeColorOverride("font_color", Muted);
        body.AddChild(description);
        var form = new GridContainer { Name = "RandomFields", Columns = 2, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        form.AddThemeConstantOverride("h_separation", 12);
        form.AddThemeConstantOverride("v_separation", 8);
        body.AddChild(form);
        AddRandomLabel(form, "建造区域边长");
        _mapSideInput = RandomInput("MapSide", RandomMapGenerator.DefaultSide.ToString(CultureInfo.InvariantCulture), 3);
        form.AddChild(_mapSideInput);
        AddRandomLabel(form, "随机种子");
        _mapSeedInput = RandomInput("MapSeed", "", 11);
        form.AddChild(_mapSeedInput);
        AddRandomLabel(form, "地图美术");
        _mapThemeInput = new OptionButton { Name = "MapTheme", CustomMinimumSize = new Vector2(150, 34), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _mapThemeInput.AddItem("废土", 0);
        _mapThemeInput.AddItem("末日城市", 1);
        _mapThemeInput.AddItem("最后的灯火", 2);
        form.AddChild(_mapThemeInput);
        AddRandomLabel(form, "尸潮数量");
        _difficultyInput = new OptionButton { Name = "HordeDifficulty", CustomMinimumSize = new Vector2(150, 34), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _difficultyInput.AddItem("最高数量", (int)HordeDifficulty.Maximum);
        _difficultyInput.AddItem("标准数量", (int)HordeDifficulty.Standard);
        _difficultyInput.Select(0);
        form.AddChild(_difficultyInput);
        var hint = new Label { Text = "100 天共 10 波尸潮，默认最高数量。清完终潮或守满 100 天即胜。\n同尺寸、同种子可复现地图。枪声会惊动失钟镇，终潮时全图丧尸一同进攻。右键集火镇内建筑　·　Enter 迎战　·　Shift + R 返回设置",
            AutowrapMode = TextServer.AutowrapMode.WordSmart };
        hint.AddThemeColorOverride("font_color", Text);
        body.AddChild(hint);
        _randomStatus = new Label { Name = "RandomStatus", Text = "", AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _randomStatus.AddThemeColorOverride("font_color", new Color("ffab82"));
        body.AddChild(_randomStatus);
        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 10);
        body.AddChild(buttons);
        var back = MakeButton("RandomBack", "返回开局设置", new Color("243b30"), false);
        back.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        back.Pressed += CloseRandomMapSetup;
        buttons.AddChild(back);
        _randomStart = MakeButton("StartRandom", "", Lime, true);
        _randomStart.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _randomStart.Pressed += SubmitRandomMap;
        buttons.AddChild(_randomStart);
    }

    private void BuildLoadSetup()
    {
        var center = new CenterContainer { Name = "LoadSaveSetup", AnchorRight = 1, AnchorBottom = 1,
            Visible = false, MouseFilter = Control.MouseFilterEnum.Stop };
        _loadPage = center;
        _root.AddChild(center);
        var card = _saveCard = new PanelContainer { Name = "LoadSaveCard",
            MouseFilter = Control.MouseFilterEnum.Stop };
        card.SizeFlagsHorizontal = Control.SizeFlags.ShrinkCenter;
        card.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = Panel, BorderColor = Border,
            BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1,
            CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8,
            CornerRadiusBottomRight = 8, ContentMarginLeft = 20, ContentMarginRight = 20,
            ContentMarginTop = 18, ContentMarginBottom = 18 });
        center.AddChild(card);
        var body = new VBoxContainer { Name = "LoadSaveBody", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 10);
        card.AddChild(body);
        var title = new Label { Name = "LoadSaveTitle", Text = "读取存档 · 单人百日生存" };
        title.AddThemeFontSizeOverride("font_size", 22);
        title.AddThemeColorOverride("font_color", Lime);
        body.AddChild(title);
        var hint = new Label { Name = "LoadSaveHint", Text = "点击存档载入并暂停，按空格继续。列表按保存时间从新到旧排列。\n游戏中按 F5 新建存档，按 F9 读取最新存档。",
            AutowrapMode = TextServer.AutowrapMode.WordSmart };
        hint.AddThemeColorOverride("font_color", Muted);
        body.AddChild(hint);
        _saveEmpty = new Label { Name = "LoadSaveEmpty", Text = "当前没有可读取的存档。", Visible = false };
        _saveEmpty.AddThemeColorOverride("font_color", Muted);
        body.AddChild(_saveEmpty);
        var scroll = _saveScroll = new ScrollContainer { Name = "LoadSaveScroll", CustomMinimumSize = new Vector2(0, 250),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
        body.AddChild(scroll);
        _saveList = new VBoxContainer { Name = "LoadSaveList", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _saveList.AddThemeConstantOverride("separation", 5);
        scroll.AddChild(_saveList);
        var back = MakeButton("LoadSaveBack", "返回开局设置", new Color("243b30"), false);
        back.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        back.Pressed += CloseLoadSetup;
        body.AddChild(back);
    }

    private void OpenLoadSetup()
    {
        _mainPage.Visible = false;
        _loadPage.Visible = true;
        var viewport = GetViewport().GetVisibleRect().Size;
        _saveCard.CustomMinimumSize = new Vector2(Mathf.Clamp(viewport.X - 28, 0, 680), 0);
        _saveScroll.CustomMinimumSize = new Vector2(0, Mathf.Clamp(viewport.Y - 300, 64, 250));
    }

    private void CloseLoadSetup()
    {
        if (_loadPage == null || !_loadPage.Visible) return;
        _loadPage.Visible = false;
        _mainPage.Visible = true;
    }

    private void SelectSave(string fileName)
    {
        CloseLoadSetup();
        LoadRequested?.Invoke(fileName);
    }

    public override void _Input(InputEvent input)
    {
        if (_loadPage?.Visible == true && input is InputEventKey
            { Keycode: Key.Escape, Pressed: true, Echo: false })
        {
            CloseLoadSetup();
            GetViewport().SetInputAsHandled();
        }
    }

    private static void AddRandomLabel(GridContainer form, string text)
    {
        var label = new Label { Text = text, VerticalAlignment = VerticalAlignment.Center };
        label.AddThemeColorOverride("font_color", Text);
        form.AddChild(label);
    }

    private static LineEdit RandomInput(string name, string value, int maxLength) => new()
    {
        Name = name, Text = value, MaxLength = maxLength, CustomMinimumSize = new Vector2(150, 34),
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, Alignment = HorizontalAlignment.Right,
        SelectAllOnFocus = true, PlaceholderText = name == "MapSeed" ? "留空为随机种子" : "128～300"
    };

    private void OpenRandomMapSetup(bool formal)
    {
        if (!formal)
        {
            _draftRules = ReadDraft(out string error);
            if (error.Length > 0) { SetStatus(error, true); return; }
        }
        _formalSetup = formal;
        _randomTitle.Text = formal ? "正式游戏 · 百日生存" : "随机经济地图";
        _randomStart.Text = formal ? "开始正式游戏" : "开始随机地图";
        _mainPage.Visible = false;
        _randomPage.Visible = true;
        _randomStatus.Text = "";
        var viewport = GetViewport().GetVisibleRect().Size;
        _randomPage.GetChild<PanelContainer>(0).CustomMinimumSize = new Vector2(Mathf.Max(0, Mathf.Min(620, viewport.X - 28)), 0);
    }

    private void CloseRandomMapSetup()
    {
        _formalSetup = false;
        _randomPage.Visible = false;
        _mainPage.Visible = true;
    }

    private void SubmitRandomMap()
    {
        string sideText = _mapSideInput.Text.Trim();
        if (!int.TryParse(sideText, NumberStyles.None, CultureInfo.InvariantCulture, out int side) ||
            side < RandomMapGenerator.MinSide || side > RandomMapGenerator.MaxSide)
        {
            _randomStatus.Text = $"建造区域边长请输入 {RandomMapGenerator.MinSide} 至 {RandomMapGenerator.MaxSide} 的整数。";
            return;
        }
        string seedText = _mapSeedInput.Text.Trim();
        int seed = 0;
        if (seedText.Length > 0 && !int.TryParse(seedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out seed))
        {
            _randomStatus.Text = "随机种子请输入 32 位整数，或留空使用随机种子。";
            return;
        }
        MapSide = side;
        MapSeed = seedText.Length == 0 ? Random.Shared.Next() : seed;
        if (_formalSetup) Requested?.Invoke(UnitRules.Default, FormalGameMode);
        else Submit(4);
    }

    private void CloseBattleSetup()
    {
        _battlePage.Visible = false;
        _mainPage.Visible = true;
    }

    private bool ValidateBattleForces()
    {
        int total = 0;
        _battleStatus.AddThemeColorOverride("font_color", new Color("ffab82"));
        foreach (var unit in Units)
        {
            if (!_battleForces.ContainsKey(unit.Type)) continue;
            string raw = _battleInputs[unit.Type].Text.Trim();
            if (raw.Length == 0 || !int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int count) || count < 0)
            {
                _battleStatus.Text = $"{unit.Name}数量请输入非负整数。";
                return false;
            }
            _battleForces[unit.Type] = count;
            total += count;
        }
        if (total < 1 || total > BattleTestMap.Capacity)
        {
            _battleStatus.Text = $"守军总数须为 1 至 {BattleTestMap.Capacity}，当前 {total}。";
            return false;
        }
        _battleStatus.AddThemeColorOverride("font_color", Lime);
        _battleStatus.Text = $"守军总数  {total} / {BattleTestMap.Capacity}";
        return true;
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
        SetStatus("切换分类会保留修改，进入测试或局域网时自动保存。", false);
        RefreshFields();
        RefreshDirty();
    }

    private IReadOnlyList<UnitStat> CurrentFields() => _editingGrid
        ? [
            new(nameof(PowerGridRules.HeadquartersRadius), "指挥中心（格）", "供电半径", _draftRules.PowerGrid.HeadquartersRadius, 1, UnitRules.MaxPowerRadius, 1),
            new(nameof(PowerGridRules.RelayRadius), "输电塔（格）", "供电半径", _draftRules.PowerGrid.RelayRadius, 1, UnitRules.MaxPowerRadius, 1)
        ]
        : _draftRules.Fields(_selectedType);

    internal static string UnitName(UnitType type)
    {
        foreach (var unit in Units)
            if (unit.Type == type) return unit.Name;
        return type.ToString();
    }

    private void RefreshFields()
    {
        _fieldScroll.ScrollVertical = 0;
        foreach (Node child in _fieldList.GetChildren())
        {
            _fieldList.RemoveChild(child);
            child.QueueFree();
        }
        _inputs.Clear();
        _selectedTitle.Text = _editingGrid ? "电网覆盖" : UnitName(_selectedType);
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
                    else SetStatus("进入测试或局域网时自动保存修改。正式游戏使用内置参数。", false);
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
        if (mode == 8 && !ValidateBattleForces()) return;
        _draftRules = ReadDraft(out string error);
        if (!string.IsNullOrEmpty(error)) { SetStatus(error, true); return; }
        RefreshDirty();
        Requested?.Invoke(_draftRules, mode);
    }

    private void ResetDraft()
    {
        _draftRules = UnitRules.Default;
        RefreshFields(); RefreshDirty(); SetStatus("已恢复默认值。保存、进入测试或局域网时写入文件。", false);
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
