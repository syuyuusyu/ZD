using Godot;

public partial class BuildingView
{
    // Keep the tile's 64 x 32 diamond intact. Only the vertical faces change height.
    private const float WallRise = 32;
    private void Face(Texture2D texture, Vector2 a, Vector2 b, Vector2 c, Vector2 d,
        Vector2 u, Vector2 v, Vector2 w, Vector2 x, Color tint)
    {
        _quad[0] = a; _quad[1] = b; _quad[2] = c; _quad[3] = d;
        _uv[0] = u; _uv[1] = v; _uv[2] = w; _uv[3] = x;
        DrawColoredPolygon(_quad, tint, _uv, texture);
    }

    private void DrawWall(Vector2[] c, BuildingKind kind)
    {
        var tex = SpriteFor(kind);
        bool stone = kind == BuildingKind.StoneWall;
        var rise = Vector2.Up * (_isometric ? WallRise : 0);
        Vector2 n = stone ? new(0.5f, 0.047f) : new(0.5f, 0.01f);
        Vector2 e = stone ? new(0.741f, 0.174f) : new(0.987f, 0.14f);
        Vector2 s = stone ? new(0.5f, 0.304f) : new(0.5f, 0.272f);
        Vector2 w = new(1 - e.X, e.Y);
        if (_isometric)
        {
            Vector2 drop = Vector2.Down * (stone ? 0.644f : 0.712f);
            Face(tex, c[3] + rise, c[2] + rise, c[2], c[3], w, s, s + drop, w + drop, Colors.White);
            Face(tex, c[2] + rise, c[1] + rise, c[1], c[2], s, e, e + drop, s + drop, Colors.White);
        }
        Face(tex, c[0] + rise, c[1] + rise, c[2] + rise, c[3] + rise, n, e, s, w, Colors.White);
        OutlineShifted(c, rise);
    }

    private void OutlineShifted(Vector2[] c, Vector2 lift)
    {
        for (int i = 0; i < 4; i++)
            DrawLine(c[i] + lift, c[(i + 1) % 4] + lift, new Color("24160ed0"), 1.1f);
    }

    private void DrawWallHit(Building b, Vector2[] c, int age)
    {
        var origin = At(c, (b.Id & 1) == 0 ? 0.32f : 0.68f, 0.6f) + Vector2.Up * Height(WallRise);
        var chip = b.Definition.Kind == BuildingKind.StoneWall ? new Color("e6e0cf") : new Color("f0b163");
        float fade = 1 - age / 6f;
        Glow(origin, 14, chip with { A = 0.8f * fade });
        for (int i = -1; i <= 1; i++)
        {
            var velocity = new Vector2(i * 2.3f, -5 + Mathf.Abs(i));
            var p = origin + velocity * age + Vector2.Down * (0.9f * age * age);
            DrawLine(p, p + velocity * 0.7f, chip with { A = fade }, 2, true);
        }
    }

