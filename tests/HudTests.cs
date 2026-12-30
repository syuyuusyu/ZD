using Godot;
using System;
using System.IO;
using System.Linq;
using System.Reflection;

public partial class HudTests : Node
{
    public override void _Ready()
    {
        string rulesPath = ProjectSettings.GlobalizePath($"user://hud-tests-{Guid.NewGuid():N}.json");
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        try
        {
            game.RulesPath = rulesPath;
            AddChild(game);
            ((Button)game.FindChild("Economy", true, false)).EmitSignal(Button.SignalName.Pressed);
            ((Button)game.FindChild("StartRandom", true, false)).EmitSignal(Button.SignalName.Pressed);
            Check(game.GetNode<MapCamera>("Camera").Projection.Extent == 216, "Default economy map size");
            Check(game.World.EconomyEnabled && game.World.Tick == 0, "Economy match did not start");
            TestCursors(game);
            TestResourceUsage(game.World.Economy(1));
            TestPauseAndBuildMenu(game);
            TestDayAndIncome(game);
            RemoveChild(game);
            game.Free();
            game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            game.RulesPath = rulesPath;
            AddChild(game);
            ((Button)game.FindChild("BuildingEconomy", true, false)).EmitSignal(Button.SignalName.Pressed);
            TestFacilities(game);
            GD.Print("ZD_HUD_OK");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_HUD_FAILED: ", error);
            GetTree().Quit(1);
        }
        finally
        {
            game.QueueFree();
            if (File.Exists(rulesPath)) File.Delete(rulesPath);
        }
    }

    private static void TestResourceUsage(EconomyStatus account)
    {
        Check(account.WorkersUsed == 5 && account.FoodUsed == 1 && account.EnergyUsed == 0,
            $"Starting resource usage was wrong: workers {account.WorkersUsed}, food {account.FoodUsed}, energy {account.EnergyUsed}");
    }

