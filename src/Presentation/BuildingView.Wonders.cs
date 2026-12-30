using Godot;

public partial class BuildingView
{
    private Rect2? _selectionBox;
    private Rect2 _airshipBounds;
    private float _airshipOpacity = 1;

    private void UpdateAirshipFade(float delta)
    {
        if (!_airshipBounds.HasArea())
        {
            _airshipOpacity = 1;
            return;
        }
        var bounds = GetCanvasTransform() * _airshipBounds;
        bool fade = _preview != null || bounds.HasPoint(GetViewport().GetMousePosition()) ||
            (_selectionBox is Rect2 box && bounds.Intersects(box));
        float opacity = Mathf.MoveToward(_airshipOpacity, fade ? 0.25f : 1f, delta * 3.75f);
        if (_airshipOpacity == opacity) return;
        _airshipOpacity = opacity;
        QueueRedraw();
    }

    private void DrawWonder(Building b, Vector2[] corners, int clock)
    {
        var kind = b.Definition.Kind;
        var sprite = SpriteFor(kind);
        bool running = MachineryRunning(b) && (kind != BuildingKind.AtlasConverter || _world.AtlasHasFeedstock(b));
        Color tint = running ? Colors.White : new Color(0.67f, 0.69f, 0.74f);
        Polygon(corners, new Color("1b202380"));
        if (!_isometric) Outline(corners, _trim, 1.5f);
        if (kind == BuildingKind.SolarAirship)
        {
            DrawAirship(sprite, _isometric ? corners[2] : At(corners, 0.5f, 1), clock, tint);
            return;
        }
        Vector2 size = SpriteSize(kind, sprite);
        if (!_isometric) size *= b.Definition.Size * 40 / Mathf.Max(size.X, size.Y);
        var anchor = _isometric ? corners[2] - new Vector2(size.X / 2, size.Y) :
            At(corners, 0.5f, 0.5f) - size / 2;
        DrawTextureRect(sprite, new Rect2(anchor, size), false, tint);
    }

    // Sheet coordinates in solar-airship.png. Each chain pivots on its own shackle.
    private static readonly Vector2 AirshipSheet = new(1024, 1536);
    private static readonly Vector2 NoseHook = new(218, 516), TailHook = new(735, 376);
    private static readonly Cutout Envelope = new(AirshipSheet, default, new(0, 0), new(1024, 0),
        new(1024, 376), new(714, 376), new(714, 575), new(585, 575), new(585, 632),
        new(380, 632), new(380, 596), new(268, 596), new(268, 516), new(0, 516));
    private static readonly Cutout NoseCoil = new(AirshipSheet, NoseHook, new(105, 516), new(262, 516),
        new(262, 596), new(348, 596), new(348, 947), new(105, 947));
    private static readonly Cutout TailCoil = new(AirshipSheet, TailHook, new(714, 376), new(775, 376),
        new(775, 548), new(860, 548), new(860, 950), new(625, 950), new(625, 548), new(714, 548));
    private static readonly int[] CableX = [469, 484, 499, 512];

    private void DrawAirship(Texture2D sprite, Vector2 front, int clock, Color tint)
    {
        float phase = Mathf.Tau * (clock % 200) / 200;
        float wind = AnimationsEnabled ? Mathf.Sin(2 * phase) : 0;
        float lift = AnimationsEnabled ? Mathf.Sin(3 * phase) : 0;
        float scale = _isometric ? 0.4f : 0.112f;
        float baseScale = _isometric ? 0.54f : 0.16f;
        var station = front - new Vector2(492, 1536) * baseScale;
        var ship = front + new Vector2(-490 + 7 * wind, -1420 + 9 * lift) * scale;
        DrawSetTransform(station, 0, Vector2.One * baseScale);
        Region(sprite, new Rect2(0, 1180, 1024, 356), tint);
        DrawSetTransform(Vector2.Zero);
        if (_isometric)
        {
            _airshipBounds = new Rect2(ship + Vector2.Right * (70 * scale), new Vector2(890, 960) * scale);
            tint.A *= _airshipOpacity;
        }
        for (int i = 0; i < CableX.Length; i++)
        {
            var a = ship + new Vector2(CableX[i], 630) * scale;
            var b = station + new Vector2(CableX[i], 1182) * baseScale;
            DrawLine(a, b, new Color("1e1516") * tint, 12 * scale, true);
            DrawLine(a, b, new Color("63534f") * tint, 3 * scale, true);
        }
        DrawSetTransform(ship, 0, Vector2.One * scale);
        DrawColoredPolygon(Envelope.Points, tint, Envelope.UV, sprite);
        float left = 2.2f * wind + 1.35f * Mathf.Sin(4 * phase + 0.35f);
        float right = 1.9f * Mathf.Sin(2 * phase - 0.4f) + 1.2f * Mathf.Sin(3 * phase - 0.3f);
        Coil(NoseCoil, NoseHook, left);
        Coil(TailCoil, TailHook, right);
        DrawSetTransform(Vector2.Zero);

        void Coil(Cutout coil, Vector2 hook, float degrees)
        {
            DrawSetTransform(ship + hook * scale, AnimationsEnabled ? Mathf.DegToRad(degrees) : 0, Vector2.One * scale);
            DrawColoredPolygon(coil.Points, tint, coil.UV, sprite);
        }
    }
}
