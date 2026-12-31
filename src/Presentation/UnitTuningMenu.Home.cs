using Godot;
using System;

public partial class UnitTuningMenu
{
    internal event Action QuitRequested;

    private void BuildHome()
    {
        var home = new CenterContainer { Name = "Home", AnchorRight = 1, AnchorBottom = 1 };
        _mainPage = home;
        _root.AddChild(home);
        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 20);
        home.AddChild(body);

        var header = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        header.AddThemeConstantOverride("separation", 12);
        body.AddChild(header);
        var title = new Label { Text = "选择模式", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        title.AddThemeFontSizeOverride("font_size", 30);
        title.AddThemeColorOverride("font_color", Text);
        header.AddChild(title);
        var load = MakeButton("LoadSave", "读取存档", PanelRaised, false);
        load.CustomMinimumSize = new Vector2(118, 40);
        load.Pressed += OpenLoadSetup;
        header.AddChild(load);
        var lan = MakeButton("Lan", "联机  F2", PanelRaised, false);
        lan.CustomMinimumSize = load.CustomMinimumSize;
        lan.TooltipText = "双人局域网 · 创建新局或加入队友";
        lan.Pressed += OpenLan;
        header.AddChild(lan);
        var settings = MakeButton("TestSettings", "测试参数", Panel, false);
        settings.CustomMinimumSize = load.CustomMinimumSize;
        settings.Pressed += () =>
        {
            home.Hide();
            _settingsPage.Show();
        };
        header.AddChild(settings);
        var quit = MakeButton("QuitGame", "退出游戏", new Color("502e2b"), false);
        quit.CustomMinimumSize = load.CustomMinimumSize;
        quit.Pressed += () => QuitRequested?.Invoke();
        header.AddChild(quit);

        var modes = new HBoxContainer { Name = "Actions" };
        modes.AddThemeConstantOverride("separation", 18);
        body.AddChild(modes);
        var headquarters = GD.Load<Texture2D>("res://assets/buildings/headquarters.png");
        var workshop = GD.Load<Texture2D>("res://assets/buildings/wood-workshop.png");
        var units = GD.Load<Texture2D>("res://assets/units/combat-eight.png");
        modes.AddChild(ModeButton("FormalGame", "正式游戏", "随机地图  ·  100 天生存\n建设基地，守住 10 波尸潮。", Lime,
            () => OpenRandomMapSetup(formal: true), c => DrawSite(c, headquarters)));
        modes.AddChild(ModeButton("BuildingEconomy", "建筑测试", "固定营地  ·  北侧单入口\n从初始资源起步，规划生产和防线。", new Color("f2be72"),
            () => Submit(7), c => DrawSite(c, workshop)));
        modes.AddChild(ModeButton("BattleTrial", "战斗测试", "随机战场  ·  10,000 只丧尸\n自选守军阵容，暂停部署后开战。", new Color("80ced8"),
            OpenBattleSetup, c => DrawSquad(c, units)));

        _homeStatus = new Label { Name = "HomeStatus", AutowrapMode = TextServer.AutowrapMode.WordSmart,
            CustomMinimumSize = new Vector2(0, 28) };
        _homeStatus.AddThemeColorOverride("font_color", new Color("ff9b83"));
        body.AddChild(_homeStatus);
    }

    private static Button ModeButton(string name, string title, string description, Color accent,
        Action start, Action<Control> illustrate)
    {
        var button = new Button
        {
            Name = name, Text = title, CustomMinimumSize = new Vector2(314, 360),
            Alignment = HorizontalAlignment.Left, MouseDefaultCursorShape = Control.CursorShape.PointingHand
        };
        button.Pressed += start;
        button.AddThemeFontSizeOverride("font_size", 25);
        button.AddThemeColorOverride("font_color", Text);
        foreach (string state in new[] { "hover", "focus", "pressed" })
            button.AddThemeColorOverride($"font_{state}_color", accent);
        StyleBoxFlat Frame(Color fill, Color edge)
        {
            var style = new StyleBoxFlat
            {
                BgColor = fill, BorderColor = edge, ContentMarginLeft = 22,
                ContentMarginTop = 222, ContentMarginBottom = 82
            };
            style.SetBorderWidthAll(2);
            style.SetCornerRadiusAll(9);
            return style;
        }
        button.AddThemeStyleboxOverride("normal", Frame(Panel, accent == Lime ? Lime : Border));
        button.AddThemeStyleboxOverride("hover", Frame(PanelRaised, accent));
        button.AddThemeStyleboxOverride("pressed", Frame(Background, accent));
        button.AddThemeStyleboxOverride("focus", Frame(Colors.Transparent, accent));

        var art = new Control
        {
            AnchorRight = 1, OffsetLeft = 2, OffsetRight = -2, OffsetTop = 3, OffsetBottom = 222,
            ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.LinearWithMipmaps
        };
        button.AddChild(art);
        art.Draw += () =>
        {
            var size = art.Size;
            art.DrawRect(new Rect2(Vector2.Zero, size), Background.Lerp(accent, 0.1f));
            for (int x = -440; x < size.X + 440; x += 64)
            {
                var p = new Vector2(x, 0);
                var step = new Vector2(size.Y * 2, size.Y);
                art.DrawLine(p, p + step, accent with { A = 0.08f }, 1, true);
                art.DrawLine(p, p + step * new Vector2(-1, 1), accent with { A = 0.08f }, 1, true);
            }
            illustrate(art);
            art.DrawLine(new Vector2(0, size.Y - 1), size + Vector2.Up, accent with { A = 0.32f }, 2);
        };
        var details = new Label
        {
            Text = description, Position = new Vector2(22, 277),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        details.AddThemeFontSizeOverride("font_size", 15);
        details.AddThemeConstantOverride("line_spacing", 8);
        details.AddThemeColorOverride("font_color", new Color("b6cbbc"));
        button.AddChild(details);
        button.Draw += () =>
        {
            var tip = new Vector2(button.Size.X - 25, 250);
            button.DrawLine(tip - new Vector2(19, 0), tip, accent, 2, true);
            button.DrawPolyline([tip - new Vector2(7, 7), tip, tip - new Vector2(7, -7)], accent, 2, true);
        };
        return button;
    }

    private static void DrawSite(Control art, Texture2D sprite)
    {
        var size = sprite.GetSize() * (194f / sprite.GetHeight());
        art.DrawTextureRect(sprite, new Rect2((art.Size - size) / 2, size), false);
    }

    private static void DrawSquad(Control art, Texture2D atlas)
    {
        void DrawUnit(UnitType type, float x, float y, float size)
        {
            const int cell = UnitArt.Cell;
            int column = UnitArt.Column(0, UnitArt.Facing.DownRight);
            var region = new Rect2(column * cell, UnitArt.Row(type, 0) * cell, cell, cell);
            art.DrawTextureRectRegion(atlas, new Rect2(x - size / 2, y - size * UnitArt.Feet / cell, size, size), region);
        }
        DrawUnit(UnitType.Mech, 146, 175, 194);
        DrawUnit(UnitType.Ranger, 73, 186, 112);
        DrawUnit(UnitType.Soldier, 206, 201, 122);
    }
}
