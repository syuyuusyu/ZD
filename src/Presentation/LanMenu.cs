using Godot;
using System;
using System.Linq;
using System.Globalization;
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
    private HBoxContainer _buttons;
    private Control _addresses;
    private Control _ports;
    private Label _ips;
    private Control _hostOptions;
    private OptionButton _difficulty;
    private LineEdit _mapSide, _mapSeed;
    private OptionButton _mapTheme;
    private OptionButton _baseLayout;
    internal HordeDifficulty SelectedDifficulty => (HordeDifficulty)_difficulty.GetSelectedId();
    internal int MapSide { get; private set; } = RandomMapGenerator.DefaultSide;
    internal int MapSeed { get; private set; }
    internal byte ThemeId { get; private set; }
    internal string ThemeName => _mapTheme.GetItemText(_mapTheme.Selected);
    internal CoopLayout SelectedLayout => (CoopLayout)_baseLayout.GetSelectedId();
    internal string LayoutName => _baseLayout.GetItemText(_baseLayout.Selected);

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
        _content.AddThemeConstantOverride("separation", 7);
        panel.AddChild(_content);
        var title = new Label { Text = "双人联机 · 百日生存", HorizontalAlignment = HorizontalAlignment.Center };
        title.AddThemeFontSizeOverride("font_size", 25);
        title.AddThemeColorOverride("font_color", _lime);
        _content.AddChild(title);
        _message = new Label { HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart, CustomMinimumSize = new Vector2(430, 0) };
        _message.AddThemeColorOverride("font_color", new Color("f1f6e8"));
        _content.AddChild(_message);

        _address = new LineEdit { PlaceholderText = "队友的局域网 IPv4，例如 192.168.1.12", Text = "127.0.0.1", ClearButtonEnabled = true };
        _addresses = Field("加入地址", _address);
        _content.AddChild(_addresses);
        _port = new LineEdit { Name = "LanPort", Text = DefaultPort.ToString(), PlaceholderText = DefaultPort.ToString(), MaxLength = 5, VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number };
        _ports = Field("端口", _port);
        _content.AddChild(_ports);
        _hostOptions = new VBoxContainer { Name = "LanHostOptions" };
        _hostOptions.AddThemeConstantOverride("separation", 5);
        _content.AddChild(_hostOptions);
        var hostLabel = new Label { Text = "房主设置  ·  加入时自动跟随房主" };
        hostLabel.AddThemeFontSizeOverride("font_size", 14);
        hostLabel.AddThemeColorOverride("font_color", _lime);
        _hostOptions.AddChild(hostLabel);
        _mapSide = new LineEdit
        {
            Name = "LanMapSide", Text = RandomMapGenerator.DefaultSide.ToString(CultureInfo.InvariantCulture),
            MaxLength = 3, CustomMinimumSize = new Vector2(0, 34),
            VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number,
            TooltipText = $"地图边长 {RandomMapGenerator.MinSide} 至 {RandomMapGenerator.MaxSide}"
        };
        _hostOptions.AddChild(Field("地图边长", _mapSide));
        _mapSeed = new LineEdit
        {
            Name = "LanMapSeed", PlaceholderText = "留空随机生成", ClearButtonEnabled = true,
            MaxLength = 11, CustomMinimumSize = new Vector2(0, 34),
            VirtualKeyboardType = LineEdit.VirtualKeyboardTypeEnum.Number,
            TooltipText = "输入种子可以和队友生成相同地图"
        };
        _hostOptions.AddChild(Field("随机种子", _mapSeed));
        _mapTheme = new OptionButton { Name = "LanMapTheme", CustomMinimumSize = new Vector2(0, 34) };
        _mapTheme.AddItem("废土", 0);
        _mapTheme.AddItem("末日城市", 1);
        _mapTheme.AddItem("最后的灯火", 2);
        _hostOptions.AddChild(Field("地图风格", _mapTheme));
        _baseLayout = new OptionButton { Name = "LanBaseLayout", CustomMinimumSize = new Vector2(0, 34) };
        _baseLayout.AddItem("同区双基地", (int)CoopLayout.Shared);
        _baseLayout.AddItem("分区双基地", (int)CoopLayout.Separate);
        _baseLayout.Select((int)CoopLayout.Shared);
        _hostOptions.AddChild(Field("基地布局", _baseLayout));
        var layoutHint = new Label { HorizontalAlignment = HorizontalAlignment.Right };
        layoutHint.AddThemeFontSizeOverride("font_size", 14);
        layoutHint.AddThemeColorOverride("font_color", new Color("b1c5bd"));
        void DescribeLayout() => layoutHint.Text = SelectedLayout == CoopLayout.Shared
            ? "共用安全区，周围资源更丰富，可一起布防。"
            : "各有安全区和起步资源，清理沿途丧尸后可互相支援。";
        _baseLayout.ItemSelected += _ => DescribeLayout();
        DescribeLayout();
        _hostOptions.AddChild(layoutHint);
        _difficulty = new OptionButton { Name = "HordeDifficulty", CustomMinimumSize = new Vector2(0, 34) };
        _difficulty.AddItem("最高数量", (int)HordeDifficulty.Maximum);
        _difficulty.AddItem("标准数量", (int)HordeDifficulty.Standard);
        _difficulty.Select(0);
        _difficulty.TooltipText = "十波尸潮，清完终潮或守满 100 天即可获胜。";
        _hostOptions.AddChild(Field("尸潮数量", _difficulty));

        _buttons = new HBoxContainer();
        _buttons.AddThemeConstantOverride("separation", 10);
        _content.AddChild(_buttons);
        _host = new Button { Text = "创建新局", CustomMinimumSize = new Vector2(0, 42), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _host.Pressed += CreateRoom;
        _buttons.AddChild(_host);
        _join = new Button { Text = "加入队友", CustomMinimumSize = new Vector2(0, 42), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        _join.Pressed += () =>
        {
            if (!TryPort(out int port)) { SetMessage("端口请输入 1 到 65535 之间的数字。"); return; }
            string address = _address.Text.Trim();
            if (string.IsNullOrEmpty(address)) { SetMessage("请填写房主的局域网 IPv4 地址。"); return; }
            JoinRequested?.Invoke(address, port);
        };
        _buttons.AddChild(_join);
        _cancel = new Button { Text = "取消，返回单机", CustomMinimumSize = new Vector2(0, 38) };
        _cancel.Pressed += () => Cancelled?.Invoke();
        _content.AddChild(_cancel);
        _leave = new Button { Text = "确认离开并停止双方对局", CustomMinimumSize = new Vector2(0, 38) };
        _leave.Pressed += () => LeaveRequested?.Invoke();
        _leave.Visible = false;
        _content.AddChild(_leave);
        _ips = new Label { Text = "本机局域网 IPv4：" + LocalAddresses(), HorizontalAlignment = HorizontalAlignment.Center, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _ips.AddThemeFontSizeOverride("font_size", 13);
        _ips.AddThemeColorOverride("font_color", new Color("b1c5bd"));
        _content.AddChild(_ips);
    }

    private void CreateRoom()
    {
        if (!TryPort(out int port))
        {
            SetMessage("端口请输入 1 到 65535 之间的数字。");
            return;
        }
        if (!int.TryParse(_mapSide.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int side) ||
            side is < RandomMapGenerator.MinSide or > RandomMapGenerator.MaxSide)
        {
            SetMessage($"地图边长请输入 {RandomMapGenerator.MinSide} 至 {RandomMapGenerator.MaxSide} 的整数。");
            _mapSide.GrabFocus();
            return;
        }
        int seed;
        string seedText = _mapSeed.Text.Trim();
        if (seedText.Length == 0)
            seed = Random.Shared.Next();
        else if (!int.TryParse(seedText, NumberStyles.Integer, CultureInfo.InvariantCulture, out seed))
        {
            SetMessage("随机种子请输入 32 位整数，或留空使用随机种子。");
            _mapSeed.GrabFocus();
            return;
        }
        int theme = _mapTheme.GetSelectedId();
        if (theme is < 0 or > 2)
        {
            SetMessage("请选择有效的地图风格。");
            _mapTheme.GrabFocus();
            return;
        }
        MapSide = side;
        MapSeed = seed;
        ThemeId = (byte)theme;
        HostRequested?.Invoke(port);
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

    public void ShowMenu(string message = "", bool fromSetup = false)
    {
        Opened = true;
        Visible = true;
        _addresses.Visible = _ports.Visible = _hostOptions.Visible = _buttons.Visible = _ips.Visible = true;
        _address.Visible = _port.Visible = true;
        _host.Visible = _join.Visible = true;
        _cancel.Visible = true;
        _leave.Visible = false;
        _cancel.Text = fromSetup ? "取消，返回首页" : "取消，返回单机";
        _message.Text = string.IsNullOrWhiteSpace(message) ? "联机会开始新对局。加入时请填写房主地址和相同端口。" : message;
        _host.GrabFocus();
    }

    public void ShowWaiting(string message)
    {
        Opened = true;
        Visible = true;
        _addresses.Visible = _ports.Visible = false;
        _address.Visible = _port.Visible = false;
        _hostOptions.Visible = false;
        _buttons.Visible = false;
        _ips.Visible = true;
        _host.Visible = _join.Visible = false;
        _message.Text = message;
        _cancel.Visible = true;
        _leave.Visible = false;
        _cancel.GrabFocus();
    }

    public void ConfirmLeave()
    {
        Opened = true;
        Visible = true;
        _message.Text = "离开会停止双方对局。确认前对局仍在进行。";
        _addresses.Visible = _ports.Visible = false;
        _hostOptions.Visible = _buttons.Visible = _ips.Visible = false;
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
