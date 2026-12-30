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
            Check(Find<LineEdit>("MapSide").Text == "200", "Wrong default map size");
            Edit("MapSide", "301");
            Click("StartRandom");
            Check(game.World == null, "Oversized random map accepted");
            Edit("MapSide", "300");
            Edit("MapSeed", "2147483648");
            Click("StartRandom");
            Check(game.World == null, "Invalid map seed accepted");
            Edit("MapSeed", "731");
            var themes = Find<OptionButton>("MapTheme");
            var menu = game.GetChildren().OfType<UnitTuningMenu>().Single();
            Check(menu.SelectedTheme == MapTheme.Default, "Random maps must default to wasteland");
            Check(menu.SelectedDifficulty == HordeDifficulty.Maximum, "Maximum density should be the default");
            ((OptionButton)menu.FindChild("HordeDifficulty", true, false)).Select(1);
            themes.Select(1);
            Check(menu.SelectedTheme == MapTheme.City, "City option changed");
            themes.Select(2);
            var expectedRandomLayout = RandomMapGenerator.GenerateEconomy(731, 300);
            Click("StartRandom");
            Check(game.World.Difficulty == HordeDifficulty.Standard && game.GetNode<MapCamera>("Camera").Projection.Extent == 316 &&
                game.GetNodeOrNull<TerrainLayer>("Terrain/LastLights") != null,
                "Map settings or last-lights theme selection were ignored");
            var relay = new Vector2I(172, 157);
            Check(game.World.EconomyEnabled && game.World.Units.Values.Count(u => u.CanControl(1)) == 5 &&
                game.World.ZombieCount == expectedRandomLayout.WildZombies.Count(spawn => spawn.InStandard) +
                    expectedRandomLayout.DoomTown.Streets.Length &&
                game.World.IsPowered(relay) && !game.World.IsPowered(relay + Vector2I.Right) &&
                game.World.Units.Values.Single(u => u.Definition.Type == UnitType.Soldier).Health == 201,
                "Economy startup ignored the user's roster or starting army");
            for (int i = 0; i < EconomyRules.Period; i++) game.World.Step();
            Check(!game.World.Fog.IsVisible(relay) &&
                game.World.CheckPlacement(1, BuildingKind.Relay, relay) == CommandResult.Success &&
                !game.World.Fog.IsVisible(relay),
                "An unseen powered relay site should be legal without preview revealing it");
            game.Orders.Place(BuildingKind.Relay, relay);
            for (int i = 0; i < EconomyRules.Period; i++) game.World.Step();
            Check(game.World.Fog.IsVisible(relay) && game.World.IsPowered(relay + Vector2I.Right * 6) &&
                !game.World.IsPowered(relay + Vector2I.Right * 7),
                "The relay ignored the saved custom radius");
            game._UnhandledInput(new InputEventKey { Keycode = Key.T, ShiftPressed = true, Pressed = true });
            Check(game.World.EconomyEnabled, "The trial shortcut discarded the economy match");
            for (int i = 0; i < 100; i++) game.World.Spawn(1, new(0.5f + i % 20, 0.5f + i / 20));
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
            Check(batches == 2 && game.World.Units.Values.All(u => u.Holding == u.CanControl(1)),
                "Large selection lost units or affected the town's infected");
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);

            game = Open();
            string priorProfile = File.ReadAllText(path);
            Edit("MaxHealth", "0");
            Click("FormalGame");
            Check(game.World == null && Find<Control>("RandomSetup").Visible && Find<LineEdit>("MapSide").Text == "200",
                "Formal game did not open the default random setup");
            Click("RandomBack");
            Check(game.World == null && !Find<Control>("RandomSetup").Visible,
                "Returning from formal map setup did not restore the prior menu");
            Click("FormalGame");
            Check(Find<Control>("RandomSetup").Visible, "Formal game did not reopen random setup");
            Edit("MapSeed", "731");
            var formalLayout = RandomMapGenerator.GenerateEconomy(731, 200);
            Click("StartRandom");
            var formal = game.World;
            Check(formal != null && formal.Tick == 0 && formal.EconomyEnabled &&
                formal.Difficulty == HordeDifficulty.Maximum && formal.WaveCount == 10 && formal.Fog != null,
                "Formal game did not start a hundred-day survival match with fog");
            Check(formal.Rules == UnitRules.Default && File.ReadAllText(path) == priorProfile,
                "Formal game used or overwrote the test profile");
            var stock = formal.Economy(1);
            Check(stock.Gold == EconomyRules.Initial.Gold && stock.Wood == EconomyRules.Initial.Wood &&
                formal.Units.Values.Count(u => u.CanControl(1)) == 5 &&
                formal.Units.Values.Count(u => u.Definition.Type == UnitType.Ranger) == 4 &&
                formal.Units.Values.Single(u => u.Definition.Type == UnitType.Soldier).Health ==
                    UnitRules.Default.For(UnitType.Soldier).MaxHealth, "Wrong formal starting stock or defenders");
            Check(formal.ZombieCount == formalLayout.WildZombies.Length + formalLayout.DoomTown.Streets.Length +
                formalLayout.DoomTown.Outskirts.Length, "Formal game did not spawn the full map population");
            game._Input(new InputEventKey { Keycode = Key.F2, Pressed = true });
            Check(!formal.DeveloperEnabled && !formal.FreeBuild && !formal.InstantProduction &&
                !game.GetChildren().OfType<DeveloperPanel>().Any() &&
                !game.GetChildren().OfType<LanMenu>().Any(m => m.Opened), "Formal game exposed developer or LAN controls with F2");
            game._PhysicsProcess(0.05);
            Check(formal.Tick == 1, "Formal game did not start at normal speed");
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
            ((LineEdit)room.FindChild("LanPort", true, false)).Text = host.Port.ToString();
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
