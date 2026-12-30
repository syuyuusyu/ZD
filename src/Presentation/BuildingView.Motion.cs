using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;

public partial class BuildingView
{
    // Pixel anchors are local to the source art. No animation state goes into a snapshot.
    private sealed class Motion
    {
        public required int Period { get; init; }
        public int[] Flag { get; init; }      // free edge, pole, bottom
        public int[] Wheel { get; init; }     // center, projected radii
        public int[] Stroke { get; init; }    // drill rectangle, travel
        public int[][] Lights { get; init; } = [];
        public int[][] Smoke { get; init; } = [];
    }

    private static readonly Dictionary<BuildingKind, Motion> Motions = LoadMotions();
    private static Dictionary<BuildingKind, Motion> LoadMotions()
    {
        using var stream = typeof(BuildingView).Assembly.GetManifestResourceStream("ZD.building-motion.json");
        return JsonSerializer.Deserialize<Dictionary<BuildingKind, Motion>>(stream);
    }

    internal bool AnimationsEnabled { get; set; } = true;
    internal static bool MachineryRunning(Building b) =>
        UnitWorld.Operating(b) && !b.Clearing && !b.Paused && !b.Upgrading;

    private readonly Vector2[] _quad = new Vector2[4], _uv = new Vector2[4];
    private readonly Vector2[] _rim = new Vector2[28], _rimUv = new Vector2[28];
    private GradientTexture2D _halo;
    private void Glow(Vector2 point, float radius, Color color)
    {
        _halo ??= new GradientTexture2D
        {
            Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial,
            FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1, 0.5f),
            Gradient = new Gradient
            {
                Offsets = [0, 0.35f, 1],
                Colors = [Colors.White, new Color(1, 1, 1, 0.55f), new Color(1, 1, 1, 0)]
            }
        };
        DrawTextureRect(_halo, new Rect2(point - Vector2.One * radius, Vector2.One * (2 * radius)), false, color);
    }

    private void DrawAnimatedSprite(Building b, Texture2D sprite, Rect2 rect, bool detail, int clock)
    {
        var kind = b.Definition.Kind;
        if (kind == BuildingKind.Headquarters && (b.HasObserver || b.Jobs.Contains(Product.Observer)))
        {
            DrawObserverRoof(b, sprite, rect, detail, clock);
            return;
        }
        if (kind is BuildingKind.Mill or BuildingKind.AdvancedMill)
        {
            int period = Motions[kind].Period;
            bool lit = AnimationsEnabled && MachineryRunning(b);
            DrawSolar(b, sprite, rect, Mathf.Tau * (clock % period) / period,
                MachineryRunning(b) || b.Upgrading ? Colors.White : new Color(0.68f, 0.7f, 0.75f), lit);
            return;
        }
        if (!AnimationsEnabled || !Motions.TryGetValue(kind, out var motion))
        {
            DrawTextureRect(sprite, rect, false);
            return;
        }
        bool running = MachineryRunning(b);
        Color tint = running || b.Upgrading ? Colors.White : new Color(0.7f, 0.73f, 0.78f);
        float angle = Mathf.Tau * (clock % motion.Period) / motion.Period;
        Vector2 scale = rect.Size / sprite.GetSize();
        if (kind == BuildingKind.OilPlatform)
            DrawPump(sprite, rect, angle, tint);
        else if (motion.Flag != null)
            DrawFlagSprite(sprite, rect, motion.Flag, angle, tint, kind == BuildingKind.Sawmill, detail);
        else DrawTextureRect(sprite, rect, false, tint);

        // Leave the main action visible when the camera frames the entire settlement.
        DrawSetTransform(rect.Position, 0, scale);
        if (motion.Wheel is { } wheel)
            DrawWheel(sprite, new Vector2(wheel[0], wheel[1]), new Vector2(wheel[2], wheel[3]), angle, tint);
        if (motion.Stroke is { } stroke)
            DrawPress(sprite, stroke, angle, tint, running, kind == BuildingKind.StoneWorkshop);
        if (kind == BuildingKind.Sawmill) DrawGrapple(sprite, angle, tint, rect.Position, scale);
        if (running)
        {
            float pulse = 0.5f + 0.33f * Mathf.Sin(angle) + 0.17f * Mathf.Sin(3 * angle);
            Color lamp = kind switch
            {
                BuildingKind.Relay or BuildingKind.OilPlatform => new Color(0.25f, 0.97f, 1),
                BuildingKind.EngineeringCenter => new Color(1, 0.13f, 0.06f),
                _ => new Color(1, 0.68f, 0.18f)
            };
            bool hot = kind is BuildingKind.Foundry or BuildingKind.PowerPlant;
            float halo = (hot ? 76 : 40) + pulse * 19;
            foreach (var p in motion.Lights)
                Glow(new Vector2(p[0], p[1]), halo * (detail ? 1 : 1.38f),
                    lamp with { A = 0.11f + 0.78f * pulse });
            foreach (var p in motion.Smoke)
                DrawSmoke(new Vector2(p[0], p[1]), angle / Mathf.Tau, hot, detail);
            if (kind == BuildingKind.Foundry)
            {
                DrawLine(new(528, 476), new(544, 533), new Color(1, 0.86f, 0.32f, 0.2f + pulse * 0.7f), 8 + pulse * 9, true);
                DrawSparks(new Vector2(542, 526), clock);
            }
            if (kind == BuildingKind.Relay)
            {
                var beacon = new Vector2(98, 98);
                float t = angle / Mathf.Tau;
                DrawArc(beacon, 32 + t * 58, 0, Mathf.Tau, detail ? 32 : 16, lamp with { A = 0.8f * (1 - t) }, 5, true);
            }
            if (b.Jobs.Count > 0)
            {
                // Use actual production progress, including training and research.
                var door = new Vector2(sprite.GetWidth() * 0.5f, sprite.GetHeight() * 0.69f);
                if (kind == BuildingKind.Workshop) door = new Vector2(294, 324);
                Glow(door, 58 + 14 * Mathf.Sin(b.WorkTicks * 0.45f), new Color(1, 0.56f, 0.12f, 0.57f));
                DrawSparks(door, b.WorkTicks);
            }
        }
        DrawSetTransform(Vector2.Zero);
    }

    private void DrawRoofEffects(Building b, Vector2[] corners, int clock)
    {
        var kind = b.Definition.Kind;
        if (kind is BuildingKind.Mill or BuildingKind.AdvancedMill || !Motions.TryGetValue(kind, out var motion)) return;
        float phase = (clock % motion.Period) / (float)motion.Period;
        float angle = phase * Mathf.Tau;
        if (motion.Flag != null && kind != BuildingKind.Barracks)
        {
            bool observer = kind == BuildingKind.Headquarters && (b.HasObserver || b.Jobs.Contains(Product.Observer));
            Vector2 mast = At(corners, observer ? 0.3f : 0.5f, 0.33f);
            float width = 8 + 4 * b.Definition.Size;
            _quad[0] = mast;
            _quad[3] = mast + Vector2.Down * 7;
            for (int i = 1; i <= 2; i++)
            {
                _quad[1] = mast + new Vector2(-width * i / 2, (2 + 2 * i) * Mathf.Sin(angle - 2 * i));
                _quad[2] = _quad[1] + Vector2.Down * (7 - i);
                DrawColoredPolygon(_quad, new Color(0.9f, 0.18f, 0.075f));
                _quad[0] = _quad[1];
                _quad[3] = _quad[2];
            }
            DrawCircle(mast, 2, _trim);
        }
        bool relay = kind == BuildingKind.Relay;
        Vector2 light = relay ? At(corners, 0.5f, 0.5f) + Vector2.Up * Height(27) : At(corners, 0.5f, 0.75f);
        Glow(light, relay ? 15 : 9, (relay ? _glass : _trim) with { A = 0.55f + 0.39f * Mathf.Sin(angle) });
        if (motion.Smoke.Length > 0)
        {
            DrawSetTransform(At(corners, 0.67f, 0.26f), 0, Vector2.One * 0.24f);
            DrawSmoke(Vector2.Zero, phase, b.Definition.Size >= 3, false);
            DrawSetTransform(Vector2.Zero);
        }
        if (b.Jobs.Count > 0)
        {
            DrawSetTransform(light, 0, Vector2.One * 0.45f);
            DrawSparks(Vector2.Zero, b.WorkTicks);
            DrawSetTransform(Vector2.Zero);
        }
    }

    private void DrawSmoke(Vector2 chimney, float phase, bool hot, bool detail)
    {
        int count = detail ? 5 : 3;
        for (int i = 0; i < count; i++)
        {
            float t = (phase + i / (float)count) % 1;
            float size = (hot ? 39 : 26) * (0.55f + 1.6f * t);
            Vector2 offset = new(t * (22 + 49 * t) + 8 * Mathf.Sin(t * Mathf.Tau), -t * (hot ? 166 : 115));
            var color = hot ? new Color(0.76f, 0.76f, 0.72f) : new Color(1, 0.98f, 0.91f);
            Glow(chimney + offset, size, color with { A = 0.77f * (1 - t) * Mathf.Min(1, t * 12) });
        }
    }

    private void DrawSparks(Vector2 point, int tick)
    {
        for (int i = 0; i < 5; i++)
        {
            float t = ((tick + i * 7) % 13) / 13f;
            Vector2 end = point + new Vector2((i - 2) * 20 * t, t * (85 * t - 48 - 7 * i));
            DrawLine(end, end + new Vector2(i - 2, 6 * t - 3), new Color(1, 0.83f, 0.36f, 1 - t), 3);
        }
    }

    // Warp only the unobstructed pennant, keeping the pole and roof stationary.
    private void DrawFlagSprite(Texture2D sprite, Rect2 rect, int[] flag, float angle, Color tint, bool grapple, bool detail)
    {
        Vector2 size = sprite.GetSize();
        DrawSetTransform(rect.Position, 0, rect.Size / size);
        float left = flag[0], pole = flag[1], bottom = flag[2];
        if (grapple) DrawLoggingFrame(sprite, bottom, tint);
        else Region(sprite, new Rect2(0, bottom, size.X, size.Y - bottom), tint);
        Region(sprite, new Rect2(0, 0, left, bottom), tint);
        Region(sprite, new Rect2(pole, 0, size.X - pole, bottom), tint);
        DrawPennant(sprite, left, pole, bottom, angle, tint, detail);
        DrawSetTransform(Vector2.Zero);
    }

    private void DrawPennant(Texture2D sprite, float left, float pole, float bottom, float angle, Color tint, bool detail)
    {
        Vector2 size = sprite.GetSize();
        int bands = detail ? 8 : 4;
        Vector2 previous = new(pole, 0);
        for (int i = 1; i <= bands; i++)
        {
            float t = i / (float)bands;
            float x = Mathf.Lerp(pole, left, t);
            Vector2 next = new(x, t * (pole - left) * 0.125f * Mathf.Sin(angle - t * 5.4f));
            _quad[0] = previous;
            _quad[1] = next;
            _quad[2] = next + Vector2.Down * bottom;
            _quad[3] = previous + Vector2.Down * bottom;
            for (int j = 0; j < 4; j++) _uv[j] = new Vector2(_quad[j].X, j < 2 ? 0 : bottom) / size;
            DrawColoredPolygon(_quad, tint, _uv, sprite);
            previous = next;
        }
    }

    private void Region(Texture2D texture, Rect2 source, Color tint) =>
        DrawTextureRectRegion(texture, source, source, tint);

    // The rim stays elliptical in screen space while its texture turns in the wheel plane.
    private void DrawWheel(Texture2D sprite, Vector2 center, Vector2 radii, float angle, Color tint)
    {
        Vector2 size = sprite.GetSize();
        for (int i = 0; i < _rim.Length; i++)
        {
            float a = i * Mathf.Tau / _rim.Length;
            _rim[i] = center + Vector2.FromAngle(a) * radii;
            _rimUv[i] = (center + Vector2.FromAngle(a - angle) * radii) / size;
        }
        DrawColoredPolygon(_rim, tint, _rimUv, sprite);
    }

    private void DrawPress(Texture2D sprite, int[] stroke, float angle, Color tint, bool running, bool stone)
    {
        var source = new Rect2(stroke[0], stroke[1], stroke[2], stroke[3]);
        float lift = (1 - Mathf.Cos(angle)) * 0.5f;
        float travel = stroke[4] * lift;
        // Retract into the housing. Restore the exposed stone beneath the workshop chisel.
        if (stone)
        {
            DrawRect(source, new Color(0.14f, 0.07f, 0.03f) * tint);
            DrawTextureRectRegion(sprite, new Rect2(422, 446, 54, 11), new Rect2(399, 453, 21, 10), tint);
        }
        else DrawRect(source, new Color(0.14f, 0.09f, 0.07f) * tint);
        var shortSize = source.Size - Vector2.Down * travel;
        DrawTextureRectRegion(sprite, new Rect2(source.Position, shortSize),
            new Rect2(source.Position + Vector2.Down * travel, shortSize), tint);
        if (!running || lift > 0.3f) return;
        Vector2 impact = source.End - Vector2.Right * source.Size.X / 2;
        for (int i = -1; i <= 1; i += 2)
            Glow(impact + new Vector2(i * (7 + lift * 52), -lift * 52), 13 + lift * 20,
                new Color(0.97f, 0.79f, 0.5f, 0.68f - lift * 2));
    }
}
