using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class ExitMenuTests : Node
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    private async Task Capture(string name)
    {
        if (!OS.GetCmdlineUserArgs().Contains("--capture")) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Check(image.SavePng($"res://.godot/{name}.png") == Error.Ok, "Screenshot failed");
    }

    public override async void _Ready()
    {
        var tree = GetTree();
        try
        {
            // Keep the test runner alive while the match reloads into the real home scene.
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            game.RulesPath = ProjectSettings.GlobalizePath($"user://exit-test-{Guid.NewGuid():N}.json");
            tree.Root.AddChild(game);
            tree.CurrentScene = game;
            void Press(Key key) => GetViewport().PushInput(new InputEventKey { Keycode = key, Pressed = true }, true);
            void Click(Vector2 p)
            {
                foreach (bool down in new[] { true, false })
                    GetViewport().PushInput(new InputEventMouseButton
                    {
                        ButtonIndex = MouseButton.Left, Position = p, GlobalPosition = p, Pressed = down
                    }, true);
            }
            void ButtonClick(string name)
            {
                var button = (Button)game.FindChild(name, true, false);
                Check(button.IsVisibleInTree(), $"Missing {name}");
                Click(button.GetGlobalRect().GetCenter());
            }
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            ButtonClick("BuildingEconomy");
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            Press(Key.Space);
            int tick = game.World.Tick;
            var view = GetViewport().GetVisibleRect().Size;
            Click(new Vector2(view.X / 2, 0) + new Vector2(412, 40) * MapHud.ScaleFor(view));
            var exit = game.GetNode<ExitMenu>("ExitMenu");
            Check(exit.Visible, "Header click did not open the dialog");
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await Capture("exit-match");
            Press(Key.B);
            Press(Key.F2);
            Check(exit.Visible && !game.GetChildren().OfType<LanMenu>().Single().Opened, "Shortcut leaked through dialog");
            ButtonClick("ExitResume");
            game._PhysicsProcess(0.05);
            Check(!exit.Visible && game.World.Tick == tick, "Resume lost the prior pause");
            Press(Key.Escape);
            Check(exit.Visible, "Idle Escape did not reopen the dialog");
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            ButtonClick("ExitHome");
            Check(tree.CurrentScene == null, "Return to home did not unload the match");
            await ToSignal(tree, SceneTree.SignalName.SceneChanged);
            game = (Main)tree.CurrentScene;
            Check(game.World == null && game.Orders == null, "Old match leaked into home");
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await Capture("exit-home");
            Press(Key.Escape);
            exit = game.GetNode<ExitMenu>("ExitMenu");
            Check(exit.Visible && !((Button)exit.FindChild("ExitHome", true, false)).Visible,
                "Home should offer cancel and desktop only");
            Press(Key.Right);
            Check(GetViewport().GuiGetFocusOwner() == exit.FindChild("ExitResume", true, false),
                "Keyboard focus left the dialog");
            Press(Key.Escape);
            Check(!exit.Visible, "Escape did not dismiss the home dialog");
            ButtonClick("QuitGame");
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            await Capture("exit-desktop");
            ButtonClick("ExitDesktop");
            GD.Print("ZD_EXIT_MENU_DESKTOP_REQUESTED");
            await ToSignal(tree.CreateTimer(0.5), SceneTreeTimer.SignalName.Timeout);
            throw new Exception("Desktop button did not exit the game");
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_EXIT_MENU_FAILED: ", error);
            tree.Quit(1);
        }
    }
}
