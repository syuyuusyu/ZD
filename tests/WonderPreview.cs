using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WonderPreview : Node
{
    public override async void _Ready()
    {
        try
        {
            var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            game.RulesPath = "user://wonder-preview.json";
            AddChild(game);
            game.SetPhysicsProcess(false);
            ((Button)game.FindChild("BuildingTrial", true, false)).EmitSignal(Button.SignalName.Pressed);
            game.GetNode<DeveloperPanel>("TrialTools").Hide();
            game._Input(new InputEventKey { Keycode = Key.F6, Pressed = true });
            var camera = game.GetNode<MapCamera>("Camera");
            var view = game.GetNode<BuildingView>("Buildings");
            camera.SetProcess(false);
            camera.MakeCurrent();
            var world = game.World;
            void Place(BuildingKind kind, int x, int y)
            {
                var site = new Vector2I(x, y);
                var result = world.CheckPlacement(1, kind, site);
                if (result != CommandResult.Success || view.SpriteFor(kind) == null)
                    throw new Exception($"{kind} preview failed at {site}: {result}");
                world.Enqueue(new BuildCommand(1, world.DeveloperSequence + 1, BuildAction.Place, kind, site));
                world.Step();
                if (!world.Buildings.Values.Any(b => b.Definition.Kind == kind && b.Complete))
                    throw new Exception($"{kind} not completed");
            }
            Place(BuildingKind.CrystalPalace, 50, 59);
            Place(BuildingKind.SolarAirship, 58, 50);
            Place(BuildingKind.AtlasConverter, 68, 42);
            Place(BuildingKind.ImmortalsAcademy, 61, 70);
            Place(BuildingKind.VictoryMemorial, 76, 55);
            world.Enqueue(new ProductionCommand(1, world.DeveloperSequence + 1, world.BaseId,
                ProductionAction.Queue, Product.Observer));
            world.Step();
            if (!world.Buildings[world.BaseId].HasObserver) throw new Exception("Observer missing");
            if (OS.GetCmdlineUserArgs().Contains("--capture"))
            {
                async Task Shot(string name, bool closeup = false)
                {
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                    await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                    using var frame = GetViewport().GetTexture().GetImage();
                    using var crop = closeup ? frame.GetRegion(new Rect2I(410, 78, 620, 566)) : null;
                    if ((crop ?? frame).SavePng($"res://.godot/wonders-{name}.png") != Error.Ok) throw new Exception(name);
                }
                void Press(Key key) => game._UnhandledInput(new InputEventKey { Keycode = key, Pressed = true });
                camera.Zoom = Vector2.One * 0.45f;
                camera.CenterOn(new Vector2(250, 1890));
                Press(Key.B);
                Press(Key.Key7);
                await Shot("all");
                Press(Key.B);
                camera.CenterOn(new Vector2(256, 1654));
                camera.Zoom = Vector2.One * 0.73f;
                await Shot("airship");
                for (int i = 0; i < 19; i++) world.Step();
                await Shot("swing");
                await Shot("still");
                game.SetProcess(false);
                if (OS.GetCmdlineUserArgs().Contains("--film"))
                {
                    for (int i = 0; i < 200; i++)
                    {
                        world.Step();
                        await Shot($"{i:D3}", true);
                    }
                }
                view.Preview(null, null, false, selectionBox: GetViewport().GetVisibleRect());
                view._Process(0.25);
                await Shot("fade");
                view.Preview(null, null, false);
                view._Process(0.25);
                game.SetProcess(true);
                Press(Key.F1);
                camera.Zoom = Vector2.One * 0.32f;
                camera.CenterOn(camera.Projection.ToWorld(new Vector2(65, 65)));
                await Shot("top");
            }
            GD.Print("ZD_WONDER_PREVIEW_OK");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
