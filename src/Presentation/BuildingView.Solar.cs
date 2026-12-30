using Godot;

public partial class BuildingView
{
    // Local coordinates in the two 1254 px concept sheets. Only the outlined faces
    // are sampled, so the paper background and baked ground shadow stay outside the game.
    private static readonly Vector2 SolarSheet = new(1254, 1254);
    private static readonly Cutout TimberBase = new(SolarSheet, default,
        new(151, 663), new(336, 679), new(333, 799), new(380, 789), new(449, 778),
        new(570, 773), new(620, 765), new(687, 724), new(882, 715), new(994, 504), new(1043, 492), new(1079, 530),
        new(1080, 600), new(1060, 636), new(1121, 846), new(1124, 872), new(1142, 887),
        new(1141, 945), new(686, 1115), new(685, 1123), new(626, 1143), new(567, 1124),
        new(567, 1114), new(116, 966), new(116, 910), new(151, 895), new(159, 793),
        new(145, 781), new(145, 751), new(158, 720), new(148, 700));
    private static readonly Cutout SteelBase = new(SolarSheet, default,
        new(151, 668), new(336, 681), new(334, 795), new(397, 763), new(512, 752),
        new(619, 755), new(695, 716), new(886, 718), new(986, 495), new(1019, 462), new(1061, 459),
        new(1102, 487), new(1120, 548), new(1114, 597), new(1080, 641),
        new(1115, 823), new(1123, 880), new(1146, 897), new(1146, 942),
        new(687, 1116), new(683, 1125), new(626, 1144), new(567, 1125), new(567, 1117),
        new(117, 965), new(114, 913), new(150, 889), new(157, 799), new(143, 777),
        new(146, 746), new(159, 711), new(151, 708));
    private static readonly Cutout BlueArray = new(SolarSheet, default,
        new(413, 162), new(456, 164), new(1100, 198), new(1126, 200), new(1140, 238),
        new(1118, 279), new(919, 683), new(893, 721), new(115, 659), new(100, 630));
    private static readonly Cutout BlackArray = new(SolarSheet, default,
        new(408, 156), new(1124, 194), new(1141, 236), new(1123, 279), new(935, 672),
        new(903, 725), new(112, 663), new(98, 629));
    private static readonly Transform2D PanelBasis = new(new(756, 45), new(-275, 478), new(621, 428));
    private static readonly Transform2D PanelInverse = PanelBasis.AffineInverse();
    private readonly Color[] _reflection = new Color[4];

    private void DrawSolar(Building b, Texture2D sprite, Rect2 rect, float angle, Color tint, bool lit)
    {
        bool advanced = b.Definition.Kind == BuildingKind.AdvancedMill;
        var deck = advanced ? SteelBase : TimberBase;
        float scale = rect.Size.X / 1050;
        var frame = new Transform2D(Vector2.Right * scale, Vector2.Down * scale,
            rect.End - new Vector2(rect.Size.X / 2, 0) - new Vector2(626, 1144) * scale);
        DrawSetTransformMatrix(frame);
        Color iron = new Color(0.16f, 0.115f, 0.085f) * tint;
        Color rail = (advanced ? new Color(0.25f, 0.37f, 0.39f) : new Color(0.56f, 0.29f, 0.10f)) * tint;
        // Extend the open truss behind the panel so the sky shows through the gaps.
        void Brace(Vector2 from, Vector2 to)
        {
            DrawLine(from, to, iron, 57, true);
            DrawLine(from, to, rail, 39, true);
            DrawLine(from + Vector2.Up * 11, to + Vector2.Up * 11, _trim * tint, 5, true);
        }
        Brace(new(335, 807), new(653, 560));
        Brace(new(276, 587), new(543, 799));
        Brace(new(184, 698), new(283, 429));
        Brace(new(875, 739), new(1036, 541));
        Brace(new(171, 648), new(881, 695));
        DrawColoredPolygon(deck.Points, tint, deck.UV, sprite);
        if (!advanced)
        {
            _quad[0] = new(1008, 686);
            _quad[1] = new(1021, 690);
            _quad[2] = new(1066, 824);
            _quad[3] = new(949, 824);
            DrawColoredPolygon(_quad, iron);
        }
        if (lit)
        {
            foreach (var p in Motions[b.Definition.Kind].Lights)
                Glow(new(p[0], p[1]), 100, new Color(1, 0.86f, 0.44f, 0.55f + 0.22f * Mathf.Sin(angle * 4)));
        }

        // Orthographic projection of a rigid tracker. The pitch changes both the
        // projected depth and the foreshortening, never the width of the hinge.
        float pitch = 0.72f + 0.31f * Mathf.Sin(angle);
        Vector2 depth = new(-366 * Mathf.Cos(pitch), 138 * Mathf.Cos(pitch) + 568 * Mathf.Sin(pitch));
        var pose = new Transform2D(PanelBasis.X, depth, PanelBasis.Origin);
        DrawPanel(sprite, advanced, frame * pose * PanelInverse, angle, tint, lit);
        DrawSetTransform(Vector2.Zero);
    }

