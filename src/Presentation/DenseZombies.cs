using Godot;

internal sealed class DenseZombies(Color shadow, Color coat, Color roamerCoat, Color skin, Color dark)
{
    private readonly ArrayMesh[,,] _meshes = new ArrayMesh[2, 5, 2];

    internal Mesh Get(bool assailant, int strideFrame, bool flipped)
    {
        int color = assailant ? 0 : 1;
        int direction = flipped ? 1 : 0;
        return _meshes[color, strideFrame, direction] ??=
            Build(assailant ? coat : roamerCoat, strideFrame - 2, flipped);
    }

    private ArrayMesh Build(Color body, float stride, bool flipped)
    {
        using var surface = new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        // The shadow remains offset to the right in world space when the figure turns.
        Ellipse(surface, new Vector2(flipped ? -1 : 1, 0), new Vector2(8, 8 * 0.52f), shadow);
        Ellipse(surface, new Vector2(0, -7), Vector2.One * 5.5f, body);
        Ellipse(surface, new Vector2(2, -14), Vector2.One * 4.8f, skin);
        var start = new Vector2(1, -8);
        var end = new Vector2(9, -6 + stride);
        var side = (end - start).Orthogonal().Normalized() * 1.5f;
        Triangle(surface, start + side, end + side, end - side, dark);
        Triangle(surface, start + side, end - side, start - side, dark);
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
