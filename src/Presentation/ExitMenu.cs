using Godot;
using System;

public partial class ExitMenu : CanvasLayer
{
    internal event Action ResumeRequested;
    internal event Action HomeRequested;
    private Label _message;
    private Button _resume, _home;

    public override void _Ready()
    {
        Layer = 40;
        Hide();
        var shade = new ColorRect { AnchorRight = 1, AnchorBottom = 1, Color = new Color("030c0bb8"),
            MouseFilter = Control.MouseFilterEnum.Stop };
        AddChild(shade);
        var center = new CenterContainer { AnchorRight = 1, AnchorBottom = 1 };
        shade.AddChild(center);
        var card = new PanelContainer { CustomMinimumSize = new Vector2(432, 0) };
        var style = new StyleBoxFlat { BgColor = new Color("10201b"), BorderColor = new Color("496554"),
            ContentMarginLeft = 28, ContentMarginRight = 28, ContentMarginTop = 24, ContentMarginBottom = 28 };
        style.SetBorderWidthAll(1);
        style.SetCornerRadiusAll(10);
        card.AddThemeStyleboxOverride("panel", style);
        center.AddChild(card);
        var actions = new VBoxContainer();
        actions.AddThemeConstantOverride("separation", 12);
        card.AddChild(actions);
        var title = new Label { Text = "退出游戏", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 26);
        actions.AddChild(title);
        _message = new Label { HorizontalAlignment = HorizontalAlignment.Center };
        _message.AddThemeColorOverride("font_color", new Color("b9cec1"));
        actions.AddChild(_message);

        Button AddAction(string name, string text, string color, Action pressed, bool primary = false)
        {
            var button = UnitTuningMenu.MakeButton(name, text, new Color(color), primary);
            button.CustomMinimumSize = new Vector2(0, 44);
            button.FocusNeighborLeft = button.FocusNeighborRight = ".";
            button.Pressed += pressed;
            actions.AddChild(button);
            return button;
        }
        _resume = AddAction("ExitResume", "继续游戏", "d2f871", () => ResumeRequested?.Invoke(), true);
        _resume.AddThemeColorOverride("font_focus_color", new Color("142116"));
        _resume.AddThemeColorOverride("font_hover_color", new Color("142116"));
        _home = AddAction("ExitHome", "返回首页", "1b3027", () => HomeRequested?.Invoke());
        var desktop = AddAction("ExitDesktop", "退出到桌面", "502e2b", () => GetTree().Quit());
        // Keep keyboard navigation inside the dialog when the launcher is underneath.
        _resume.FocusPrevious = _resume.FocusNeighborTop = _resume.GetPathTo(desktop);
        desktop.FocusNext = desktop.FocusNeighborBottom = desktop.GetPathTo(_resume);
    }

    internal void Open(bool inMatch, string message)
    {
        _message.Text = message;
        _resume.Text = inMatch ? "继续游戏" : "取消";
        _home.Visible = inMatch;
        Show();
        _resume.GrabFocus();
    }
}
