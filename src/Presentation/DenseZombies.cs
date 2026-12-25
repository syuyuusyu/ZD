using Godot;

internal sealed class DenseZombies(Color shadow, Color coat, Color roamerCoat, Color skin, Color dark)
{
    private readonly ArrayMesh[,,,,] _meshes = new ArrayMesh[2, 4, 5, 2, 2];

    internal static Color Coat(UnitType type, Color origin) => type switch
    {
        UnitType.Runner => origin.Lerp(new Color("f05c54"), 0.56f),
        UnitType.Executive => origin.Lerp(new Color("f6d872"), 0.72f),
        UnitType.Chubby => origin.Lerp(new Color("ad7642"), 0.45f),
        _ => origin
    };

    internal Mesh Get(UnitType type, bool assailant, int strideFrame, bool flipped, bool windup)
    {
        int color = assailant ? 0 : 1;
        int direction = flipped ? 1 : 0;
        int shape = type switch
        {
            UnitType.Runner => 1,
            UnitType.Executive => 2,
            UnitType.Chubby => 3,
            _ => 0
        };
        int pose = windup ? 1 : 0;
        return _meshes[color, shape, strideFrame, direction, pose] ??=
            Build(Coat(type, assailant ? coat : roamerCoat), strideFrame - 2, flipped, shape, windup);
    }

    private ArrayMesh Build(Color body, float stride, bool flipped, int shape, bool windup)
    {
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        // The shadow remains offset to the right in world space when the figure turns.
        Ellipse(surface, new Vector2(flipped ? -1 : 1, 0), new Vector2(8, 8 * 0.52f), shadow);
        Vector2 bodyRadius = shape == 3 ? new Vector2(7, 6) : Vector2.One * 5.5f;
        Ellipse(surface, new Vector2(0, -7), bodyRadius, body);
        Ellipse(surface, new Vector2(2, -14), Vector2.One * (shape == 3 ? 5.3f : 4.8f), skin);
        if (shape == 2) Ellipse(surface, new Vector2(-2, -8), new Vector2(2, 4), new Color("303b36"));
        if (shape == 3) Ellipse(surface, new Vector2(-1, -4), new Vector2(3, 2), new Color("51533a"));
        var start = new Vector2(1, -8);
        var end = windup ? new Vector2(8, -18) : new Vector2(9, -6 + stride);
        var side = (end - start).Orthogonal().Normalized() * 1.5f;
        Triangle(surface, start + side, end + side, end - side, dark);
        Triangle(surface, start + side, end - side, start - side, dark);
        if (shape == 1) Triangle(surface, new Vector2(-4, -13), new Vector2(1, -12), new Vector2(-2, -8), new Color("c7c77a"));
        if (shape == 2) Ellipse(surface, new Vector2(0, -17), new Vector2(2, 1.5f), new Color("f3d89a"));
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
