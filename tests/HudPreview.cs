using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class HudPreview : Node
{
    public override async void _Ready()
    {
        try
        {
            var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            game.RulesPath = "user://hud-preview.json";
            AddChild(game);
            bool rally = OS.GetCmdlineUserArgs().Contains("--rally");
            bool traps = OS.GetCmdlineUserArgs().Contains("--traps");
            bool repair = OS.GetCmdlineUserArgs().Contains("--repair");
            bool research = rally || traps || repair || OS.GetCmdlineUserArgs().Contains("--research");
            ((Button)game.FindChild(research ? "BuildingEconomy" : "BuildingTrial", true, false)).EmitSignal(Button.SignalName.Pressed);
            var camera = game.GetNode<MapCamera>("Camera");
            var world = game.World;
            if (research)
            {
                world.SetFreeBuild(true);
                world.SetInstantProduction(true);
                world.FillDeveloperStock();
                game.Orders.Place(BuildingKind.Workshop, new Vector2I(67, 68));
                game.Orders.Place(BuildingKind.Barracks, new Vector2I(72, 68));
                if (traps)
                {
                    game.Orders.Place(BuildingKind.Foundry, new(73, 62));
                    for (int x = 66; x < 72; x++)
                    {
                        game.Orders.Place(BuildingKind.WoodenTrap, new(x, 71));
                        game.Orders.Place(BuildingKind.IronTrap, new(x, 72));
                    }
                }
            }
            else game._Input(new InputEventKey { Keycode = Key.F7, Pressed = true });
            game._PhysicsProcess(0.05);
            if (!research) game._Input(new InputEventKey { Keycode = Key.F6, Pressed = true });
            game.GetNode<DeveloperPanel>("TrialTools").Hide();
            world.SetInstantProduction(false);
            camera.Zoom = Vector2.One * 0.82f;
            game.Orders.SelectMembers(world.Units.Values.Where(u => u.OwnerId == 1).Select(u => u.Id));
            game.Orders.StoreGroup(1);
            void Press(Key key) => game._UnhandledInput(new InputEventKey { Keycode = key, Pressed = true });
            void Select(BuildingKind kind)
            {
                var b = world.Buildings.Values.First(b => b.Definition.Kind == kind);
                var center = camera.Projection.ToWorld((Vector2)b.Origin + Vector2.One * b.Definition.Size / 2);
                camera.CenterOn(center + Vector2.Down * 75);
                game._UnhandledInput(new InputEventMouseButton { Position = game.GetCanvasTransform() * center,
                    ButtonIndex = MouseButton.Left, Pressed = true });
                game._UnhandledInput(new InputEventMouseButton { Position = game.GetCanvasTransform() * center,
                    ButtonIndex = MouseButton.Left, Pressed = false });
                if (!game.SelectedBuildings.Contains(b.Id)) throw new Exception($"Cannot select {kind}");
            }
            async Task Shot(string name)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage();
                string path = rally || traps || repair ? $"res://.godot/{name}.png" : $"res://docs/ui/game-{name}.png";
                if (image.SavePng(path) != Error.Ok) throw new Exception(name);
            }
            await ToSignal(GetTree().CreateTimer(1.1), SceneTreeTimer.SignalName.Timeout);
            if (repair)
            {
                var workshop = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Workshop);
                workshop.Health -= 150;
                world.Buildings[world.BaseId].Health -= 100;
                world.SetFreeBuild(false);
                Select(BuildingKind.Workshop);
                await Shot("repair-buttons");
                Click(1160, 108);
                game._PhysicsProcess(0.05);
                if (workshop.Health != workshop.Definition.MaxHealth || world.BaseHealth != 5000)
                    throw new Exception("Global repair missed a damaged building");
                await Shot("repair-complete");
                GD.Print("ZD_HUD_REPAIR_OK");
                GetTree().Quit();
                return;
            }
            if (traps)
            {
                if (world.Buildings.Values.Count(b => b.Definition.IsTrap && b.Complete) != 12)
                    throw new Exception("Trap preview failed to place both rows");
                Press(Key.Space);
                camera.Zoom = Vector2.One * 1.35f;
                Select(BuildingKind.Foundry);
                await Shot("traps-foundry");
                Select(BuildingKind.WoodenTrap);
                await Shot("traps-iso");
                Press(Key.F1);
                Select(BuildingKind.IronTrap);
                await Shot("traps-top");
                Press(Key.B);
                Press(Key.Key6);
                await Shot("traps-build");
                GD.Print("ZD_HUD_TRAPS_OK");
                GetTree().Quit();
                return;
            }
            if (rally)
            {
                Press(Key.Space);
                Select(BuildingKind.Barracks);
                var point = new Vector2(77.5f, 64.5f);
                game._UnhandledInput(new InputEventMouseButton
                {
                    Position = game.GetCanvasTransform() * camera.Projection.ToWorld(point),
                    ButtonIndex = MouseButton.Right, Pressed = true
                });
                await Shot("rally-iso");
                Press(Key.F1);
                Select(BuildingKind.Barracks);
                await Shot("rally-top");
                GD.Print("ZD_HUD_RALLY_OK");
                GetTree().Quit();
                return;
            }
            if (research)
            {
                Select(BuildingKind.Workshop);
                Press(Key.Q); Press(Key.W);
                for (int i = 0; i < 230; i++) game._PhysicsProcess(0.05);
                if (world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Workshop).Jobs.Count != 2)
                    throw new Exception("Missing research jobs");
                Press(Key.Space);
                await Shot("workshop");
                GD.Print("ZD_HUD_RESEARCH_OK");
                GetTree().Quit();
                return;
            }
            await Shot("squad");
            void Click(float x, float y) => game._UnhandledInput(new InputEventMouseButton
            {
                Position = HudTests.DeckPoint(GetViewport().GetVisibleRect().Size, x, y),
                ButtonIndex = MouseButton.Left, Pressed = true
            });
            Click(417, 34);
            if (game.Orders.Selected.Count != 1) throw new Exception("Roster filter missed the soldier");
            await Shot("soldier");
            Click(956, 182);
            if (game.Orders.Selected.Count != 5) throw new Exception("Roster filter did not restore selection");
            Select(BuildingKind.Barracks);
            Press(Key.Q); Press(Key.W); Press(Key.E);
            for (int i = 0; i < 82; i++) game._PhysicsProcess(0.05);
            await Shot("barracks");
            Select(BuildingKind.Workshop);
            Press(Key.Space);
            Press(Key.B); Press(Key.Key6);
            await Shot("defense");
            GD.Print("ZD_HUD_PREVIEW_OK");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