    // The sheet's front and overhead views map onto the two sliding leaves.
    // UV clipping keeps the rivets and warning stripes at a fixed scale during travel.
    private void GateStructure(BuildingDefinition definition, Vector2[][] cells, Color? previewTint = null, float opening = 0)
    {
        var tex = SpriteFor(definition.Kind);
        Vector2 center = At(cells[1], 0.5f, 0.5f);
        Vector2 step = At(cells[2], 0.5f, 0.5f) - center;
        if (step.X < 0) step = -step;
        // A grid normal projects obliquely in the isometric view.
        var depth = _isometric && step.X != 0 && step.Y != 0
            ? new Vector2(-10 * Mathf.Sign(step.Y), 5)
            : new Vector2(-step.Y, step.X).Normalized() * (_isometric ? 8 : 10);
        var lift = _isometric ? Vector2.Up * WallRise : Vector2.Zero;
        var tint = previewTint ?? Colors.White;
        var edge = previewTint ?? new Color("30201a");
        // The corners of a diagonal leaf project beyond its axis. Leave room inside the end tiles.
        float halfLength = !_isometric && step.X != 0 && step.Y != 0 ? 1.5f - depth.Length() / step.Length() : 1.5f;
        for (int side = -1; side <= 1; side += 2)
        {
            float travel = 0.79f * opening;
            var start = center + step * (side * halfLength * travel);
            var end = center + step * (side * halfLength);
            float from = 0.5f, to = from + side * 0.5f * (1 - travel);
            if (_isometric && step.X != 0)
            {
                float u = Mathf.Lerp(0.093f, 0.405f, from), v = Mathf.Lerp(0.093f, 0.405f, to);
                var a = start + depth;
                var b = end + depth;
                Face(tex, a + lift, b + lift, b, a, new(u, 0.125f), new(v, 0.125f), new(v, 0.377f), new(u, 0.377f), tint);
                DrawLine(a, b, edge, 1.6f, true);
                DrawLine(a, a + lift, edge, 1.5f);
                DrawLine(b, b + lift, edge, 1.5f);
            }
            else if (_isometric)
            {
                var p = side == 1 ? end : start;
                Face(tex, p - depth + lift, p + depth + lift, p + depth, p - depth,
                    new(0.1f, 0.126f), new(0.17f, 0.126f), new(0.17f, 0.376f), new(0.1f, 0.376f), tint);
            }
            float x0 = Mathf.Lerp(0.093f, 0.405f, from), x1 = Mathf.Lerp(0.093f, 0.405f, to);
            Face(tex, start - depth + lift, end - depth + lift, end + depth + lift, start + depth + lift,
                new(x0, 0.126f), new(x1, 0.126f), new(x1, 0.171f), new(x0, 0.171f), tint);
            Outline(_quad, edge, 1.2f);
        }
    }

    // Silhouettes and attachment points are in the concept sheets' 460-unit square.
    // Using UV contours lets both pennants fly independently of their fixed poles.
    private static readonly Vector2[] WoodLookout =
    [
        new(230,40), new(322,82), new(314,98), new(314,180), new(307,198), new(310,283),
        new(308,377), new(311,400), new(230,444), new(145,407), new(146,287), new(150,265),
        new(150,195), new(142,182), new(144,97), new(136,84)
    ];
    private static readonly Vector2[] StoneLookout =
    [
        new(230,33), new(241,38), new(242,49), new(272,62), new(272,70), new(308,82),
        new(324,72), new(337,78), new(338,140), new(329,161), new(330,378), new(331,393),
        new(230,449), new(123,407), new(126,157), new(117,135), new(117,80), new(131,72),
        new(145,80), new(167,72), new(170,78), new(185,73), new(185,65), new(218,52), new(218,39)
    ];
    private static readonly Vector2[] WoodLookoutUV = System.Array.ConvertAll(WoodLookout, p => p / 460);
    private static readonly Vector2[] StoneLookoutUV = System.Array.ConvertAll(StoneLookout, p => p / 460);

