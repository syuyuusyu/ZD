using Godot;
using System;
using System.Globalization;
using System.IO;
using System.Linq;

public partial class BuildingArtPreview : Node2D
{
    public override async void _Ready()
    {
        try
        {
            var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            game.RulesPath = "user://building-art-preview.json";
            game.DeveloperSavePath = ProjectSettings.GlobalizePath("user://building-art-preview.zds");
            AddChild(game);
            ((Button)game.FindChild("Developer", true, false)).EmitSignal(Button.SignalName.Pressed);
            game.GetNode<DeveloperPanel>("TrialTools").TogglePanel();
            var world = game.World;
            world.SetFreeBuild(true);
            world.SetInstantProduction(true);
            world.UnlockDeveloperTech();

            Place(world, BuildingKind.Barracks, new(60, 57));
            Place(world, BuildingKind.Mill, new(68, 53));
            Place(world, BuildingKind.AdvancedQuarry, new(74, 60));
            for (int x = 60; x <= 64; x += 2)
                Place(world, BuildingKind.Tent, new(x, 63));
            for (int x = 68; x <= 73; x++)
                Place(world, BuildingKind.Wall, new(x, 71));
            for (int y = 69; y <= 70; y++)
                Place(world, BuildingKind.Wall, new(73, y));

            world.SetFreeBuild(false);
            world.SetInstantProduction(false);
            var camera = game.GetNode<MapCamera>("Camera");
            string shot = null;
            foreach (string arg in OS.GetCmdlineUserArgs())
            {
                if (arg.StartsWith("--preview-scale=", StringComparison.Ordinal))
                    camera.Zoom = Vector2.One * float.Parse(arg["--preview-scale=".Length..], CultureInfo.InvariantCulture);
                if (arg.StartsWith("--preview-shot=", StringComparison.Ordinal))
                    shot = arg["--preview-shot=".Length..];
                if (arg == "--buildings-only")
                {
                    game.GetNode<CanvasLayer>("Overlay").Hide();
                    game.GetNode<DeveloperPanel>("TrialTools").Hide();
                    game.GetNode<UnitView>("Units").Hide();
                }
            }
            camera.CenterOn(camera.Projection.ToWorld(new Vector2(67, 61)));

            if (shot == null) return;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            Error result = image.SavePng(shot);
            if (result != Error.Ok) throw new IOException($"Saving {shot} failed with {result}.");
            GD.Print($"ZD_BUILDING_ART_PREVIEW_PNG {shot}");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError($"ZD_BUILDING_ART_PREVIEW_FAILED: {error}");
            GetTree().Quit(1);
        }
    }

    private static void Place(UnitWorld world, BuildingKind kind, Vector2I origin)
    {
        var check = world.CheckPlacement(1, kind, origin);
        if (check != CommandResult.Success)
            throw new InvalidOperationException($"Preview placement for {kind} at {origin}: {check}");
        world.Enqueue(new BuildCommand(1, world.Tick + 1, BuildAction.Place, kind, origin));
        world.Step();
        if (!world.Buildings.Values.Any(b => b.Origin == origin && b.Definition.Kind == kind && b.Complete))
            throw new InvalidOperationException($"Preview placement for {kind} at {origin} did not complete.");
    }
}
