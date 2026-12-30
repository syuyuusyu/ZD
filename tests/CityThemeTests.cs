using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class CityThemeTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override async void _Ready()
    {
        try
        {
            CheckPreview();
            await CheckBuildingTrial(false);
            await CheckBuildingTrial(true);
            GD.Print("ZD_CITY_THEME_OK trials=2");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr($"ZD_CITY_THEME_FAILED {error}");
            GetTree().Quit(1);
        }
    }

    private void CheckPreview()
    {
        var preview = new WastelandPreview();
        AddChild(preview);
        int seed = preview.Layout.Seed;
        preview._Input(new InputEventKey { Keycode = Key.R, Pressed = true });
        var layout = preview.Layout;
        Check(layout.Seed == unchecked(seed + 1), "R must advance the preview seed");
        var terrain = new Terrain[TestMap.Size, TestMap.Size];
        for (int x = 0; x < TestMap.Size; x++)
        for (int y = 0; y < TestMap.Size; y++)
            terrain[x, y] = layout[x, y];
        var camera = preview.GetChildren().OfType<MapCamera>().Single();
        camera.ToggleProjection();
        camera.Zoom = Vector2.One * 0.83f;
        camera.CenterOn(camera.Projection.ToWorld(new Vector2(73, 58)));
        preview._Input(new InputEventKey { Keycode = Key.G, Pressed = true });
        preview._Process(1.25);
        Vector2 position = camera.GlobalPosition;
        var wasteland = preview.GetChildren().OfType<TerrainLayer>().Single();
        var wastelandCells = DisplayServer.GetName() == "headless" ? null : Cells(wasteland);

        preview._Input(new InputEventKey { Keycode = Key.T, Pressed = true });
        var city = preview.GetChildren().OfType<TerrainLayer>().Single();
        Check(city.Name == "City" && ReferenceEquals(layout, preview.Layout), "T must only change the theme");
        Check(camera.Projection.Isometric == false && camera.Zoom == Vector2.One * 0.83f &&
            camera.GlobalPosition == position, "T changed the projection or camera");
        var cityMaterial = (ShaderMaterial)city.Material;
        Check(cityMaterial.GetShaderParameter("show_grid").AsBool() &&
            cityMaterial.GetShaderParameter("motion_time").AsSingle() == 1.25f,
            "T must retain grid visibility and animation time");
        Check(layout.ObstacleCount <= RandomMapGenerator.ObstacleLimit &&
            layout.ObstacleCount * 100 <= TestMap.Size * TestMap.Size * 30,
            "The shared obstacle budget exceeded 30 percent");
        for (int x = 0; x < TestMap.Size; x++)
        for (int y = 0; y < TestMap.Size; y++)
            Check(layout[x, y] == terrain[x, y], $"T changed logical terrain at {x},{y}");
        if (wastelandCells != null)
            Check(Cells(city).SequenceEqual(wastelandCells), "Theme switching changed the uploaded terrain mask");

        preview._Input(new InputEventKey { Keycode = Key.T, Pressed = true });
        var lastLights = preview.GetChildren().OfType<TerrainLayer>().Single();
        Check(lastLights.Name == "LastLights" && ReferenceEquals(layout, preview.Layout),
            "The second theme switch must keep the layout");
        var nightMaterial = (ShaderMaterial)lastLights.Material;
        Check(nightMaterial.GetShaderParameter("show_grid").AsBool() &&
            nightMaterial.GetShaderParameter("motion_time").AsSingle() == 1.25f,
            "Last Lights must retain grid visibility and animation time");
        Check(camera.Projection.Isometric == false && camera.Zoom == Vector2.One * 0.83f &&
            camera.GlobalPosition == position, "The last-lights theme changed the projection or camera");
        if (wastelandCells != null)
            Check(Cells(lastLights).SequenceEqual(wastelandCells),
                "The last-lights theme changed the uploaded terrain mask");
        preview._Input(new InputEventKey { Keycode = Key.T, Pressed = true });
        Check(preview.GetChildren().OfType<TerrainLayer>().Single().Name == "Wasteland",
            "The third theme switch must return to wasteland");
        preview._Input(new InputEventKey { Keycode = Key.T, Pressed = true });
        Check(preview.GetChildren().OfType<TerrainLayer>().Single().Name == "City",
            "The fourth theme switch must return to city");
        preview._Input(new InputEventKey { Keycode = Key.P, Pressed = true });
        Check(preview.GetChildren().OfType<TerrainLayer>().Single().Name == "City" && preview.Layout.Seed == seed,
            "P must return to the previous seed in the selected theme");
        preview.Free();
    }

    private static byte[] Cells(TerrainLayer layer)
    {
        var material = (ShaderMaterial)layer.Material;
        using var image = material.GetShaderParameter("cells").As<Texture2D>().GetImage();
        return image.GetData();
    }

    private async Task CheckBuildingTrial(bool economy)
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        game.RulesPath = $"user://city-theme-{Guid.NewGuid():N}.json";
        AddChild(game);
        string choice = economy ? "建筑测试地图" : "满资源试摆";
        var actions = game.FindChild("Actions", true, false);
        actions.GetChildren().OfType<Button>().Single(button => button.Text == choice)
            .EmitSignal(Button.SignalName.Pressed);
        var world = game.World;
        byte[] state = world.SaveDeveloperState();
        var terrain = game.GetNode<MeshInstance2D>("Terrain");
        game._Input(new InputEventKey { Keycode = Key.T, Pressed = true });
        Check(ReferenceEquals(world, game.World) && terrain.GetChildren().OfType<TerrainLayer>().Single().Name == "City",
            $"T changed world or failed to select city theme for {choice}");
        game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
        Check(ReferenceEquals(world, game.World) && terrain.GetChildren().OfType<TerrainLayer>().Single().Name == "City",
            $"F1 changed world or removed city theme for {choice}");
        game._Input(new InputEventKey { Keycode = Key.T, Pressed = true });
        Check(ReferenceEquals(world, game.World) &&
            terrain.GetChildren().OfType<TerrainLayer>().Single().Name == "LastLights",
            $"T failed to select the last-lights theme for {choice}");
        game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
        Check(terrain.GetChildren().OfType<TerrainLayer>().Single().Name == "LastLights",
            $"F1 removed the last-lights theme for {choice}");
        game._Input(new InputEventKey { Keycode = Key.T, Pressed = true });
        Check(ReferenceEquals(world, game.World) &&
            terrain.GetChildren().OfType<TerrainLayer>().Single().Name == "Wasteland",
            $"T failed to cycle back to wasteland for {choice}");
        Check(state.SequenceEqual(world.SaveDeveloperState()), "Theme or projection changed trial state");
        var shots = OS.GetCmdlineUserArgs().FirstOrDefault(s => s.StartsWith("--trial-shots="));
        if (shots != null)
        {
            game._Input(new InputEventKey { Keycode = Key.T, Pressed = true });
            if (OS.GetCmdlineUserArgs().Contains("--trial-theme=last-lights"))
                game._Input(new InputEventKey { Keycode = Key.T, Pressed = true });
            await CaptureTrial(game, economy, shots[14..]);
        }
        game.Free();
    }

    private async Task CaptureTrial(Main game, bool economy, string directory)
    {
        Check(DisplayServer.GetName() != "headless", "Trial screenshots require a graphics window");
        Directory.CreateDirectory(directory);
        var camera = game.GetNode<MapCamera>("Camera");
        camera.SetProcess(false);
        game._Input(new InputEventKey { Keycode = Key.P, Pressed = true });
        game.GetNode<CanvasLayer>("Overlay").Hide();
        var world = game.World;
        if (economy)
        {
            // Walk along the adjacent free row behind the 11x3 gallery.
            foreach (int x in new[] { 46, 48, 50, 52 })
            {
                var unit = world.Spawn(1, new Vector2(x + 0.5f, 28.5f));
                world.Enqueue(new MoveCommand(1, world.DeveloperSequence + 1, [unit.Id], new Vector2(x + 4.5f, 28.5f)));
            }
            for (int i = 0; i < 16; i++) game._Input(new InputEventKey { Keycode = Key.Period, Pressed = true });
            await Shot("patrol", new Vector2(51, 26), 1.45f);
            game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
            await Shot("topdown", new Vector2(51, 21), 0.72f);
        }
        else
        {
            game._Input(new InputEventKey { Keycode = Key.F6, Pressed = true });
            game._Input(new InputEventKey { Keycode = Key.F7, Pressed = true });
            game._Input(new InputEventKey { Keycode = Key.Period, Pressed = true });
            Check(world.Buildings.Count == BuildingTestMap.Sites.Count + 1, "City trial missed a building");
            await Shot("camp", new Vector2(64, 64), 0.45f);
            await Shot("north", new Vector2(64, 29), 0.78f);
            using var paused = GetViewport().GetTexture().GetImage();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var frozen = GetViewport().GetTexture().GetImage();
            Check(paused.GetData().SequenceEqual(frozen.GetData()), "Paused trial changed between frames");
            var layer = game.GetNode("Terrain").GetChildren().OfType<TerrainLayer>().Single();
            var water = (ShaderMaterial)layer.Material;
            var trees = (ShaderMaterial)layer.Details.Material;
            float time = world.Tick * 0.05f;
            Check(water.GetShaderParameter("motion_time").AsSingle() == time &&
                trees.GetShaderParameter("motion_time").AsSingle() == time, "Mismatched terrain clocks");
            water.SetShaderParameter("motion_time", 1.5f);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var ripples = GetViewport().GetTexture().GetImage();
            Check(!frozen.GetData().SequenceEqual(ripples.GetData()), "Water was static");
            trees.SetShaderParameter("motion_time", 1.5f);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var wind = GetViewport().GetTexture().GetImage();
            Check(!ripples.GetData().SequenceEqual(wind.GetData()), "Foliage was static");
            layer.SetTime(time);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var restored = GetViewport().GetTexture().GetImage();
            Check(frozen.GetData().SequenceEqual(restored.GetData()), "Resetting the clock must restore the frame");
        }

        async Task Shot(string name, Vector2 center, float zoom)
        {
            camera.Zoom = Vector2.One * zoom;
            camera.CenterOn(camera.Projection.ToWorld(center));
            camera.ForceUpdateScroll();
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Check(image.SavePng(Path.Combine(directory, name + ".png")) == Error.Ok, "Saving " + name);
        }
    }
}