    private void DrawLookout(Building b, Vector2[] c, int clock)
    {
        bool stone = b.Definition.Kind == BuildingKind.StoneWatchtower;
        bool moving = AnimationsEnabled && MachineryRunning(b);
        var tex = SpriteFor(b.Definition.Kind);
        float phase = moving ? clock * 0.145f : 0;
        if (!_isometric)
        {
            var deck = Inset(c, 0.04f, 0.96f);
            Face(SpriteFor(BuildingKind.Wall), deck[0], deck[1], deck[2], deck[3],
                new(0.5f, 0.01f), new(0.98f, 0.14f), new(0.5f, 0.27f), new(0.02f, 0.14f), Colors.White);
            Outline(deck, _ink, 5);
            Outline(deck, stone ? _light : _trim, 3);
            for (int i = 0; i < 4; i++)
            {
                Vector2 post = deck[i];
                DrawRect(new Rect2(post - Vector2.One * 4, Vector2.One * 8), _ink);
                DrawRect(new Rect2(post - Vector2.One * 3, Vector2.One * 6), stone ? _stone : _trim);
            }
            DrawPennant(At(c, 0.7f, 0.15f), phase);
            Vector2 center = At(c, 0.5f, 0.5f);
            var direction = Vector2.FromAngle(1.5f + (moving ? Mathf.Sin(clock * 0.045f) : 0));
            DrawLine(center, center + direction * 11, _ink, 7);
            DrawCircle(center, 6, _steel);
            DrawCircle(center + direction * 11, 3.5f, _trim);
            if (moving) Glow(center + direction * 11, 15, new Color("ffda80ed"));
            return;
        }
        var scale = new Vector2(stone ? 0.265f : 0.315f, 0.22f);
        DrawSetTransform(c[2] - new Vector2(230, 448) * scale, 0, scale);
        DrawColoredPolygon(stone ? StoneLookout : WoodLookout, Colors.White, stone ? StoneLookoutUV : WoodLookoutUV, tex);
        if (!stone)
        {
            Polygon([new(161, 100), new(193, 108), new(193, 121), new(161, 130)], new Color("331c11"));
            Polygon([new(263, 108), new(297, 99), new(297, 128), new(263, 118)], new Color("331c11"));
        }
        var mast = stone ? new Vector2(198, 16) : new Vector2(230, 11);
        DrawLine(mast, mast + Vector2.Down * 44, new Color("542b14"), 10);
        DrawLine(mast, mast + Vector2.Down * 44, new Color("d88a40"), 5);
        DrawCircle(mast, 7, _ink);
        DrawCircle(mast, 5, _trim);
        DrawSetTransform(Vector2.Zero);
        var pole = c[2] + (mast - new Vector2(230, 448)) * scale;
        DrawPennant(pole, phase);
        if (!moving) return;
        var lamp = c[2] + ((stone ? new Vector2(308, 159) : new Vector2(208, 101)) - new Vector2(230, 448)) * scale;
        var ray = new Vector2((stone ? 1 : -1) * 0.65f + 0.63f * Mathf.Sin(clock * 0.045f), 1).Normalized();
        Polygon([lamp, lamp + ray.Rotated(-0.17f) * 48, lamp + ray.Rotated(0.17f) * 48], new Color("ffdd8330"));
        Glow(lamp, 14 + 3 * Mathf.Sin(phase), new Color("ffdc87ed"));
        Glow(lamp + ray * 45, 11, new Color("ffc55864"));
    }

    private void DrawReconTower(BuildingKind kind, Vector2[] c, int clock, bool active)
    {
        Vector2 center = At(c, 0.5f, 0.5f);
        var sprite = _isometric ? SpriteFor(kind) : TopSpriteFor(kind);
        var rect = _isometric ? new Rect2(center - new Vector2(54, 108 * 0.945f), Vector2.One * 108)
            : new Rect2(c[0], c[2] - c[0]);
        DrawTextureRect(sprite, rect, false, active ? Colors.White : new Color("879292"));
        if (!active || !AnimationsEnabled) return;
        float pulse = 0.5f + 0.5f * Mathf.Sin(clock * 0.12f);
        var lamp = rect.Position + rect.Size * new Vector2(kind == BuildingKind.RadarTower ? 0.72f : 0.61f, 0.3f);
        Glow(lamp, 4 + pulse * 5, new Color("73e5d8") with { A = 0.18f + pulse * 0.68f });
    }

    private void DrawPennant(Vector2 pole, float phase)
    {
        Vector2 prev = pole + Vector2.Down;
        for (int i = 1; i <= 7; i++)
        {
            var next = pole + new Vector2(-4 * i, 1 + i * 0.54f + Mathf.Sin(phase - i * 0.77f) * i * 0.5f);
            var tip = next + Vector2.Down * (i == 7 ? 1 : 7);
            _quad[0] = prev; _quad[1] = next; _quad[2] = tip; _quad[3] = prev + Vector2.Down * 7;
            Polygon(_quad, new Color("c32d17"));
            DrawLine(prev, next, new Color("ff8754"), 1);
            DrawLine(_quad[3], tip, new Color("771b12"), 1);
            prev = next;
        }
    }

