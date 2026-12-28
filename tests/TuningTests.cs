using Godot;
using System;
using System.IO;
using System.Linq;

public partial class TuningTests : Node
{
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }

    public override async void _Ready()
    {
        string path = ProjectSettings.GlobalizePath($"user://tuning-test-{Guid.NewGuid():N}.json");
        try
        {
            Main Open()
            {
                var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
                game.RulesPath = path;
                AddChild(game);
                Check(game.World == null && game.Orders == null, "Setup created an active world");
                return game;
            }
            var game = Open();
            T Find<T>(string name) where T : Node => (T)game.FindChild(name, true, false);
            void Click(string name) => Find<Button>(name).EmitSignal(Button.SignalName.Pressed);
            void Edit(string name, string value)
            {
                var field = Find<LineEdit>(name);
                field.Text = value;
                field.EmitSignal(LineEdit.SignalName.TextChanged, value);
            }

            Edit("MaxHealth", "");
            Click("Start");
            Check(game.World == null && !File.Exists(path), "Empty input started a match");
            Edit("MaxHealth", "3.1");
            Click("Save");
            Check(!File.Exists(path), "Fractional health was saved");
            Edit("MaxHealth", "321");
            Click("Spitter");
            Edit("Radius", "1.25");
            Click("Giant");
            Edit("ArcDegrees", "95");
            Edit("Radius", "4.25");
            Click("Behemoth");
            Edit("Radius", "2.75");
            Click("PowerGrid");
            Edit("HeadquartersRadius", "0");
            Click("Economy");
            Check(game.World == null, "Invalid power radius allowed startup");
            Edit("HeadquartersRadius", "16");
            Edit("RelayRadius", "9.5");
            Click("Save");
            Check(!File.Exists(path), "Fractional radius persisted");
            Edit("RelayRadius", "9");
            Click("Soldier");
            Check(Find<LineEdit>("MaxHealth").Text == "321", "Switching lost the draft");
            Click("Save");
            var saved = UnitRuleFile.Load(path, out string warning);
            Check(warning.Length == 0 && saved.For(UnitType.Soldier).MaxHealth == 321 &&
                saved.PowerGrid == new PowerGridRules(16, 9) &&
                saved.For(UnitType.Spitter).Weapon.Radius == 1.25f &&
                saved.For(UnitType.Giant).Weapon is { Radius: 4.25f, ArcDegrees: 95 } &&
                saved.For(UnitType.Behemoth).Weapon is { Radius: 2.75f, ArcDegrees: 120 },
                "Save mixed up per-unit weapon fields");
            Click("Reset");
            Check(Find<LineEdit>("MaxHealth").Text == "120", "Reset did not restore the baseline");
            Click("PowerGrid");
            Check(Find<LineEdit>("RelayRadius").Text == "8", "Reset did not restore the grid");
            Click("UndoDraft");
            Check(Find<LineEdit>("HeadquartersRadius").Text == "16", "Undo lost grid changes");
            Click("Soldier");
            Check(Find<LineEdit>("MaxHealth").Text == "321", "Undo did not restore saved values");
            Click("Lan");
            Check(game.World == null && game.GetChildren().OfType<LanMenu>().Single().Opened,
                "LAN menu started an unrelated match");
            game._Input(new InputEventKey { Keycode = Key.Escape, Pressed = true });
            Check(game.GetChildren().OfType<UnitTuningMenu>().Single().Visible, "Cancel did not reopen setup");
            Edit("Damage", "77");
            Click("Start");
            var w = game.World;
            Check(w.Tick == 0 && w.Units.Values.First(u => u.Definition.Type == UnitType.Soldier).Health == 321 &&
                w.Rules.For(UnitType.Soldier).Weapon.Damage == 77, "Startup rules were not applied");
            Check(UnitRuleFile.Load(path, out _).For(UnitType.Soldier).Weapon.Damage == 77, "Startup lost draft");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check(!game.GetChildren().OfType<UnitTuningMenu>().Any(), "Live editor retained after initialization");
            UnitRuleFile.Save(path, UnitRules.Default);
            w.Step();
            Check(w.Rules.PowerGrid == new PowerGridRules(16, 9) && w.Spawn(1, new(8, 8)).Health == 321 && w.Rules.For(UnitType.Soldier).Weapon.Damage == 77,
                "External edits changed live spawns");
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            File.WriteAllText(path, "{bad");
            game = Open();
            Check(Find<Label>("Status").Text.Contains("失败"), "No warning on corrupt configuration");
            Edit("MaxHealth", "201");
            Click("Heavy");
            Check(game.World == null && File.ReadAllText(path) == "{bad", "Auto-save overwrote corrupt file");
            Click("Save");
            Click("Heavy");
            Check(game.World.Units.Values.Any(u => u.Definition.Type == UnitType.Mech) &&
                game.World.Rules.For(UnitType.Soldier).MaxHealth == 201, "Heavy trial ignored repaired settings");
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            game = Open();
            Check(Find<LineEdit>("MaxHealth").Text == "201", "Next startup did not load the saved profile");
            Click("PowerGrid");
            Edit("HeadquartersRadius", "15");
            Edit("RelayRadius", "6");
            Click("Economy");
            Check(game.World.EconomyEnabled && game.World.Units.Count == 5 &&
                game.World.IsPowered(new(84, 61)) && !game.World.IsPowered(new(85, 61)) &&
                game.World.Units.Values.Single(u => u.Definition.Type == UnitType.Soldier).Health == 201,
                "Economy startup ignored the user's roster or starting army");
            for (int i = 0; i < EconomyRules.Period; i++) game.World.Step();
            game.Orders.Place(BuildingKind.Relay, new(84, 61));
            for (int i = 0; i < EconomyRules.Period; i++) game.World.Step();
            Check(game.World.IsPowered(new(90, 61)) && !game.World.IsPowered(new(91, 61)),
                "The relay ignored the saved custom radius");
            game._UnhandledInput(new InputEventKey { Keycode = Key.T, ShiftPressed = true, Pressed = true });
            Check(game.World.EconomyEnabled, "The trial shortcut discarded the economy match");
            for (int i = 0; i < 100; i++) game.World.Spawn(1, new(90.5f + i % 10, 50.5f + i / 10));
            game.Orders.Handle(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = new(-20000, -20000), Pressed = true });
            game.Orders.Handle(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Position = new(20000, 20000) });
            int batches = 0;
            game.World.Resolved += (command, result) =>
            {
                if (command is not HoldCommand hold) return;
                Check(result == CommandResult.Success && hold.UnitIds.Length <= 100, "Invalid group packet");
                batches++;
            };
            game.Orders.Hold();
            game.World.Step();
            Check(batches == 2 && game.World.Units.Values.All(u => u.Holding), "Large selection lost units");
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            game = Open();
            Edit("MaxHealth", "225");
            Click("PowerGrid");
            Edit("HeadquartersRadius", "13");
            Edit("RelayRadius", "7");
            Check(game.World == null && game.Orders == null, "Editing the camp setup started a match");
            Click("BuildingEconomy");
            Check(game.World.Tick == 0 && game.World.Rules.PowerGrid == new PowerGridRules(13, 7) &&
                game.World.Units.Values.Single(u => u.Definition.Type == UnitType.Soldier).Health == 225,
                "Camp startup ignored the edited roster or power grid");
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            game = Open();
            using var host = LanSession.Host(0, UnitRules.Default.WithPowerGrid(new(15, 11)), economy: true);
            Click("Lan");
            var room = game.GetChildren().OfType<LanMenu>().Single();
            room.FindChildren("*", "LineEdit", true, false).OfType<LineEdit>().Last().Text = host.Port.ToString();
            room.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text.Contains("加入"))
                .EmitSignal(Button.SignalName.Pressed);
            for (int i = 0; game.World == null && i < 120; i++)
            {
                host.Pump();
                game._PhysicsProcess(0.05);
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }
            Check(game.World?.Rules.For(UnitType.Soldier).MaxHealth == 120 && game.World.EconomyEnabled &&
                game.World.Rules.PowerGrid == new PowerGridRules(15, 11) &&
                UnitRuleFile.Load(path, out _).PowerGrid == new PowerGridRules(13, 7) &&
                UnitRuleFile.Load(path, out _).For(UnitType.Soldier).MaxHealth == 225 &&
                !game.GetChildren().OfType<UnitTuningMenu>().Any(), "Host rules replaced local profile or editor remained live");
            game.QueueFree();
            GD.Print("ZD_TUNING_OK");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr("ZD_TUNING_FAILED ", e);
            GetTree().Quit(1);
        }
        finally { File.Delete(path); }
    }
}
