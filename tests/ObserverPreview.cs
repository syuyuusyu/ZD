using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class ObserverPreview : Node
{
    public override async void _Ready()
    {
        try
        {
            var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            game.RulesPath = "user://observer-preview.json";
            AddChild(game);
            game.SetPhysicsProcess(false);
            ((Button)game.FindChild("BuildingTrial", true, false)).EmitSignal(Button.SignalName.Pressed);
            game.GetNode<DeveloperPanel>("TrialTools").Hide();
            game._Input(new InputEventKey { Keycode = Key.F6, Pressed = true });
            var world = game.World;
            var hq = world.Buildings[world.BaseId];
            var camera = game.GetNode<MapCamera>("Camera");
            var size = GetViewport().GetVisibleRect().Size;
            camera.MakeCurrent();
            camera.SetProcess(false);
            camera.Zoom = Vector2.One * 1.29f;
            var center = camera.Projection.ToWorld(hq.Center);
            camera.CenterOn(center + Vector2.Up * 32);
            void Click(Vector2 at)
            {
                game._UnhandledInput(new InputEventMouseButton
                    { Position = at, ButtonIndex = MouseButton.Left, Pressed = true });
                game._UnhandledInput(new InputEventMouseButton
                    { Position = at, ButtonIndex = MouseButton.Left, Pressed = false });
            }
            void Press(Key key) => game._UnhandledInput(new InputEventKey { Keycode = key, Pressed = true });
            void Step() => game._PhysicsProcess(0.05);
            bool capture = OS.GetCmdlineUserArgs().Contains("--capture");
            async Task Shot(string name)
            {
                if (!capture) return;
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var frame = GetViewport().GetTexture().GetImage();
                if (frame.SavePng($"res://.godot/observer-{name}.png") != Error.Ok) throw new Exception(name);
            }

            world.SetInstantProduction(false);
            Click(game.GetCanvasTransform() * center);
            if (!game.SelectedBuildings.Contains(hq.Id)) throw new Exception("Cannot select headquarters");
            await Shot("ready");
            Click(HudTests.Cell(size, 0));
            Step();
            if (!hq.Jobs.Contains(Product.Observer)) throw new Exception("Observer click missed");
            Press(Key.Space);
            int tick = world.Tick;
            Step();
            if (world.Tick != tick) throw new Exception("Pause advanced installation");
            Press(Key.Space);
            Click(HudTests.DeckPoint(size, 980, 42));
            Step();
            if (hq.Jobs.Count != 0) throw new Exception("Observer cancel missed");
            Press(Key.Q);
            for (int i = 0; i < 900; i++) Step();
            if (hq.WorkTicks != 900) throw new Exception("Observer hotkey or work progress failed");
            await Shot("install");
            world.SetInstantProduction(true);
            Step();
            if (!hq.HasObserver || hq.Health != 7500) throw new Exception("Observer completion failed");
            var hud = game.GetNode<MapHud>("Overlay/Hud");
            if (hud.ProductionKey(0, out _) != null) throw new Exception("Completed Observer action still available");
            if (capture)
            {
                for (int i = 0; i < BuildingView.RadarPeriod; i++)
                {
                    await Shot($"{i:D3}");
                    Step();
                }
                Press(Key.Space);
                await Shot("pause");
                Step();
                await Shot("still");
                Press(Key.Space);
                Press(Key.F1);
                if (camera.Projection.Isometric) throw new Exception("Top-down projection failed");
                camera.CenterOn(camera.Projection.ToWorld(hq.Center) + Vector2.Down * 38);
                await Shot("top");
                for (int i = 0; i < BuildingView.RadarPeriod / 4; i++) Step();
                await Shot("turn");
            }
            GD.Print("ZD_OBSERVER_HUD_OK");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