    private void DrawBallista(Building b, Vector2[] c, int clock)
    {
        var tex = SpriteFor(b.Definition.Kind);
        var pad = Inset(c, 0.06f, 0.94f);
        Vector2 lift = Vector2.Up * (_isometric ? 52 : 0);
        if (_isometric)
        {
            Face(tex, pad[3] + lift, pad[2] + lift, pad[2], pad[3],
                new(0.174f, 0.373f), new(0.5f, 0.484f), new(0.5f, 0.922f), new(0.174f, 0.777f), Colors.White);
            Face(tex, pad[2] + lift, pad[1] + lift, pad[1], pad[2],
                new(0.5f, 0.484f), new(0.81f, 0.37f), new(0.81f, 0.77f), new(0.5f, 0.922f), Colors.White);
        }
        Face(SpriteFor(BuildingKind.Wall), pad[0] + lift, pad[1] + lift, pad[2] + lift, pad[3] + lift,
            new(0.5f, 0.01f), new(0.98f, 0.14f), new(0.5f, 0.27f), new(0.02f, 0.14f), Colors.White);
        OutlineShifted(pad, lift);
        var pivot = At(c, 0.5f, 0.5f) + lift;
        bool moving = AnimationsEnabled && MachineryRunning(b);
        var heading = moving ? _camera.Projection.ToWorld(_seenBuildings[b.Id].Aim) : Vector2.Zero;
        float angle = heading.IsZeroApprox() ? 2.7f + (moving ? 0.64f * Mathf.Sin(clock * 0.037f) : 0) : heading.Angle();
        int age = moving && b.NextAttackTick > 0 ? _world.Tick + b.Definition.Weapon.AttackTicks - b.NextAttackTick : 99;
        float recoil = Mathf.Clamp(4 - age, 0, 4) * 1.6f;
        float reload = Mathf.Clamp(age / 9f, 0, 1);
        DrawSetTransform(pivot, 0, new Vector2(1, _isometric ? 0.54f : 1));
        DrawCircle(Vector2.Zero, 24, new Color("382217"));
        DrawCircle(Vector2.Zero, 22, new Color("a55c32"));
        DrawCircle(Vector2.Zero, 17, new Color("412920"));
        for (int i = 0; i < 10; i++) DrawCircle(Vector2.FromAngle(i * Mathf.Tau / 10) * 19.5f, 1.4f, _trim);
        DrawSetTransform(pivot + Vector2.Up * Height(11) - Vector2.FromAngle(angle) * recoil, angle);
        var rear = new Vector2(-22, 0);
        var front = new Vector2(24, 0);
        DrawLine(rear, front, new Color("291712"), 13);
        DrawLine(rear, front, new Color("ad5626"), 10);
        DrawLine(rear, front, new Color("502920"), 5);
        for (int side = -1; side <= 1; side += 2)
        {
            Vector2 tip = new(2, side * 29);
            var bend = new Vector2(14, side * 19);
            DrawLine(tip, new Vector2(9 - 28 * reload, 0), new Color("f7cd8c"), 1.3f, true);
            Vector2[] arm = [new(17, 0), bend, tip];
            DrawPolyline(arm, new Color("402418"), 7, true);
            DrawPolyline(arm, new Color("d27f34"), 4.5f, true);
            DrawPolyline(arm, new Color("f5bd62"), 1.4f, true);
            DrawCircle(tip, 3.5f, _ink);
            DrawCircle(tip, 2, _trim);
        }
        if (reload > 0.5f)
        {
            DrawLine(new(-16, 0), new(31, 0), _ink, 4);
            DrawLine(new(-16, 0), new(31, 0), new Color("ffdda0"), 2);
            Polygon([new(38, 0), new(28, -5), new(28, 5)], new Color("dfe5db"));
            Polygon([new(38, 0), new(28, 0), new(28, 5)], _shade);
        }
        DrawSetTransform(Vector2.Zero);
    }
}
