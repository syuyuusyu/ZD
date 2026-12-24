using Godot;
using System;

public partial class MapTests : Node
{
    public override void _Ready()
    {
        try
        {
            TestTerrain();
            TestProjections();
            TestCamera();
            GD.Print("ZD_MAP_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_MAP_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    private static void TestTerrain()
    {
        var map = new TestMap();
        Check(TestMap.Size == 128, "Unexpected map size");
        Check(TestMap.Contains(Vector2I.Zero), "Origin outside map");
        Check(TestMap.Contains(new Vector2I(127, 127)), "Last cell outside map");
        Check(map[new Vector2I(64, 64)] == Terrain.Grass, "Central grass");
        Check(map[new Vector2I(54, 66)] == Terrain.Water, "Lake");
        Check(map[new Vector2I(73, 58)] == Terrain.Rock, "Rock");
        Check(map[new Vector2I(97, 95)] == Terrain.Grass, "Enclosed grass");
        foreach (int x in new[] { 0, 127 })
        foreach (int y in new[] { 0, 127 })
            Check(map[new Vector2I(x, y)] == Terrain.Grass, "Corner grass");
        for (int x = 18; x <= 43; x++)
        {
            Check(map[new Vector2I(x, 32)] == Terrain.Grass, $"Corridor at {x}");
            Check(map[new Vector2I(x, 31)] == Terrain.Rock, $"Upper wall at {x}");
            Check(map[new Vector2I(x, 33)] == Terrain.Rock, $"Lower wall at {x}");
        }
        for (int x = 90; x <= 104; x++)
        for (int y = 88; y <= 102; y++)
            if (x < 92 || x > 102 || y < 90 || y > 100)
                Check(map[new Vector2I(x, y)] == Terrain.Rock, $"Enclosure at {x}, {y}");
        foreach (var cell in new[] { new Vector2I(-1, 0), new Vector2I(0, -1),
                     new Vector2I(128, 0), new Vector2I(0, 128) })
        {
            Check(!TestMap.Contains(cell), $"Outside cell accepted: {cell}");
            Check(!map.IsWalkable(cell), $"Outside cell walkable: {cell}");
        }

        var counts = new int[3];
        for (int y = 0; y < TestMap.Size; y++)
        for (int x = 0; x < TestMap.Size; x++)
        {
            var cell = new Vector2I(x, y);
            var terrain = map[cell];
            Check(Enum.IsDefined(typeof(Terrain), terrain), $"Invalid terrain at {cell}");
            counts[(int)terrain]++;
            Check(map.IsWalkable(cell) == (terrain == Terrain.Grass), $"Walkability at {cell}");
        }
        Check(counts[0] > 0 && counts[1] > 0 && counts[2] > 0, "Missing terrain type");
    }

    private static void TestProjections()
    {
        foreach (bool iso in new[] { false, true })
        {
            var projection = new MapProjection(iso);
            Check(projection.Isometric == iso, "Projection mode");
            var expected = iso ? new Vector2(32, 48) : new Vector2(80, 40);
            Check(projection.ToWorld(new Vector2(2, 1)).IsEqualApprox(expected), "Projection basis");
            for (int y = 0; y < TestMap.Size; y++)
            for (int x = 0; x < TestMap.Size; x++)
            {
                var cell = new Vector2I(x, y);
                var logical = new Vector2(x + 0.5f, y + 0.5f);
                var world = projection.ToWorld(logical);
                Check(projection.ToLogical(world).DistanceTo(logical) < 0.001f, $"Round trip at {cell}, iso={iso}");
                Check(projection.Pick(world) == cell, $"Pick at {cell}, iso={iso}");
            }
            var continuous = new Vector2(37.125f, 92.875f);
            Check(projection.ToLogical(projection.ToWorld(continuous)).DistanceTo(continuous) < 0.001f,
                "Continuous round trip");
            foreach (var outside in new[] { new Vector2(-0.1f, 0.5f), new Vector2(0.5f, -0.1f),
                         new Vector2(128, 0.5f), new Vector2(0.5f, 128) })
                Check(projection.Pick(projection.ToWorld(outside)) == null, $"Outside pick: {outside}");
        }
    }

    private void TestCamera()
    {
        var viewport = GetViewport();
        foreach (bool iso in new[] { true, false })
        {
            var camera = new MapCamera();
            AddChild(camera);
            camera.MakeCurrent();
            camera.ForceUpdateScroll();
            Check(camera.Projection.Isometric, "Initial projection");
            Check(camera.Zoom.IsEqualApprox(Vector2.One), "Initial zoom");
            Check(camera.Projection.ToLogical(camera.GetScreenCenterPosition()).DistanceTo(new Vector2(64, 64)) < 0.1f,
                "Initial center");
            if (!iso)
                camera.ToggleProjection();
            camera.PanBy(new Vector2(120, 80));
            camera.ZoomAt(viewport.GetVisibleRect().Size * 0.5f, 1.25f);
            camera.ForceUpdateScroll();
            var projection = camera.Projection;
            Check(projection.Isometric == iso, "Camera projection mode");
            var screenCenter = viewport.GetVisibleRect().Size * 0.5f;
            var centerWorld = viewport.CanvasTransform.AffineInverse() * screenCenter;
            Check(centerWorld.DistanceTo(camera.GetScreenCenterPosition()) < 1.5f, "Canvas center");
            Check(projection.Pick(centerWorld) != null, "Center pick");
            var anchor = viewport.GetVisibleRect().Size * 0.5f + new Vector2(70, 35);
            var before = viewport.CanvasTransform.AffineInverse() * anchor;
            camera.ZoomAt(anchor, 1.2f);
            camera.ForceUpdateScroll();
            var after = viewport.CanvasTransform.AffineInverse() * anchor;
            Check(before.DistanceTo(after) < 1.5f, $"Zoom anchor moved: {before} -> {after}");

            foreach (float targetZoom in new[] { 0.1f, 1f, 4f })
            {
                camera.ZoomAt(screenCenter, targetZoom / camera.Zoom.X);
                Check(Mathf.IsEqualApprox(camera.Zoom.X, Mathf.Clamp(targetZoom, 0.45f, 2.5f)), "Zoom limits");
                foreach (var cell in new[] { new Vector2I(0, 0), new Vector2I(127, 0),
                             new Vector2I(0, 127), new Vector2I(127, 127), new Vector2I(64, 64) })
                {
                    var logical = (Vector2)cell + Vector2.One / 2;
                    var world = projection.ToWorld(logical);
                    var delta = world - camera.GlobalPosition;
                    // Deliberately overshoot the corners to exercise both axes of the clamp.
                    camera.PanBy(delta * camera.Zoom * (cell.X == 64 ? 1 : 3));
                    var canvas = viewport.CanvasTransform;
                    var screen = canvas * world;
                    Check(viewport.GetVisibleRect().HasPoint(screen), $"Cannot see {cell} at {camera.Zoom}");
                    Check(projection.Pick(canvas.AffineInverse() * screen) == cell, $"Canvas pick at {cell}");
                    Check(projection.Pick(camera.GetScreenCenterPosition()) != null, "Camera outside map");
                    if (cell.X == 64) continue;
                    var outside = logical + (logical - Vector2.One * 64).Sign();
                    var offMap = canvas * projection.ToWorld(outside);
                    Check(projection.Pick(canvas.AffineInverse() * offMap) == null, $"Outside {cell}");
                }
            }
            camera.Free();
        }
    }
}
