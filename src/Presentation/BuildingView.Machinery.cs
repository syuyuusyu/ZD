using Godot;

public partial class BuildingView
{
    // Cut moving parts from the original texture once. Reuse both vertex and UV buffers.
    private sealed class Cutout
    {
        public readonly Vector2[] Points, UV;
        public Cutout(Vector2 size, Vector2 origin, params Vector2[] pixels)
        {
            Points = pixels;
            UV = new Vector2[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                UV[i] = pixels[i] / size;
                Points[i] -= origin;
            }
        }
    }

    private static readonly Vector2 PumpPivot = new(166, 79);
    private static readonly Cutout PumpStand = new(new(387, 392), default,
        new(0, 164), new(109, 164), new(136, 87), new(190, 91), new(222, 162),
        new(264, 162), new(264, 180), new(284, 194), new(387, 194),
        new(387, 392), new(0, 392));
    private static readonly Cutout PumpBeam = new(new(387, 392), PumpPivot,
        new(25, 0), new(96, 0), new(96, 32), new(300, 58), new(300, 86),
        new(282, 98), new(265, 102), new(187, 92), new(166, 98),
        new(140, 86), new(84, 80), new(69, 133), new(39, 133), new(39, 60), new(25, 60));

    private void DrawPump(Texture2D sprite, Rect2 rect, float angle, Color tint)
    {
        Vector2 scale = rect.Size / sprite.GetSize();
        DrawSetTransform(rect.Position, 0, scale);
        DrawColoredPolygon(PumpStand.Points, tint, PumpStand.UV, sprite);
        Vector2 crank = new(243, 236);
        // Cover the original pin and turn the flywheel counterweight with the crank.
        DrawCircle(crank, 55, new Color(0.64f, 0.16f, 0.07f) * tint);
        DrawWheel(sprite, crank, new Vector2(51, 54), angle, tint);
        Vector2 pin = crank + new Vector2(32, -25).Rotated(angle);
        Vector2 arm = new(110, 7);
        // Circle intersection keeps the pitman at a constant 129 px throughout the stroke.
        Vector2 delta = pin - PumpPivot;
        float reach = (delta.LengthSquared() + arm.LengthSquared() - 129 * 129) / (2 * delta.Length() * arm.Length());
        float tilt = delta.Angle() - Mathf.Acos(Mathf.Clamp(reach, -1, 1)) - arm.Angle();
        Vector2 top = PumpPivot + arm.Rotated(tilt);
        Vector2 cable = PumpPivot + new Vector2(-131, -22).Rotated(tilt);
        Color dark = new Color(0.19f, 0.09f, 0.06f) * tint;
        DrawLine(cable, new Vector2(35, 175), dark, 6, true);
        DrawLine(cable, new Vector2(35, 175), _light * tint, 2, true);
        DrawLine(pin, top, dark, 19, true);
        DrawLine(pin, top, new Color(0.82f, 0.18f, 0.05f) * tint, 13, true);
        DrawLine(pin + Vector2.Left * 5, top + Vector2.Left * 5, _trim * tint, 2);
        DrawCircle(pin, 10, dark);
        DrawCircle(pin, 7, _trim * tint);
        DrawSetTransform(rect.Position + PumpPivot * scale, tilt, scale);
        DrawColoredPolygon(PumpBeam.Points, tint, PumpBeam.UV, sprite);
        DrawSetTransform(Vector2.Zero);
    }

    private static readonly Cutout Grapple = new(new(387, 391), new(159, 125),
        new(148, 125), new(169, 125), new(176, 184), new(202, 210),
        new(194, 250), new(175, 264), new(169, 258), new(181, 228),
        new(159, 209), new(136, 228), new(149, 260), new(132, 261),
        new(117, 225), new(125, 203), new(142, 189));

    private static readonly Cutout LeftPost = new(new(387, 391), default,
        new(0, 141), new(148, 141), new(140, 182), new(118, 204), new(118, 265), new(0, 265));
    private static readonly Cutout RightPost = new(new(387, 391), default,
        new(170, 141), new(387, 141), new(387, 265), new(200, 265), new(200, 206), new(175, 185));

    private void DrawLoggingFrame(Texture2D sprite, float bottom, Color tint)
    {
        Region(sprite, new Rect2(0, bottom, 387, 141 - bottom), tint);
        Region(sprite, new Rect2(0, 265, 387, 126), tint);
        DrawColoredPolygon(LeftPost.Points, tint, LeftPost.UV, sprite);
        DrawColoredPolygon(RightPost.Points, tint, RightPost.UV, sprite);
        // Extend the unobstructed strip of planks under the jaws. Keep the arch transparent.
        _quad[0] = new(118, 243);
        _quad[1] = new(200, 208);
        _quad[2] = new(200, 265);
        _quad[3] = new(118, 265);
        Vector2 size = sprite.GetSize();
        _uv[0] = new Vector2(147, 232) / size;
        _uv[1] = new Vector2(171, 222) / size;
        _uv[2] = new Vector2(171, 275) / size;
        _uv[3] = new Vector2(147, 264) / size;
        DrawColoredPolygon(_quad, tint, _uv, sprite);
    }

    private void DrawGrapple(Texture2D sprite, float angle, Color tint, Vector2 origin, Vector2 scale)
    {
        DrawSetTransform(origin + new Vector2(159, 125) * scale, 0.19f * Mathf.Sin(angle), scale);
        DrawColoredPolygon(Grapple.Points, tint, Grapple.UV, sprite);
        DrawSetTransform(origin, 0, scale);
    }
}
