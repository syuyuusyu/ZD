using Godot;
using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;

public partial class LanMenu : CanvasLayer
{
    private const int DefaultPort = 24680;
    private readonly Color _panel = new("203538");
    private readonly Color _lime = new("d2f871");
    private Control _root;
    private VBoxContainer _content;
    private Label _message;
    private LineEdit _address;
    private LineEdit _port;
    private Button _host;
    private Button _join;
    private Button _cancel;
    private Button _leave;
    private CheckBox _economy;
    private OptionButton _difficulty;
    public bool HostEconomy => _economy.ButtonPressed;
    internal HordeDifficulty SelectedDifficulty => (HordeDifficulty)_difficulty.GetSelectedId();

    public event Action<int> HostRequested;
    public event Action<string, int> JoinRequested;
    public event Action Cancelled;
    public event Action LeaveRequested;
    public bool Opened { get; private set; }

    public override void _Ready()
    {
        Layer = 20;
        BuildUi();
        Visible = false;
        ProcessMode = ProcessModeEnum.Always;
    }

    private void BuildUi()
    {
        _root = new Control { Name = "LanMenu", AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.Theme = new Theme { DefaultFont = new SystemFont { FontNames = ["PingFang SC", "Microsoft YaHei", "Noto Sans CJK SC"] } };
        AddChild(_root);
        var backdrop = new ColorRect { Color = new Color("071114d9"), AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.AddChild(backdrop);

        var center = new CenterContainer { AnchorRight = 1, AnchorBottom = 1, MouseFilter = Control.MouseFilterEnum.Stop };
        _root.AddChild(center);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(500, 0), MouseFilter = Control.MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", new StyleBoxFlat { BgColor = _panel, BorderColor = new Color("607b6d"), BorderWidthLeft = 1, BorderWidthTop = 1, BorderWidthRight = 1, BorderWidthBottom = 1, CornerRadiusTopLeft = 8, CornerRadiusTopRight = 8, CornerRadiusBottomLeft = 8, CornerRadiusBottomRight = 8, ContentMarginLeft = 26, ContentMarginRight = 26, ContentMarginTop = 20, ContentMarginBottom = 22 });
        center.AddChild(panel);
        _content = new VBoxContainer();
        _content.AddThemeConstantOverride("separation", 12);
        panel.AddChild(_content);
        var title = new Label { Text = "双人局域网", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 25);
        title.AddThemeColorOverride("font_color", _lime);
        _content.AddChild(title);
        _message = new Label { HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(430, 0) };
        _message.AddThemeColorOverride("font_color", new Color("f1f6e8"));
        _content.AddChild(_message);

        _address = new LineEdit { PlaceholderText = "队友的局域网 IPv4，例如 192.168.1.12", Text = "127.0.0.1", ClearButtonEnabled = true };
        _content.AddChild(Field("加入地址", _address));
        _port = new LineEdit { Name = "LanPort", Text = DefaultPort.ToString(), PlaceholderText = DefaultPort.ToString(), MaxLength = 5, VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number };
        _content.AddChild(Field("端口", _port));
        _economy = new CheckBox { Name = "HostEconomy", Text = "房主开启经济与生产模式（来宾跟随房主）" };
        _economy.Toggled += enabled => _difficulty.Visible = enabled;
        _content.AddChild(_economy);
        _difficulty = new OptionButton { Name = "HordeDifficulty", Visible = false, CustomMinimumSize = new Vector2(0, 34) };
        _difficulty.AddItem("100 天尸潮 · 最高数量", (int)HordeDifficulty.Maximum);
        _difficulty.AddItem("100 天尸潮 · 标准数量", (int)HordeDifficulty.Standard);
        _difficulty.Select(0);
        _difficulty.TooltipText = "十波尸潮，清完终潮或守满 100 天即可获胜。";
        _content.AddChild(_difficulty);

        var buttons = new HBoxContainer();
        buttons.AddThemeConstantOverride("separation", 10);
        _content.AddChild(buttons);
        _host = new Button { Text = "创建新局", CustomMinimumSize = new Vector2(0, 42), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _host.Pressed += () => { if (TryPort(out int port)) HostRequested?.Invoke(port); else SetMessage("端口请输入 1 到 65535 之间的数字。"); };
        buttons.AddChild(_host);
        _join = new Button { Text = "加入队友", CustomMinimumSize = new Vector2(0, 42), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _join.Pressed += () =>
        {
            if (!TryPort(out int port)) { SetMessage("端口请输入 1 到 65535 之间的数字。"); return; }
            string address = _address.Text.Trim();
            if (string.IsNullOrEmpty(address)) { SetMessage("请填写房主的局域网 IPv4 地址。"); return; }
            JoinRequested?.Invoke(address, port);
        };
        buttons.AddChild(_join);
        _cancel = new Button { Text = "取消，返回单机", CustomMinimumSize = new Vector2(0, 38) };
        _cancel.Pressed += () => Cancelled?.Invoke();
        _content.AddChild(_cancel);
        _leave = new Button { Text = "确认离开并停止双方对局", CustomMinimumSize = new Vector2(0, 38) };
        _leave.Pressed += () => LeaveRequested?.Invoke();
        _leave.Visible = false;
        _content.AddChild(_leave);
        var ips = new Label { Text = "本机局域网 IPv4：" + LocalAddresses(), HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        ips.AddThemeFontSizeOverride("font_size", 13);
        ips.AddThemeColorOverride("font_color", new Color("b1c5bd"));
        _content.AddChild(ips);
    }

    private static Control Field(string label, Control field)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 12);
        var caption = new Label { Text = label, CustomMinimumSize = new Vector2(70, 0), VerticalAlignment = VerticalAlignment.Center };
        caption.AddThemeColorOverride("font_color", new Color("b1c5bd"));
        row.AddChild(caption);
        field.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(field);
        return row;
    }

    public void ShowMenu(string message = "")
    {
        Opened = true;
        Visible = true;
        _address.Visible = _port.Visible = true;
        _host.Visible = _join.Visible = true;
        _cancel.Visible = true;
        _leave.Visible = false;
        foreach (Control child in _content.GetChildren()) child.Visible = child != _leave;
        _difficulty.Visible = HostEconomy;
        _cancel.Text = "取消，返回单机";
        _message.Text = string.IsNullOrWhiteSpace(message) ? "联机会开始新对局。加入时请填写房主地址和相同端口。" : message;
        _host.GrabFocus();
    }

    public void ShowWaiting(string message)
    {
        Opened = true;
        Visible = true;
        _address.Visible = _port.Visible = false;
        _host.Visible = _join.Visible = false;
        _message.Text = message;
        _cancel.Text = "取消，返回单机";
        _cancel.Visible = true;
        _leave.Visible = false;
        for (int i = 2; i < _content.GetChildCount(); i++) _content.GetChild<Control>(i).Visible = false;
        _cancel.Visible = true;
        _content.GetChild<Control>(-1).Visible = true;
        _cancel.GrabFocus();
    }

    public void ConfirmLeave()
    {
        Opened = true;
        Visible = true;
        _message.Text = "离开会停止双方对局。确认前对局仍在进行。";
        for (int i = 2; i < _content.GetChildCount(); i++) _content.GetChild<Control>(i).Visible = false;
        _cancel.Text = "取消，继续本局";
        _cancel.Visible = true;
        _leave.Visible = true;
        _cancel.GrabFocus();
    }

    public void CloseMenu()
    {
        Opened = false;
        Visible = false;
        if (GetViewport()?.GuiGetFocusOwner() is Control focus) focus.ReleaseFocus();
    }

    private bool TryPort(out int port) => int.TryParse(_port.Text, out port) && port is > 0 and <= 65535;
    private void SetMessage(string text) => _message.Text = text;

    private static string LocalAddresses()
    {
        try
        {
            var values = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !a.Address.ToString().StartsWith("169.254.", StringComparison.Ordinal))
                .Select(a => a.Address.ToString()).Distinct().ToArray();
            return values.Length == 0 ? "未发现局域网地址" : string.Join("、", values);
        }
        catch { return "暂时无法读取本机地址"; }
    }
}
