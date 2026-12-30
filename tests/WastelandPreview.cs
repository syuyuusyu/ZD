using Godot;
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;

public partial class WastelandPreview : Node2D
{
    private int _seed = 731;
    private int? _extraRuins;
    private bool _grid;
    private TerrainLayer _map;
    private MapLayout _layout;
    internal MapLayout Layout => _layout;
    private MapTheme _theme = MapTheme.Default;
    private double _elapsed;
    private readonly MapCamera _camera = new();
    private int _view = 1;
    private readonly CanvasLayer _hud = new();
    private readonly Label _label = new();

    public override async void _Ready()
    {
        try
        {
            AddChild(_camera);
            Vector2? center = null;
            float? zoom = null;
            string capture = null;
            string compare = null;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--seed="))
                    _seed = int.Parse(arg[7..], CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--extra-ruins="))
                    _extraRuins = int.Parse(arg[14..], CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--zoom="))
                    zoom = Mathf.Clamp(float.Parse(arg[7..], CultureInfo.InvariantCulture), _camera.MinZoom, 2.5f);
                else if (arg.StartsWith("--view="))
                    _view = int.Parse(arg[7..], CultureInfo.InvariantCulture);
                else if (arg.StartsWith("--center="))
                {
                    string[] parts = arg[9..].Split(',');
                    center = new Vector2(float.Parse(parts[0], CultureInfo.InvariantCulture),
                        float.Parse(parts[1], CultureInfo.InvariantCulture));
                }
                else if (arg.StartsWith("--capture="))
                    capture = Path.GetFullPath(arg[10..]);
                else if (arg.StartsWith("--compare="))
                    compare = Path.GetFullPath(arg[10..]);
                else if (arg == "--grid")
                    _grid = true;
                else if (arg == "--theme=city")
                    _theme = MapTheme.City;
                else if (arg == "--theme=last-lights")
                    _theme = MapTheme.LastLights;
            }

            BuildHud();
            RebuildMap();
            if (zoom.HasValue) _camera.Zoom = Vector2.One * zoom.Value;
            if (center.HasValue) _camera.CenterOn(_camera.Projection.ToWorld(center.Value));
            if (capture == null && compare == null) return;
            if (DisplayServer.GetName() == "headless")
                throw new InvalidOperationException("截图需要图形窗口，请移除 --headless。");
            _hud.Hide();
            _camera.SetProcess(false);
            _camera.SetProcessInput(false);
            SetProcess(false);
            SetProcessInput(false);
            if (compare == null) await Capture(capture);
            else await CompareThemes(compare);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError($"ZD_WASTELAND_PREVIEW_FAILED: {error}");
            GetTree().Quit(1);
        }
    }

    private async Task Capture(string path)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        Error result = image.SavePng(path);
        if (result != Error.Ok) throw new IOException($"Saving {path} failed with {result}.");
        GD.Print($"ZD_WASTELAND_PREVIEW_PNG {path}");
    }

    private async Task CompareThemes(string directory)
    {
        var layout = _layout;
        _grid = false;
        ApplyTheme(MapTheme.Default);
        await Capture(Path.Combine(directory, "wasteland.png"));
        using var original = Mask(_map).GetImage();
        foreach (var (theme, file) in new[] { (MapTheme.City, "city.png"), (MapTheme.LastLights, "last-lights.png") })
        {
            ApplyTheme(theme);
            await Capture(Path.Combine(directory, file));
            using var current = Mask(_map).GetImage();
            if (!ReferenceEquals(layout, _layout) || !original.GetData().AsSpan().SequenceEqual(current.GetData()))
                throw new InvalidOperationException($"切换到{theme.Title}后布局或地形遮罩发生变化。");
        }

        // Show the same ground mask without projected roofs, foliage or material shading.
        var shader = new Shader { Code = """
            shader_type canvas_item;
            #include "res://assets/terrain/map_grid.gdshaderinc"
            uniform vec4 road;
            void fragment() {
                vec2 d = abs(logical(world) - (road.xy + road.zw) * 0.5);
                vec2 span = abs(road.zw - road.xy);
                bool street = road.x >= 0.0 && all(lessThan(d, max(span * 0.5 + 0.5, vec2(1.5))));
                COLOR = vec4(map_grid(vec3(street ? 0.06 : 0.47), world), 1.0);
            }
            """ };
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("cells", Mask(_map));
        var sites = layout.Sites;
        material.SetShaderParameter("road", new Vector4(sites.RoadStart.X, sites.RoadStart.Y,
            sites.RoadEnd.X, sites.RoadEnd.Y) + Vector4.One * 0.5f);
        material.SetShaderParameter("show_grid", true);
        _map.Material = material;
        _map.Details.Hide();
        await Capture(Path.Combine(directory, "grid.png"));
        GD.Print($"ZD_THEME_MATCH seed={layout.Seed} cells={original.GetWidth() * original.GetHeight()} " +
            $"blocked={layout.ObstacleCount} ruins={layout.Sites.BlockedCount}");

        static Texture2D Mask(TerrainLayer layer) =>
            ((ShaderMaterial)layer.Material).GetShaderParameter("cells").As<Texture2D>();
    }

