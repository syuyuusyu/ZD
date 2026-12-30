using Godot;

public readonly struct MapProjection(bool isometric, int extent = TestMap.Size)
{
    internal int Extent { get; } = extent;
    public bool Isometric { get; } = isometric;

    public Vector2 ToWorld(Vector2 logical)
    {
        if (Isometric)
            return new Vector2((logical.X - logical.Y) * 32f, (logical.X + logical.Y) * 16f);

        return logical * 40f;
    }

    public Vector2 ToLogical(Vector2 world)
    {
        if (Isometric)
            return new Vector2(world.X / 64f + world.Y / 32f, world.Y / 32f - world.X / 64f);

        return world / 40f;
    }

    public Vector2I? Pick(Vector2 world)
    {
        Vector2 logical = ToLogical(world);
        if (logical.X >= 0f && logical.X < Extent && logical.Y >= 0f && logical.Y < Extent)
            return new Vector2I(Mathf.FloorToInt(logical.X), Mathf.FloorToInt(logical.Y));

        return null;
    }
}
