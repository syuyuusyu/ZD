using Godot;

internal sealed class DenseZombies(Color shadow, Color coat, Color roamerCoat, Color skin, Color dark)
{
    private readonly ArrayMesh[,,,,] _meshes = new ArrayMesh[2, 8, 5, 2, 3];

    internal static Color Coat(UnitType type, Color origin) => type switch
    {
        UnitType.Runner => origin.Lerp(new Color("f05c54"), 0.56f),
        UnitType.Executive => origin.Lerp(new Color("f6d872"), 0.72f),
        UnitType.Chubby => origin.Lerp(new Color("ad7642"), 0.45f),
        UnitType.Vaulter => origin.Lerp(new Color("d2c94b"), 0.66f),
        UnitType.Spitter => origin.Lerp(new Color("7fc45b"), 0.72f),
        UnitType.Behemoth => origin.Lerp(new Color("dc7748"), 0.7f),
        UnitType.Giant => origin.Lerp(new Color("a5b8be"), 0.7f),
        _ => origin
    };

    internal Mesh Get(UnitType type, bool assailant, int strideFrame, bool flipped, bool windup,
        bool vaulting = false)
    {
        int color = assailant ? 0 : 1;
        int direction = flipped ? 1 : 0;
        int shape = type switch
        {
            UnitType.Runner => 1,
            UnitType.Executive => 2,
            UnitType.Chubby => 3,
            UnitType.Vaulter => 4,
            UnitType.Spitter => 5,
            UnitType.Behemoth => 6,
            UnitType.Giant => 7,
            _ => 0
        };
        bool vaultingPose = vaulting && type == UnitType.Vaulter;
        int pose = vaultingPose ? 2 : windup ? 1 : 0;
        return _meshes[color, shape, strideFrame, direction, pose] ??=
            Build(Coat(type, assailant ? coat : roamerCoat), strideFrame - 2, flipped, shape,
                windup, vaultingPose);
    }

    private ArrayMesh Build(Color body, float stride, bool flipped, int shape, bool windup, bool vaulting)
    {
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        // The shadow remains offset to the right in world space when the figure turns.
        Ellipse(surface, new Vector2(flipped ? -1 : 1, 0), new Vector2(8, 8 * 0.52f), shadow);
        Vector2 bodyRadius = shape switch
        {
            3 => new Vector2(7, 6),
            6 => new Vector2(9, 7),
            7 => new Vector2(6, 5.5f),
            _ => Vector2.One * 5.5f
        };
        float lift = vaulting ? 7 : 0;
        float height = shape == 7 ? 3 : 0;
        Ellipse(surface, new Vector2(0, -7 - lift - height), bodyRadius, body);
        Ellipse(surface, new Vector2(2, -14 - lift - height),
            Vector2.One * (shape is 3 or 6 ? 5.3f : 4.8f), skin);
        if (shape == 2) Ellipse(surface, new Vector2(-2, -8), new Vector2(2, 4), new Color("303b36"));
        if (shape == 3) Ellipse(surface, new Vector2(-1, -4), new Vector2(3, 2), new Color("51533a"));
        var start = new Vector2(1, -8 - lift);
        var end = vaulting ? new Vector2(11, -21) : windup ? new Vector2(8, -18) : new Vector2(9, -6 + stride);
        var side = (end - start).Orthogonal().Normalized() * 1.5f;
        Triangle(surface, start + side, end + side, end - side, dark);
        Triangle(surface, start + side, end - side, start - side, dark);
        if (shape == 1) Triangle(surface, new Vector2(-4, -13), new Vector2(1, -12), new Vector2(-2, -8), new Color("c7c77a"));
        if (shape == 2) Ellipse(surface, new Vector2(0, -17), new Vector2(2, 1.5f), new Color("f3d89a"));
        if (shape == 4)
        {
            // Bright shoulder slash keeps the vaulting silhouette readable at crowd scale.
            Triangle(surface, new Vector2(-5, -10 - lift), new Vector2(3, -17 - lift),
                new Vector2(0, -9 - lift), new Color("f7e96b"));
        }
        if (shape == 5)
        {
            // Acid sacs and a forward jaw remain legible in the cached crowd mesh.
            Ellipse(surface, new Vector2(-5, -10 - lift), new Vector2(3, 2.8f), new Color("385d43"));
            Ellipse(surface, new Vector2(-5, -10 - lift), new Vector2(1.8f, 1.7f), new Color("b6ec55"));
            Ellipse(surface, new Vector2(-8, -15 - lift), new Vector2(2.5f, 2.2f), new Color("385d43"));
            Ellipse(surface, new Vector2(-8, -15 - lift), new Vector2(1.5f, 1.3f), new Color("e0ff83"));
            Triangle(surface, new Vector2(4, -14 - lift), new Vector2(11, -12 - lift),
                new Vector2(5, -10 - lift), new Color("e0ff83"));
        }
        if (shape == 6)
        {
            // Broad orange shoulders and a pale back ridge distinguish the far-hearing brute.
            Ellipse(surface, new Vector2(-5, -11), new Vector2(4, 3.5f), new Color("f1a45f"));
            Ellipse(surface, new Vector2(-6, -11), new Vector2(2.2f, 2), new Color("ffe0a0"));
            Triangle(surface, new Vector2(4, -12), new Vector2(12, -10), new Vector2(5, -8), dark);
        }
        if (shape == 7)
        {
            // Tall silhouette and a cool chest stripe keep the noise-immune giant distinct.
            Ellipse(surface, new Vector2(-3, -13), new Vector2(2.2f, 5), new Color("d5e2dd"));
            Triangle(surface, new Vector2(3, -19), new Vector2(8, -18), new Vector2(5, -15), dark);
            Ellipse(surface, new Vector2(5, -14), Vector2.One * 1.6f, new Color("6ed9c2"));
        }
        return surface.Commit();
    }

    private static void Ellipse(SurfaceTool surface, Vector2 center, Vector2 radius, Color color)
    {
        const int segments = 20;
        for (int i = 0; i < segments; i++)
        {
            var a = center + Vector2.Right.Rotated(Mathf.Tau * i / segments) * radius;
            var b = center + Vector2.Right.Rotated(Mathf.Tau * (i + 1) / segments) * radius;
            Triangle(surface, center, a, b, color);
        }
    }

    private static void Triangle(SurfaceTool surface, Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        surface.SetColor(color);
        surface.AddVertex(new Vector3(a.X, a.Y, 0));
        surface.AddVertex(new Vector3(b.X, b.Y, 0));
        surface.AddVertex(new Vector3(c.X, c.Y, 0));
    }
}