    private static void TestCursors(Main game)
    {
        var hud = game.GetNode<MapHud>("Overlay/Hud");
        var world = game.World;
        var hq = world.Buildings[world.BaseId];
        var atlas = GD.Load<Texture2D>("res://assets/hud/cursors.svg");
        Check(atlas.GetSize() == new Vector2(40 * Enum.GetValues<MapHud.CursorIcon>().Length, 40),
            "Missing cursor artwork");
        hud.UpdateBuild(0, null, CommandResult.Outside, hq);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Building &&
            hud.CursorFor(true, true) == MapHud.CursorIcon.Select, "Drag should override building hover");
        hud.UpdateCommands(CommandMode.ForceMove, world, game.Orders);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Move, "Move cursor");
        hud.UpdateCommands(CommandMode.AttackMove, world, game.Orders);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Attack &&
            hud.CursorFor(false, false) == MapHud.CursorIcon.Select, "Attack cursor should stop at the HUD");
        hud.UpdateCommands(CommandMode.Build, world, game.Orders);
        hud.UpdateBuild(0, BuildingDefinition.Wall, CommandResult.Occupied, hq);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Blocked, "Blocked building cursor");
        hud.UpdateBuild(0, BuildingDefinition.Wall, CommandResult.Success, null);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Place, "Valid building cursor");
        game._Process(0);
        Check(hud.CursorFor(true, false) == MapHud.CursorIcon.Select, "Normal cursor not restored");
    }

    private static void TestPauseAndBuildMenu(Main game)
    {
        void Key(Key key)
        {
            game._UnhandledInput(new InputEventKey { Keycode = key, Pressed = true });
            game._UnhandledInput(new InputEventKey { Keycode = key, Pressed = false });
        }

        var hud = game.GetNode<MapHud>("Overlay/Hud");
        int beforePause = game.World.Tick;
        Key(Godot.Key.Space);
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforePause, "Space did not pause simulation time");

        Key(Godot.Key.B);
        Check(Mode(game) == CommandMode.Build, "B did not open the build menu while paused");
        Key(Godot.Key.Key5);
        Check(hud.BuildPage == 5, "Build category 5 did not open");
        Key(Godot.Key.Key1);
        var tool = Field<BuildingDefinition>(game, "_tool");
        Check(tool?.Kind == BuildingKind.Barracks, "Build category 5, item 1 did not choose a barracks");
        Check(game.World.Tick == beforePause, "Building menu advanced simulation while paused");

        Key(Godot.Key.Escape);
        Check(Mode(game) == CommandMode.Build && hud.BuildPage == 5 &&
            Field<BuildingDefinition>(game, "_tool") == null,
            "First Escape did not clear the selected building while paused");
        Key(Godot.Key.Escape);
        Check(Mode(game) == CommandMode.Build && hud.BuildPage == 0,
            "Second Escape did not return to build categories while paused");
        Key(Godot.Key.Escape);
        Check(Mode(game) == CommandMode.Normal, "Third Escape did not close the build menu");
        Check(game.World.Tick == beforePause, "Returning through the build menu advanced simulation");

        Key(Godot.Key.Space);
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforePause + 1, "Space did not resume simulation time");

        int beforeButton = game.World.Tick;
        var view = hud.GetViewportRect().Size;
        var pausePoint = new Vector2(view.X / 2 - 218 * MapHud.ScaleFor(view), 40 * MapHud.ScaleFor(view));
        Check(!hud.InCommandBar(new Vector2(10, 10)), "Top-left should be clear");
        Check(hud.BarSlot(pausePoint, CommandMode.Normal) == 106, "Missing pause button");
        Click(game, pausePoint);
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforeButton, "Top-center pause button did not pause simulation time");
        Click(game, pausePoint);
        game._PhysicsProcess(0.05);
        Check(game.World.Tick == beforeButton + 1, "Top-center pause button did not resume simulation time");
    }

    private static void TestDayAndIncome(Main game)
    {
        var world = game.World;
        var initial = world.Economy(1);
        Check(initial.GoldRate > 0, "Expected positive starting income");
        for (int payment = 1; payment <= 3; payment++)
        {
            int tick = payment * 30 * UnitWorld.TicksPerSecond;
            for (int i = world.Tick; i < tick - 1; i++) game._PhysicsProcess(0.05);
            Check(MapHud.DisplayedDay(world.Tick) == 1 &&
                world.Economy(1).Gold == initial.Gold + (payment - 1) * initial.GoldRate,
                $"Early day change or gold payment before tick {tick}");
            game._PhysicsProcess(0.05);
            Check(world.Tick == tick && MapHud.DisplayedDay(tick) == (payment == 3 ? 2 : 1) &&
                world.Economy(1).Gold == initial.Gold + payment * initial.GoldRate,
                $"Wrong day or gold payment at tick {tick}");
        }
    }

    private static void TestFacilities(Main game)
    {
        var world = game.World;
        world.SetFreeBuild(true);
        world.FillDeveloperStock();
        var camera = game.GetNode<MapCamera>("Camera");
        camera.MakeCurrent();
        var size = game.GetViewportRect().Size;
        var hud = game.GetNode<MapHud>("Overlay/Hud");
        void Press(Key key, bool shift = false) => game._UnhandledInput(
            new InputEventKey { Keycode = key, Pressed = true, ShiftPressed = shift });
        void Select(Building b)
        {
            var center = camera.Projection.ToWorld((Vector2)b.Origin + Vector2.One * b.Definition.Size / 2);
            camera.CenterOn(center);
            Click(game, game.GetCanvasTransform() * center);
            Check(game.SelectedBuildings.SetEquals([b.Id]), "Building click failed");
        }

        var origin = new Vector2I(67, 68);
        game.Orders.Place(BuildingKind.Workshop, origin);
        game._PhysicsProcess(0.05);
        var workshop = world.Buildings.Values.Single(b => b.Origin == origin);
        Select(workshop);
        Press(Key.Space, true);
        game._PhysicsProcess(0.05);
        Check(workshop.Paused && world.Tick == 2, "Shift+Space must pause just the worksite");
        Click(game, Cell(size, 0));
        world.SetInstantProduction(true);
        game._PhysicsProcess(0.05);
        Check(workshop.Complete, "Site resume click failed");
        game.Orders.Place(BuildingKind.Barracks, new Vector2I(72, 68));
        game._PhysicsProcess(0.05);
        world.SetInstantProduction(false);
        var barracks = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Barracks);
        Click(game, Cell(size, 0));
        Press(Key.W);
        game._PhysicsProcess(0.05);
        Check(workshop.Jobs.SequenceEqual([Product.Farms, Product.Snipers]), "Workshop click and hotkey");
        Click(game, DeckPoint(size, 980, 42));
        game._PhysicsProcess(0.05);
        Check(workshop.Jobs.SequenceEqual([Product.Farms]), "Cancel removed the wrong job");
        workshop.Health -= 10;
        Check(hud.ProductionKey(3, out var fourth) == ProductionAction.Queue && hud.RepairKey == Key.Y,
            "A damaged workshop must keep R for research and show Y for repair");
        Press(Key.R);
        game._PhysicsProcess(0.05);
        Check(workshop.Jobs.SequenceEqual([Product.Farms, fourth]) && hud.ShowRepair,
            "R should queue research without repairing the workshop");
        Press(Key.Y);
        game._PhysicsProcess(0.05);
        Check(workshop.Health == workshop.Definition.MaxHealth && workshop.Jobs.SequenceEqual([Product.Farms, fourth]),
            "Y should repair the workshop without changing its queue");
        Press(Key.F1);
        camera.CenterOn(camera.Projection.ToWorld((barracks.Center + workshop.Center) / 2));
        Vector2 Screen(Building site) => game.GetCanvasTransform() * camera.Projection.ToWorld(site.Center);
        game._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true,
            Position = Screen(barracks) + Vector2.One * 5 });
        game._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = false,
            Position = Screen(workshop) - Vector2.One * 5 });
        Check(game.SelectedBuildings.SetEquals([barracks.Id, workshop.Id]) &&
            hud.ProductionKey(0, out var trainingProduct) == ProductionAction.Queue && trainingProduct == Product.Ranger,
            "Reverse drag from barracks should select both facilities and show training");
        Press(Key.Tab);
        Check(game.ActiveBuildingKind == BuildingKind.Workshop &&
            hud.ProductionKey(0, out var researchProduct) == ProductionAction.Queue && researchProduct == Product.Farms,
            "Tab should immediately switch the command deck to research");
        Press(Key.Tab);
        Check(game.ActiveBuildingKind == BuildingKind.Barracks && game.SelectedBuildings.SetEquals([barracks.Id, workshop.Id]),
            "Tab did not cycle back to barracks with the full selection");
        Click(game, Cell(size, 0));
        Press(Key.Q);
        game._PhysicsProcess(0.05);
        Check(barracks.Jobs.SequenceEqual([Product.Ranger, Product.Ranger]), "Repeated training did not queue");
        int training = barracks.WorkTicks, research = workshop.WorkTicks;
        Press(Key.Space);
        Click(game, DeckPoint(size, 1160, 48));
        Click(game, Cell(size, 5));
        Check(hud.BuildPage == 6 && hud.BuildChoice(7) == 0 &&
            hud.BuildChoice(10) == 45 && hud.BuildChoice(11) == 46,
            "Defense category or lookout/radar slots");
        Click(game, DeckPoint(size, 1160, 108));
        Check(hud.BuildPage == 0, "Global back did not return to categories");
        Click(game, Cell(size, 6));
        Check(hud.BuildPage == 7 && hud.BuildChoice(0) == 40 && hud.BuildChoice(4) == 44,
            "Category 7 did not expose the five wonder build slots");
        Click(game, Cell(size, 0));
        Check(Field<BuildingDefinition>(game, "_tool")?.Kind == BuildingKind.CrystalPalace,
            "First wonder build hotkey did not select the Crystal Palace");
        Press(Key.Escape);
        Press(Key.Escape);
        Check(hud.BuildPage == 0 && Field<BuildingDefinition>(game, "_tool") == null,
            "Leaving the wonder menu did not clear the preview and return to categories");
        Press(Key.B);
        game._PhysicsProcess(0.05);
        Check(game.SelectedBuildings.Contains(barracks.Id) && training == barracks.WorkTicks &&
            research == workshop.WorkTicks, "Paused navigation lost selection or advanced queues");
        Press(Key.Space);
        game._PhysicsProcess(0.05);
        Check(barracks.WorkTicks == training + 1 && workshop.WorkTicks == research + 1, "Queues failed to resume");
        world.RemoveBuilding(barracks);
        game._PhysicsProcess(0.05);
        Check(game.ActiveBuildingKind == BuildingKind.Workshop && game.SelectedBuildings.SetEquals([workshop.Id]) &&
            hud.ProductionKey(0, out var fallback) == ProductionAction.Queue && fallback == Product.Farms,
            "Destroying the active building left a stale command deck");

        world.SetInstantProduction(true);
        var foundryOrigin = FindBuildable(world, BuildingKind.Foundry);
        game.Orders.Place(BuildingKind.Foundry, foundryOrigin);
        game._PhysicsProcess(0.05);
        var foundry = world.Buildings.Values.Single(b => b.Origin == foundryOrigin &&
            b.Definition.Kind == BuildingKind.Foundry);
        Select(foundry);
        Check(EconomyRules.ProductsFor(BuildingKind.Foundry).Length == 11 &&
            hud.ProductionKey(9, out var tenthResearch) == ProductionAction.Queue &&
            tenthResearch == Product.AtlasConverter &&
            hud.ProductionKey(10, out var eleventhResearch) == ProductionAction.Queue &&
            eleventhResearch == Product.RadarTowers,
            "Foundry did not preserve the tenth and append the eleventh research actions");
        world.SetInstantProduction(false);
        world.IndustryTestSetTech(1, Product.StoneWorkshops);
        world.IndustryTestSetTech(1, Product.Foundries);
        world.IndustryTestSetStock(EconomyRules.Item(Product.AtlasConverter).Cost);
        Press(Key.X);
        game._PhysicsProcess(0.05);
        Check(foundry.Jobs.Contains(Product.AtlasConverter),
            "X did not queue the tenth Foundry research action");
        world.IndustryTestSetStock(EconomyRules.Item(Product.RadarTowers).Cost);
        Click(game, Cell(size, 10));
        game._PhysicsProcess(0.05);
        Check(foundry.Jobs.Contains(Product.RadarTowers),
            "The eleventh Foundry research action was not available from its command slot");
        Select(workshop);
        world.IndustryTestSetStock(EconomyRules.Item(Product.ObserverResearch).Cost);
        Press(Key.D);
        game._PhysicsProcess(0.05);
        Check(workshop.Jobs.Contains(Product.ObserverResearch) && world.Economy(1).Gold == 0,
            "D did not queue paid Observer research in the wood workshop");
        world.IndustryTestSetStock(EconomyRules.Item(Product.LookoutTowers).Cost);
        Press(Key.Z);
        game._PhysicsProcess(0.05);
        Check(workshop.Jobs.Contains(Product.LookoutTowers), "Z did not queue lookout research");
        world.SetInstantProduction(true);
        for (int i = 0; i < 4; i++) game._PhysicsProcess(0.05);
        Check(world.Economy(1).Unlocked(Product.LookoutTowers) && world.Economy(1).Unlocked(Product.RadarTowers),
            "Completed scouting research did not unlock both towers");
    }

    private static Vector2I FindBuildable(UnitWorld world, BuildingKind kind)
    {
        for (int y = 0; y < TestMap.Size; y++)
        for (int x = 0; x < TestMap.Size; x++)
        {
            var origin = new Vector2I(x, y);
            if (world.CheckPlacement(1, kind, origin) == CommandResult.Success) return origin;
        }
        throw new Exception($"No legal location found for {kind}");
    }

    // The expected centers come from the 1600-wide design, independently of HUD hit testing.
    internal static Vector2 DeckPoint(Vector2 size, float x, float y)
    {
        return new Vector2(size.X / 2, size.Y) + new Vector2(x - 800, y - 222) * MapHud.ScaleFor(size);
    }

    internal static Vector2 Cell(Vector2 size, int index) =>
        DeckPoint(size, 1309 + index % 4 * 77, 47 + index / 4 * 64);

    private static void Click(Main game, Vector2 point)
    {
        game._UnhandledInput(new InputEventMouseButton
        {
            Position = point, ButtonIndex = MouseButton.Left, Pressed = true
        });
        game._UnhandledInput(new InputEventMouseButton
        {
            Position = point, ButtonIndex = MouseButton.Left, Pressed = false
        });
    }

    private static CommandMode Mode(Main game) => Field<CommandMode>(game, "_mode");

    private static T Field<T>(Main game, string name)
    {
        var field = typeof(Main).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?? throw new Exception($"Main field {name} was not found");
        return (T)field.GetValue(game);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