    private void DrawSolarTop(Building b, Vector2 center, float angle)
    {
        bool lit = AnimationsEnabled && MachineryRunning(b);
        bool advanced = b.Definition.Kind == BuildingKind.AdvancedMill;
        var sprite = SpriteFor(b.Definition.Kind);
        var deck = advanced ? SteelBase : TimberBase;
        var tint = MachineryRunning(b) || b.Upgrading ? Colors.White : new Color(0.68f, 0.7f, 0.75f);
        DrawSetTransform(center - new Vector2(626, 800) * 0.1f, 0, Vector2.One * 0.1f);
        DrawColoredPolygon(deck.Points, tint, deck.UV, sprite);
        DrawSetTransform(Vector2.Zero);
        float pitch = 0.72f + 0.31f * Mathf.Sin(angle);
        var pose = new Transform2D(Vector2.Right * 56, Vector2.Down * (61 * Mathf.Cos(pitch)), center);
        DrawLine(center - Vector2.Right * 32 + Vector2.Down * 15, center + Vector2.Right * 32 + Vector2.Down * 15, _steel, 7);
        DrawLine(center - Vector2.Right * 26 + Vector2.Down * 17, center - Vector2.Right * 17 + Vector2.Down * 7,
            advanced ? _steel : _shade, 5, true);
        DrawLine(center + Vector2.Right * 26 + Vector2.Down * 17, center + Vector2.Right * 17 + Vector2.Down * 7,
            advanced ? _steel : _shade, 5, true);
        DrawPanel(sprite, advanced, pose * PanelInverse, angle, tint, lit);
        DrawSetTransform(Vector2.Zero);
    }

    private void DrawPanel(Texture2D sprite, bool advanced, Transform2D pose, float angle, Color tint, bool lit)
    {
        var panel = advanced ? BlackArray : BlueArray;
        DrawSetTransformMatrix(pose);
        DrawColoredPolygon(panel.Points, tint, panel.UV, sprite);
        if (!lit) return;

        // Slide a soft sky reflection across the glass twice per tracking cycle.
        // Clip both ends of each strip at the frame, including oblique incidence.
        float sweep = 0.5f + 0.84f * Mathf.Sin(angle);
        Color sky = advanced ? new Color(0.71f, 0.87f, 1) : new Color(0.85f, 0.96f, 1);
        for (int i = -2; i < 2; i++)
        {
            float x0 = sweep + i * 0.114f, x1 = x0 + 0.114f;
            if (x1 <= -0.12f || x0 >= 1.12f) continue;
            _quad[0] = Glass(x0 + 0.12f, 0);
            _quad[1] = Glass(x1 + 0.12f, 0);
            _quad[2] = Glass(x1 - 0.12f, 1);
            _quad[3] = Glass(x0 - 0.12f, 1);
            _reflection[0] = _reflection[3] = sky with { A = Shine(i) };
            _reflection[1] = _reflection[2] = sky with { A = Shine(i + 1) };
            DrawPolygon(_quad, _reflection);
        }
        float alpha = Mathf.SmoothStep(0, 0.20f, Mathf.Min(sweep, 1 - sweep));
        if (alpha <= 0) return;
        var glint = Glass(sweep + 0.04f, 0.33f);
        Glow(glint, 116, sky with { A = alpha * 0.8f });
        Vector2 ray = new(65, 4);
        DrawLine(glint - ray, glint + ray, Colors.White with { A = alpha }, 9, true);
        DrawLine(glint + Vector2.Up * 37, glint + Vector2.Down * 37, Colors.White with { A = alpha }, 8, true);
        DrawCircle(glint, 13, Colors.White with { A = alpha });
    }

    private static float Shine(int band) => Mathf.Abs(band) switch { 0 => 0.72f, 1 => 0.21f, _ => 0 };
    private static Vector2 Glass(float x, float y)
    {
        x = Mathf.Clamp(x, 0, 1);
        return new Vector2(434, 197).Lerp(new(1072, 230), x)
            .Lerp(new Vector2(154, 613).Lerp(new(846, 666), x), y);
    }
}
