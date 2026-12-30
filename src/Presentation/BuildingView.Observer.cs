using Godot;

public partial class BuildingView
{
    private readonly Texture2D _observerSite = GD.Load<Texture2D>("res://assets/buildings/observer-install.png");
    private readonly Texture2D _observer = GD.Load<Texture2D>("res://assets/buildings/observer.png");
    internal const int RadarPeriod = 6 * UnitWorld.TicksPerSecond;

    private void DrawObserverRoof(Building b, Texture2D headquarters, Rect2 rect, bool detail, int clock)
    {
        // Keep the original building from the eaves down. Match the roof ridge in the two sheets.
        DrawSetTransform(rect.Position, 0, rect.Size / headquarters.GetSize());
        Region(headquarters, new Rect2(0, 232, 773, 555), Colors.White);
        Vector2 pivot = rect.Position + new Vector2(394, 163) / 3;
        DrawSetTransform(pivot - new Vector2(598, 365) / 4.5f, 0, Vector2.One / 4.5f);
        Region(_observerSite, new Rect2(0, 376, 1191, 118), Colors.White);
        Region(_observerSite, new Rect2(360, 0, 52, 376), Colors.White);
        Region(_observerSite, new Rect2(791, 0, 400, 376), Colors.White);
        float phase = Mathf.Tau * (clock % Motions[BuildingKind.Headquarters].Period) / Motions[BuildingKind.Headquarters].Period;
        if (AnimationsEnabled) DrawPennant(_observerSite, 120, 360, 376, phase, Colors.White, detail);
        else Region(_observerSite, new Rect2(0, 0, 360, 376), Colors.White);
        if (b.HasObserver)
        {
            // Round turntable hides the ends of the temporary mounting brackets.
            DrawSetTransform(pivot, 0, new Vector2(1, 0.26f) / 4.5f);
            DrawCircle(Vector2.Zero, 171, new Color("271810"));
            DrawCircle(Vector2.Zero, 160, new Color("966044"));
            DrawCircle(Vector2.Zero, 144, new Color("49322b"));
            DrawTextureRectRegion(_observer, new Rect2(-69, -55, 138, 114), new Rect2(513, 345, 138, 36));
            DrawSetTransform(pivot, 0, Vector2.One / 4.5f);
            DrawRadar(clock);
        }
        else
        {
            Region(_observerSite, new Rect2(412, 0, 379, 376), Colors.White);
            if (AnimationsEnabled) DrawSparks(new Vector2(588, 312), b.WorkTicks);
        }
        DrawSetTransform(Vector2.Zero);
    }

    private void DrawObserverTop(Vector2 center, bool finished, int clock)
    {
        DrawCircle(center, 24, _ink);
        DrawCircle(center, 21, _shade);
        DrawArc(center, 19, 0, Mathf.Tau, 24, _trim, 2, true);
        if (!finished)
        {
            DrawLine(center + Vector2.Left * 19, center + Vector2.Right * 19, _ink, 10);
            for (int x = -16; x < 19; x += 8)
                DrawLine(center + new Vector2(x - 2, 4), center + new Vector2(x + 2, -4), Colors.Orange, 4);
            return;
        }
        DrawSetTransform(center, 0, Vector2.One * 0.16f);
        DrawRadar(clock);
        DrawSetTransform(Vector2.Zero);
    }

    // Project a rigid curved reflector, its feed and the rear truss around the roof's vertical axis.
    private void DrawRadar(int clock)
    {
        float angle = Mathf.Tau * (clock % RadarPeriod) / RadarPeriod;
        float sin = Mathf.Sin(angle), cos = Mathf.Cos(angle);
        float depth = _isometric ? 0.46f : 1;
        Vector2 side = new(cos, sin * depth), forward = new(-sin, cos * depth);
        Vector2 up = Vector2.Up * (_isometric ? 0.89f : 0);
        Vector2 hub = 202 * up;
        Vector2 Edge(int i, float z)
        {
            int x = i - 3;
            return hub + side * (x * 72) + forward * (x * x * 6 - 46 - z * 0.28f) + up * z;
        }

        Color dark = new("251b16"), metal = new("81774d"), rim = new("e0bb76");
        void Rail(Vector2 a, Vector2 b, float width)
        {
            DrawLine(a, b, dark, width + 6, true);
            DrawLine(a, b, metal, width, true);
            DrawLine(a + Vector2.Up * (width * 0.3f), b + Vector2.Up * (width * 0.3f), rim, 2.5f, true);
        }
        void Feed()
        {
            Vector2 tip = hub + forward * 160;
            Rail(Edge(1, 35), tip, 9);
            Rail(Edge(5, 35), tip, 9);
            Rail(Edge(3, -91), tip, 10);
            Rail(tip - forward * 20, tip + forward * 29, 39);
            DrawCircle(tip + forward * 29, 21, metal);
            DrawCircle(tip + forward * 29, 15, dark);
        }
        void Braces()
        {
            Vector2 back = hub - forward * 86;
            Rail(Vector2.Zero, back, 50);
            DrawCircle(back, 28, dark);
            DrawCircle(back, 21, metal);
            DrawCircle(back, 13, rim);
            Rail(back, Edge(0, 74), 14);
            Rail(back, Edge(6, 74), 14);
            Rail(back, Edge(3, -88), 22);
        }

        // The feed is in front when the concave face points towards the camera.
        bool front = cos > 0;
        if (front) Braces(); else Feed();
        for (int k = 0; k < 6; k++)
        {
            int i = sin > 0 ? k : 5 - k;
            Vector2 a = Edge(i, 104), b = Edge(i + 1, 104);
            Vector2 c = Edge(i + 1, -104), d = Edge(i, -104);
            // At grazing angles a panel can have zero projected area.
            if (Mathf.Abs((b - a).Cross(d - a)) > 1)
            {
                Color tint = front ? Colors.White : new Color(0.64f, 0.67f, 0.65f);
                for (int row = 0; row < 3; row++)
                {
                    float t = row / 3f, end = (row + 1) / 3f;
                    Face(_observer, a.Lerp(d, t), b.Lerp(c, t), b.Lerp(c, end), a.Lerp(d, end),
                        new(0.498f, 0.087f), new(0.548f, 0.087f), new(0.548f, 0.117f), new(0.498f, 0.117f), tint);
                    if (row > 0) DrawLine(a.Lerp(d, t), b.Lerp(c, t), metal, 6, true);
                }
            }
            Rail(a, b, 16);
            Rail(d, c, 16);
            Rail(a, d, 11);
            if (i == 5) Rail(b, c, 13);
        }
        if (!front) Braces();
        if (_isometric)
        {
            for (int sign = -1; sign <= 1; sign += 2)
            {
                Vector2 joint = Edge(sign < 0 ? 0 : 6, -60);
                Rail(side * (sign * 112), joint, 28);
                DrawCircle(joint, 24, dark);
                DrawCircle(joint, 19, rim);
                DrawCircle(joint, 14, metal);
                DrawCircle(joint, 8, dark);
            }
        }
        if (front) Feed();
        Vector2 lamp = Edge(6, 104) + Vector2.Up * 15;
        DrawTextureRectRegion(_observer, new Rect2(lamp - new Vector2(25, 27), 50, 54), new Rect2(775, 39, 50, 54));
        if (AnimationsEnabled && clock % UnitWorld.TicksPerSecond < 5)
            Glow(lamp, 56, new Color(1, 0.15f, 0.04f, 0.85f));
    }
}