    public override void _Process(double delta)
    {
        _elapsed += delta;
        _map.SetTime((float)_elapsed);
    }

    public override void _Input(InputEvent input)
    {
        if (input is not InputEventKey key || !key.Pressed || key.Echo || key.AltPressed || key.CtrlPressed || key.MetaPressed)
            return;

        switch (key.Keycode)
        {
            case Key.Key0:
            case Key.Key1:
            case Key.Key2:
            case Key.Key3:
            case Key.Key4:
                _view = (int)key.Keycode - (int)Key.Key0;
                FocusSite();
                break;
            case Key.R:
            case Key.P:
                _seed = unchecked(_seed + (key.Keycode == Key.R ? 1 : -1));
                RebuildMap();
                break;
            case Key.T:
                ApplyTheme(_theme.Next());
                break;
            case Key.G:
                _grid = !_grid;
                _map.SetGrid(_grid);
                break;
            case Key.H:
                _hud.Visible = !_hud.Visible;
                break;
        }
    }

    private void RebuildMap()
    {
        _layout = RandomMapGenerator.Generate(_seed, _extraRuins);
        ApplyTheme(_theme);
        FocusSite();
    }

    internal void ApplyTheme(MapTheme theme)
    {
        _theme = theme;
        var previous = _map;
        _map = theme.Build(_layout, _camera.Projection);
        previous?.Free();
        _map.SetTime((float)_elapsed);
        _map.SetGrid(_grid);
        AddChild(_map);
        int blocked = _layout.ObstacleCount, ruins = _layout.Sites.BlockedCount;
        _label.Text = $"{theme.Title}   /   种子 {_seed}\n" +
            $"岩石 {blocked - ruins}  +  废墟 {ruins}  =  {blocked} / {RandomMapGenerator.ObstacleLimit} 格\n" +
            $"{theme.ViewLabels}\nR 下一张    P 上一张    T 主题    G 占格    H 隐藏\n滚轮缩放 · 中键拖拽 · 方向键移动";
    }

    private void FocusSite()
    {
        var sites = _layout.Sites;
        Vector2 World((int X, int Y) point) =>
            _camera.Projection.ToWorld(new Vector2(point.X + 0.5f, point.Y + 0.5f));
        Vector2 center = _camera.Projection.ToWorld(Vector2.One * (TestMap.Size / 2f));
        float zoom = 1;
        if (_view == 1 && sites.RoadStart.X >= 0)
        {
            Rect2 bounds = new Rect2(World(sites.RoadStart), Vector2.Zero).Expand(World(sites.RoadEnd));
            foreach (var point in new[] { sites.SmallRoadside, sites.LargeRoadside, sites.Waterfront })
                if (point.X >= 0) bounds = bounds.Expand(World(point));
            bounds = bounds.GrowIndividual(285, 270, 285, 155);
            center = bounds.GetCenter();
            Vector2 fit = GetViewportRect().Size / bounds.Size;
            zoom = Mathf.Clamp(Mathf.Min(fit.X, fit.Y), _camera.MinZoom, 1.2f);
        }
        else if (_view is 2 or 3 or 4)
        {
            var point = _view == 2 ? sites.Waterfront : _view == 3 ? sites.SmallRoadside : sites.LargeRoadside;
            if (point.X >= 0) center = World(point) + Vector2.Up * 65;
            zoom = 1.4f;
        }
        _camera.Zoom = Vector2.One * zoom;
        _camera.CenterOn(center);
    }

    private void BuildHud()
    {
        AddChild(_hud);
        var panel = new PanelContainer { Position = new Vector2(16, 16) };
        var style = new StyleBoxFlat
        {
            BgColor = new Color("17211d", 0.86f),
            ContentMarginLeft = 14, ContentMarginRight = 14,
            ContentMarginTop = 9, ContentMarginBottom = 9
        };
        style.SetCornerRadiusAll(5);
        panel.AddThemeStyleboxOverride("panel", style);
        _hud.AddChild(panel);
        _label.AddThemeColorOverride("font_color", new Color("f4e4c5"));
        _label.AddThemeFontSizeOverride("font_size", 14);
        panel.AddChild(_label);
    }
}
