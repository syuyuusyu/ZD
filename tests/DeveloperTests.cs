using Godot;
using System;
using System.IO;
using System.Linq;

public partial class DeveloperTests : Node
{
    private static int _sequence = 4_000_000;

    public override void _Ready()
    {
        try
        {
            TestIsolationAndTools();
            TestFastProduction();
            TestFreeBuild();
            TestPanelAndQuickSave();
            TestDeveloperSaveRoundTrip();
            TestGateSave();
            TestDeveloperBasePassage();
            TestDeveloperRetaliation();
            TestTrialOutageResume();
            TestCombatResume();
            TestRejectedDeveloperState();
            GD.Print("ZD_DEVELOPER_OK");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_DEVELOPER_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static UnitWorld NewDeveloperWorld()
    {
        var world = new UnitWorld(new TestMap());
        world.StartDeveloperTrial();
        Check(world.DeveloperEnabled && world.EconomyEnabled && world.Units.Count == 5 &&
            world.Buildings.Count == 1 && world.Buildings.Values.Single().Definition.Kind == BuildingKind.Headquarters &&
            world.Tick == 0 && world.SecondBaseId == 0,
            "Developer trial did not start as a single-player economy with its HQ and five defenders");
        return world;
    }

    private static void TestIsolationAndTools()
    {
        var world = NewDeveloperWorld();
        world.SetInstantProduction(true);
        Check(world.InstantProduction, "Instant production did not turn on");
        world.SetInstantProduction(false);
        Check(!world.InstantProduction, "Instant production did not turn off");

        world.FillDeveloperStock();
        var full = world.Economy(1);
        Check(full.Gold == full.GoldCap && full.Wood == full.Capacity && full.Stone == full.Capacity &&
            full.Iron == full.Capacity && full.Oil == full.Capacity,
            $"Developer stock did not fill all current caps: {full}");
        world.UnlockDeveloperTech();
        foreach (var product in new[]
        {
            Product.Farms, Product.Snipers, Product.Ballista, Product.Markets, Product.StoneWorkshops,
            Product.Banks, Product.Cottages, Product.StoneHouses, Product.PowerPlants, Product.Foundries,
            Product.AdvancedMills, Product.AdvancedFarms, Product.AdvancedQuarries, Product.OilPlatforms,
            Product.EngineeringCenters, Product.RocketTroopers, Product.Mechs, Product.Mutants,
            Product.WoodenTraps, Product.IronTraps
        })
            Check(!full.Unlocked(product) && world.Economy(1).Unlocked(product),
                $"Developer technology unlock missed {product}");

        UnitType[] zombieTypes =
        [UnitType.Runner, UnitType.Walker, UnitType.Executive, UnitType.Chubby,
         UnitType.Vaulter, UnitType.Spitter, UnitType.Behemoth, UnitType.Giant];
        foreach (var type in zombieTypes)
            Check(world.SpawnDeveloperZombies(type, 1, new(30, 30)) == 1,
                $"Developer spawn rejected valid zombie type {type}");
        Check(world.AssaultCount == 0 && world.TotalSpawned == 0 &&
              world.Units.Values.Where(u => u.IsZombie).All(u => !u.Assailant),
            "Developer spawns changed the active wave");
        int beforeInvalid = world.Units.Count;
        Check(world.SpawnDeveloperZombies(UnitType.Runner, 0, new(30, 30)) == 0 &&
            world.SpawnDeveloperZombies(UnitType.Runner, 101, new(30, 30)) == 0 &&
            world.SpawnDeveloperZombies(UnitType.Ranger, 1, new(30, 30)) == 0 &&
            world.SpawnDeveloperZombies(UnitType.Runner, 1, new(-1, 30)) == 0 &&
            world.Units.Count == beforeInvalid, "Invalid developer spawn parameters were accepted");

        var normal = new UnitWorld(new TestMap());
        normal.StartEconomy();
        var defense = new UnitWorld(new TestMap());
        defense.StartDefense();
        foreach (var other in new[] { normal, defense })
        {
            int units = other.Units.Count;
            var balance = other.Economy(1);
            Check(Rejected(other.StartDeveloperTrial), "Existing world converted to developer trial");
            other.SetInstantProduction(true);
            other.SetFreeBuild(true);
            other.FillDeveloperStock();
            other.UnlockDeveloperTech();
            Check(!other.DeveloperEnabled && !other.InstantProduction && !other.FreeBuild &&
                other.SpawnDeveloperZombies(UnitType.Runner, 1, new(30, 30)) == 0 &&
                other.Units.Count == units && other.Buildings.Count == 1 && other.Economy(1) == balance,
                "Developer tools changed a normal game");
        }
    }

    private void TestPanelAndQuickSave()
    {
        string path = ProjectSettings.GlobalizePath($"user://trial-test-{Guid.NewGuid():N}.zds");
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        try
        {
            game.RulesPath = path + ".json";
            game.DeveloperSavePath = path;
            AddChild(game);
            void Click(string name) => ((Button)game.FindChild(name, true, false)).EmitSignal(Button.SignalName.Pressed);
            void KeyPress(Key key) => game._Input(new InputEventKey { Keycode = key, Pressed = true });
            Click("Developer");
            Check(game.World.DeveloperEnabled && game.Session == null, "Developer menu failed");
            KeyPress(Key.F2);
            Check(!game.GetChildren().OfType<LanMenu>().Single().Opened, "Trial opened lobby");
            var panel = game.GetChildren().OfType<DeveloperPanel>().Single();
            void Tool(string name) => ((Button)panel.FindChild(name, true, false)).EmitSignal(Button.SignalName.Pressed);
            foreach (int rate in new[] { 8, 2, 4, 1 })
            {
                Tool("Speed" + rate);
                int before = game.World.Tick;
                game._PhysicsProcess(0.05);
                Check(game.World.Tick == before + rate, $"Wrong trial speed {rate}");
            }
            KeyPress(Key.P);
            int tick = game.World.Tick;
            Tool("Fill");
            Tool("Unlock");
            ((CheckButton)panel.FindChild("Instant", true, false)).ButtonPressed = true;
            var guard = game.World.Units.Values.First(u => u.CanControl(1));
            game.Orders.SelectMembers([guard.Id]);
            game.Orders.Hold();
            game.Orders.Place(BuildingKind.Tent, new(61, 61));
            var site = game.World.Buildings.Values.SingleOrDefault(b => b.Origin == new Vector2I(61, 61));
            Check(site != null && site.ProgressTicks == 0 && game.World.Tick == tick && !guard.Holding,
                "Paused placement did not reserve an unstarted site immediately");
            game._PhysicsProcess(0.05);
            Check(game.World.Tick == tick && game.World.Economy(1).Oil == 50, "Paused commands or tools failed");
            KeyPress(Key.F5);
            Check(File.Exists(path), "F5 did not save to disk");
            Tool("Step");
            Check(game.World.Tick == tick + 1 && game.World.Buildings.Count == 2 && guard.Holding,
                "Single-step did not advance the pending unit order");
            var previous = game.World;
            KeyPress(Key.F9);
            game._PhysicsProcess(0.05);
            Check(game.World != previous && game.World.Tick == tick && game.World.InstantProduction &&
                  game.World.Buildings.Count == 2 && game.World.Buildings[site.Id].ProgressTicks == 0 &&
                  !game.World.Units[guard.Id].Holding,
                "Quick load did not restore the paused worksite");
            game.Orders.Place(BuildingKind.Tent, new(63, 61));
            KeyPress(Key.Period);
            Check(game.World.Buildings.Count == 3 && game.World.Buildings.Values.All(b => b.Complete) &&
                  game.World.Units[guard.Id].Holding,
                "Paused order or the next input sequence was lost after loading");
            Tool("Save");
            Tool("Load");
            Check(game.World.Buildings.Count == 3, "Panel did not overwrite or restore the quick save");
            var data = File.ReadAllBytes(path);
            data[data.Length / 2] ^= 1;
            File.WriteAllBytes(path, data);
            previous = game.World;
            Tool("Load");
            Check(game.World == previous && !File.Exists(game.RulesPath), "Bad save replaced the game or local rules");
        }
        finally
        {
            game.QueueFree();
            File.Delete(path);
        }
    }

    private static void TestFreeBuild()
    {
        var coop = new UnitWorld(new TestMap());
        coop.StartEconomy(cooperative: true);
        var balance = coop.Economy(1);
        coop.SetFreeBuild(true);
        coop.FillDeveloperStock();
        coop.UnlockDeveloperTech();
        coop.SetInstantProduction(true);
        Check(!coop.InstantProduction && !coop.FreeBuild && coop.Economy(1) == balance &&
              coop.SpawnDeveloperZombies(UnitType.Giant, 1, new(61, 61)) == 0 &&
              Rejected(() => { coop.SaveDeveloperState(); }), "Co-op accepted developer tools");

        var world = NewDeveloperWorld();
        world.SetInstantProduction(true);
        world.SetFreeBuild(true);
        Check(world.CheckPlacement(1, BuildingKind.OilPlatform, new(61, 61)) == CommandResult.NeedsOil &&
              world.CheckPlacement(1, BuildingKind.Tent, new(68, 60)) == CommandResult.Occupied &&
              world.CheckPlacement(1, BuildingKind.Tent, new(8, 8)) == CommandResult.NoCoverage,
            "Free building bypassed terrain, occupancy or electricity coverage");
        var origin = FindSite(world, BuildingKind.EngineeringCenter);
        Place(world, BuildingKind.EngineeringCenter, origin);
        var center = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.EngineeringCenter);
        Check(center.Complete && world.Economy(1).Gold == 100, "Free building charged money or required tech");
        world.SetInstantProduction(false);
        world.Enqueue(new ProductionCommand(1, ++_sequence, center.Id, ProductionAction.Queue, Product.Mutant));
        var rally = new Vector2(86.25f, 75.5f);
        world.Enqueue(new RallyCommand(1, ++_sequence, center.Id, rally));
        world.Step();
        world = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out _);
        Check(world.Buildings[center.Id].RallyPoint == rally, "Engineering center lost its rally point on load");
        Check(world.FreeBuild && world.Buildings[center.Id].Jobs.Single() == Product.Mutant,
            "Saved free jobs did not survive");
        world.SetFreeBuild(false);
        world.Enqueue(new ProductionCommand(1, ++_sequence, center.Id, ProductionAction.CancelLast));
        world.Step();
        Check(world.Economy(1).Gold == 100 && world.Economy(1).Oil == 0 &&
              world.CheckProduction(1, center.Id, ProductionAction.Queue, Product.Mutant) == CommandResult.Locked,
            "Free job refunded or permanently unlocked tech");
        world.SetFreeBuild(true);
        world.SetInstantProduction(true);
        world.Enqueue(new ProductionCommand(1, ++_sequence, center.Id, ProductionAction.Queue, Product.Flamer));
        world.Step();
        var flamer = world.Units.Values.Single(u => u.Definition.Type == UnitType.Flamer);
        Check(flamer.CurrentOrder == UnitOrderKind.AttackMove && flamer.Destination == rally,
            "Engineering center did not send its new recruit to the saved rally point");
        world.Enqueue(new RallyCommand(1, ++_sequence, center.Id, null));
        world.Enqueue(new ProductionCommand(1, ++_sequence, center.Id, ProductionAction.Queue, Product.Flamer));
        world.Step();
        Check(flamer.Destination == rally && world.Units.Values.Single(u =>
                u != flamer && u.Definition.Type == UnitType.Flamer).CurrentOrder == null,
            "Clearing rally should affect only future recruits");
        world.SetFreeBuild(false);
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Demolish, BuildingId: center.Id));
        world.Step();
        Check(!world.Buildings.ContainsKey(center.Id) && world.Economy(1).Gold == 100,
            "Demolishing a free building created resources");
    }

    private static void TestFastProduction()
    {
        var world = NewDeveloperWorld();
        world.FillDeveloperStock();
        world.SetInstantProduction(true);

        var hq = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Headquarters);
        Check(hq.Complete, "Instant production did not complete the headquarters");

        foreach (var origin in new[] { new Vector2I(61, 61), new Vector2I(63, 61), new Vector2I(65, 61) })
        {
            var tentPlacement = world.CheckPlacement(1, BuildingKind.Tent, origin);
            Check(tentPlacement == CommandResult.Success, $"Developer tent placement failed at {origin}: {tentPlacement}");
            Place(world, BuildingKind.Tent, origin);
        }
        var tent = world.Buildings.Values.First(b => b.Definition.Kind == BuildingKind.Tent);
        Check(world.Buildings.Values.Where(b => b.Definition.Kind == BuildingKind.Tent).All(b => b.Complete),
            "Instant production did not complete a placed home");

        // The homes supply the extra workers needed by a workshop in the initial single-HQ economy.
        var workshopOrigin = FindSite(world, BuildingKind.Workshop);
        var placement = world.CheckPlacement(1, BuildingKind.Workshop, workshopOrigin);
        Check(placement == CommandResult.Success, $"Developer workshop placement failed: {placement}");
        Place(world, BuildingKind.Workshop, workshopOrigin);
        var workshop = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Workshop);
        Check(workshop.Complete, "Instant production did not complete a placed building");

        // Quick production shortens time only; it does not bypass resources or placement rules.
        world.IndustryTestSetStock(new Price());
        Check(world.CheckProduction(1, workshop.Id, ProductionAction.Queue, Product.Markets) ==
                CommandResult.InsufficientResources,
            "Instant production bypassed research costs");
        world.FillDeveloperStock();

        world.Enqueue(new ProductionCommand(1, ++_sequence, workshop.Id, ProductionAction.Queue, Product.Markets));
        world.Step();
        Check(world.Economy(1).Unlocked(Product.Markets) &&
            world.CheckProduction(1, workshop.Id, ProductionAction.Queue, Product.Markets) == CommandResult.Duplicate,
            "Instant production did not finish research or incorrectly allowed duplicate research");

        world.SetInstantProduction(false);
        int before = world.Economy(1).Gold;
        world.Enqueue(new ProductionCommand(1, ++_sequence, workshop.Id, ProductionAction.Queue, Product.Cottages));
        world.Step();
        Check(workshop.Jobs.Count == 1 && workshop.WorkTicks == 1, "Disabling instant production did not restore time");
        world.UnlockDeveloperTech();
        Check(workshop.Jobs.Count == 0 && workshop.WorkTicks == 0 && world.Economy(1).Gold == before,
            "Unlocking technology failed to clear/refund unfinished research");
        world.SetInstantProduction(true);
        world.Enqueue(new ProductionCommand(1, ++_sequence, tent.Id, ProductionAction.Upgrade));
        world.Step();
        Check(tent.Definition.Kind == BuildingKind.Cottage && !tent.Upgrading,
            "Instant production did not complete a valid housing upgrade");

        world.SetInstantProduction(false);
        Check(!world.InstantProduction, "Failed to turn off instant production");
    }

    private static void TestGateSave()
    {
        var world = BuildingTestMap.Create(UnitRules.Default, out _);
        var center = new Vector2I(70, 30);
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, BuildingKind.WoodGate, center,
            Direction: GateDirection.DiagonalDown));
        var resumed = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out _, buildingTrial: true);
        resumed.Step();
        var restored = UnitWorld.LoadDeveloperState(resumed.SaveDeveloperState(), out var map, buildingTrial: true);
        int id = map.BuildingAt(center);
        Check(id != 0 && restored.Buildings[id].Definition.Direction == GateDirection.DiagonalDown &&
            map.BuildingAt(center + Vector2I.One) == id && map.BuildingAt(center - Vector2I.One) == id &&
            map.IsWalkable(center, friendly: true) && !map.IsWalkable(center),
            "Quick load lost a queued gate direction or its passage rules");
        restored.SetInstantProduction(false);
        restored.Enqueue(new ProductionCommand(1, ++_sequence, id, ProductionAction.Upgrade));
        restored.Step();
        var upgrading = UnitWorld.LoadDeveloperState(restored.SaveDeveloperState(), out var gateMap, buildingTrial: true);
        Check(upgrading.Buildings[id].UpgradeTicks == 1, "Quick load lost defensive upgrade progress");
        upgrading.SetInstantProduction(true);
        upgrading.Step();
        var gate = upgrading.Buildings[id];
        Check(gate.Definition.Kind == BuildingKind.StoneGate && gate.Definition.Direction == GateDirection.DiagonalDown &&
            gateMap.BuildingAt(center + Vector2I.One) == id && gateMap.BuildingAt(center - Vector2I.One) == id &&
            gateMap.IsWalkable(center, true) && !gateMap.IsWalkable(center), "Restored upgrade broke gate passage");
    }

    private static void TestDeveloperSaveRoundTrip()
    {
        var world = NewDeveloperWorld();
        world.FillDeveloperStock();
        world.UnlockDeveloperTech();
        world.SetInstantProduction(true);
        world.Spawn(1, new Vector2(62.5f, 61.5f), UnitType.Ranger);
        world.Spawn(1, new Vector2(63.5f, 61.5f), UnitType.Ranger);
        world.Spawn(1, new Vector2(64.5f, 61.5f), UnitType.Ranger);
        world.SpawnDeveloperZombies(UnitType.Runner, 2, new(90, 90));
        world.Enqueue(new MoveCommand(1, ++_sequence, world.Units.Values.Where(u => !u.IsZombie)
            .Select(u => u.Id).ToArray(), new Vector2(65.5f, 59.5f)));
        world.Step();
        Check(world.Units.Values.First(u => !u.IsZombie).Orders.Peek().Formation.Values.Any(plan => plan.Field != null),
            "Fixture did not use a shared flow field");
        byte[] saved = world.SaveDeveloperState();
        Check(saved.Length > 0, "Developer save returned an empty payload");
        var restored = UnitWorld.LoadDeveloperState(saved, out var map);
        Check(map != null && restored.DeveloperEnabled && restored.InstantProduction &&
            restored.Tick == world.Tick && restored.Units.Count == world.Units.Count &&
            restored.Economy(1) == world.Economy(1),
            "Developer save/load did not preserve its mode, clock, roster and economy state");
        foreach (var original in world.Units.Values)
        {
            Check(restored.Units.TryGetValue(original.Id, out var copy) && copy.OwnerId == original.OwnerId &&
                copy.Definition.Type == original.Definition.Type && copy.Position == original.Position &&
                copy.CurrentOrder == original.CurrentOrder && copy.Destination == original.Destination,
                $"Developer save/load lost unit, formation order or id {original.Id}");
        }

        for (int i = 0; i < 120; i++)
        {
            world.Step();
            restored.Step();
        }
        Check(world.Tick == restored.Tick && world.Units.Values.OrderBy(u => u.Id)
                .Select(u => (u.Id, u.Position, u.CurrentOrder, u.Destination))
                .SequenceEqual(restored.Units.Values.OrderBy(u => u.Id)
                    .Select(u => (u.Id, u.Position, u.CurrentOrder, u.Destination))),
            "Developer save/load diverged after resuming a group move");
    }

    private static void TestCombatResume()
    {
        var world = new UnitWorld(new TestMap(), rules: UnitRules.Default.WithPowerGrid(new(18, 9)));
        world.StartDeveloperTrial();
        world.RequestWave();
        world.Step();
        world.SpawnDeveloperZombies(UnitType.Walker, 4, new(74, 65));
        world.SpawnDeveloperZombies(UnitType.Spitter, 3, new(70, 68));
        world.SpawnDeveloperZombies(UnitType.Giant, 1, new(77, 63));
        for (int i = 0; i < 15 && world.AcidShots.Count == 0; i++) world.Step();
        Check(world.AssaultCount == 50 && world.AcidShots.Count > 0, "Missing wave or acid projectile");
        var loaded = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out _);
        Check(loaded.Rules.PowerGrid == world.Rules.PowerGrid && loaded.AssaultCount == world.AssaultCount &&
            loaded.AcidShots.SequenceEqual(world.AcidShots), "Power radius, wave or active projectiles were lost");
        for (int i = 0; i < 200; i++)
        {
            world.Step();
            loaded.Step();
        }
        Check(loaded.SaveDeveloperState().SequenceEqual(world.SaveDeveloperState()),
            "Combat diverged after loading an active wave");
    }

    private static void TestDeveloperBasePassage()
    {
        var world = NewDeveloperWorld();
        world.SetFreeBuild(true);
        world.SetInstantProduction(true);
        CommandResult? lastBuild = null;
        world.BuildResolved += (_, result) => lastBuild = result;
        foreach (int y in new[] { 61, 63 })
        foreach (int x in new[] { 61, 63, 65 })
        {
            lastBuild = null;
            Place(world, BuildingKind.Tent, new(x, y));
            Check(lastBuild == CommandResult.Success, $"Tent ({x},{y}) failed: {lastBuild}");
        }
        var thirdRow = new Vector2I(61, 65);
        var preview = world.CheckPlacement(1, BuildingKind.Tent, thirdRow);
        Place(world, BuildingKind.Tent, thirdRow);
        Check(preview == CommandResult.TentTooDeep && lastBuild == preview && world.Buildings.Count == 7,
            $"Third row at {thirdRow}: preview={preview}, order={lastBuild}");

        // The double row and HQ leave one open column at x=67.
        var ranger = world.Units.Values.Where(u => u.Definition.Type == UnitType.Ranger).MinBy(u => u.Id);
        var goal = new Vector2(67.5f, 59.5f);
        world.Enqueue(new MoveCommand(1, ++_sequence, [ranger.Id], goal));
        int issued = world.Tick + 1;
        bool passedLane = false;
        while (world.Tick < issued + 200 && ranger.Position.DistanceTo(goal) > 0.5f)
        {
            world.Step();
            passedLane |= (Vector2I)ranger.Position == new Vector2I(67, 62);
        }
        Check(passedLane && ranger.Position.DistanceTo(goal) <= 0.5f,
            $"Ranger failed to pass through (67,62), ended at {ranger.Position}");
        GD.Print($"ZD_PLAYTEST_ROUTE third={thirdRow}:{lastBuild} unit={ranger.Id} via=(67,62) goal={goal} " +
            $"issued={issued} arrived={world.Tick}");
    }

    private static void TestDeveloperRetaliation()
    {
        var world = NewDeveloperWorld();
        var shooter = world.Units.Values.Where(u => u.Definition.Type == UnitType.Ranger).MinBy(u => u.Id);
        var goal = new Vector2(80.5f, 80.5f);
        world.Enqueue(new MoveCommand(1, ++_sequence, [shooter.Id], goal));
        while (world.Tick < 200 && shooter.Position.DistanceTo(goal) > 0.5f) world.Step();
        Check(shooter.Position.DistanceTo(goal) <= 0.5f, $"Ranger did not reach {goal}");
        world.Enqueue(new StopCommand(1, ++_sequence, [shooter.Id]));
        world.Step();
        Check(world.SpawnDeveloperZombies(UnitType.Chubby, 1, new(84, 80)) == 1 && world.AssaultCount == 0,
            "Hand-placed Chubby should be a wandering zombie");
        var zombie = world.Units.Values.Single(u => u.IsZombie);
        var origin = zombie.Position;
        Check(origin.DistanceTo(shooter.Position) > 3, "Chubby started within normal acquisition range");
        world.Step();
        int hit = world.Tick;
        Check(world.Events.Any(e => e.Kind == CombatEventKind.Damage && e.SourceId == shooter.Id && e.TargetId == zombie.Id)
            && zombie.AggroSourceId == shooter.Id && zombie.TargetId == shooter.Id && zombie.AggroUntilTick == hit + 60,
            $"Chubby did not target the ranger on hit at tick {hit}");

        // Retreat without shooting again. The original deadline must not move.
        world.Enqueue(new MoveCommand(1, ++_sequence, [shooter.Id], new(66.5f, 80.5f), Kind: UnitOrderKind.ForceMove));
        world.Step();
        Check(zombie.Position.X < origin.X, $"Chubby did not advance on tick {world.Tick}");
        while (world.Tick < hit + 59)
        {
            world.Step();
            Check(zombie.TargetId == shooter.Id && zombie.AggroUntilTick == hit + 60,
                $"Retaliation ended early or was refreshed at tick {world.Tick}");
        }
        world.Step();
        Check(zombie.AggroSourceId == 0 && zombie.TargetId != shooter.Id,
            $"Chubby still targeted the distant ranger at tick {world.Tick}");
        GD.Print($"ZD_PLAYTEST_RETALIATION spawn={origin} hit={hit} moved={hit + 1} expired={world.Tick}");
    }

    private static void TestTrialOutageResume()
    {
        var world = NewDeveloperWorld();
        EconomyMatch.Watch(world);
        world.SetFreeBuild(true);
        world.SetInstantProduction(true);
        var relay = new Vector2I(70, 73);
        Place(world, BuildingKind.Relay, relay);
        Place(world, BuildingKind.Barracks, new(69, 76));
        Place(world, BuildingKind.Tent, new(65, 76));
        world.SetInstantProduction(false);
        int Id(BuildingKind kind) => world.Buildings.Values.Single(b => b.Definition.Kind == kind).Id;
        int relayId = Id(BuildingKind.Relay), homeId = Id(BuildingKind.Tent), barracksId = Id(BuildingKind.Barracks);
        world.Enqueue(new ProductionCommand(1, ++_sequence, homeId, ProductionAction.Upgrade));
        world.Enqueue(new ProductionCommand(1, ++_sequence, barracksId, ProductionAction.Queue, Product.Ranger));
        Place(world, BuildingKind.Tent, new(73, 76));
        for (int i = 1; i < 136; i++) world.Step();
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Demolish, BuildingId: relayId));
        world.Step();

        // Reopen the outage from an in-memory quicksave without touching the player's slot.
        var restored = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out var map);
        EconomyMatch.Watch(restored);
        var site = restored.Buildings[map.BuildingAt(new(73, 76))];
        var home = restored.Buildings[homeId];
        var barracks = restored.Buildings[barracksId];
        Check(!site.Powered && !site.Paused && !home.Powered && !barracks.Powered,
            "Restoring the outage lost the distinction between power loss and manual pause");
        Place(restored, BuildingKind.Relay, relay);
        for (int i = 1; i < EconomyRules.Building(BuildingKind.Relay).Definition.BuildTicks - 1; i++)
            restored.Step();
        Check((site.ProgressTicks, home.UpgradeTicks, barracks.WorkTicks) == (136, 136, 136),
            "Work advanced before the replacement relay was complete");
        // The grid is rebuilt after construction, before production in the same tick.
        restored.Step();
        Check(site.Powered && home.Powered && barracks.Powered &&
            (site.ProgressTicks, home.UpgradeTicks, barracks.WorkTicks) == (136, 136, 137),
            "Relay completion did not restore production in the expected phase");
        restored.Step();
        Check((site.ProgressTicks, home.UpgradeTicks, barracks.WorkTicks) == (137, 137, 138),
            "Construction or upgrade did not resume on the next tick");
    }

    private static void TestRejectedDeveloperState()
    {
        foreach (byte[] invalid in new[] { Array.Empty<byte>(), new byte[] { 0 }, new byte[32] })
        {
            bool rejected = false;
            try { UnitWorld.LoadDeveloperState(invalid, out _); }
            catch (Exception error) when (error is InvalidDataException or ArgumentException or EndOfStreamException)
            { rejected = true; }
            Check(rejected, "Developer loader accepted a truncated or malformed payload");
        }
    }

    private static Vector2I FindSite(UnitWorld world, BuildingKind kind)
    {
        for (int y = 50; y < 74; y++)
        for (int x = 58; x < 82; x++)
            if (world.CheckPlacement(1, kind, new(x, y)) == CommandResult.Success) return new(x, y);
        throw new Exception($"No site for {kind}: {world.Economy(1)}");
    }

    private static void Place(UnitWorld world, BuildingKind kind, Vector2I origin)
    {
        world.Enqueue(new BuildCommand(1, ++_sequence, BuildAction.Place, kind, origin));
        world.Step();
    }

    private static bool Rejected(Action action)
    {
        try { action(); return false; }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException) { return true; }
    }
}
