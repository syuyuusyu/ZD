using Godot;
using System;
using System.Linq;

// Deterministic inputs used by replay tests. Each call to Create owns its map and world.
internal static class ReplayScenarios
{
    private const int FarmComplete = 19 * EconomyRules.Period + 30 * UnitWorld.TicksPerSecond;
    private const int WarehouseStart = 25 * EconomyRules.Period;
    private const int WarehouseComplete = WarehouseStart + 50 * UnitWorld.TicksPerSecond;
    internal const int MarketStart = 35 * EconomyRules.Period;
    internal const int MarketComplete = MarketStart + 40 * UnitWorld.TicksPerSecond;
    internal const int BankStart = 64 * EconomyRules.Period;
    internal const int BankComplete = BankStart + 40 * UnitWorld.TicksPerSecond;
    private const int EconomyReady = 14 * EconomyRules.Period;
    internal static UnitWorld Create(string name, TestMap map)
    {
        var world = new UnitWorld(map, rules: name is "economy" or "farm" or "warehouse" or "market" or "bank" or "industry" ? EconomyMatch.WideGrid : null);
        switch (name)
        {
            case "traps":
                world.StartDeveloperTrial();
                world.SetFreeBuild(true);
                world.SetInstantProduction(true);
                foreach (var guard in world.Units.Values) guard.NextAttackTick = int.MaxValue;
                world.SpawnZombie(new Vector2(69.5f, 70.5f), true, UnitType.Chubby);
                break;
            case "fort":
                world.StartDeveloperTrial();
                world.FillDeveloperStock();
                world.Buildings[world.BaseId].Health -= 200;
                world.Buildings[world.BaseId].RepairAllowedTick = 100;
                break;
            case "abilities":
                SpawnAbilities(world);
                break;
            case "vault":
                world.SpawnZombie(new Vector2(20.5f, 10.5f), type: UnitType.Vaulter);
                world.Spawn(1, new Vector2(23.5f, 10.5f), UnitType.Soldier);
                break;
            case "acid":
                world.SpawnZombie(new Vector2(70.5f, 50.5f), type: UnitType.Spitter);
                var acidGuard = world.Spawn(1, new Vector2(74.5f, 50.5f));
                acidGuard.NextAttackTick = 1000;
                break;
            case "hearing":
                world.Spawn(1, new Vector2(72.5f, 10.5f));
                world.SpawnZombie(new Vector2(76.5f, 10.5f));
                world.SpawnZombie(new Vector2(55.5f, 10.5f), type: UnitType.Behemoth);
                world.SpawnZombie(new Vector2(60.5f, 10.5f), type: UnitType.Giant);
                world.SpawnZombie(new Vector2(30.5f, 10.5f), type: UnitType.Behemoth);
                world.SpawnZombie(new Vector2(10.5f, 22), type: UnitType.Giant);
                break;
            case "sweep":
                world.SpawnZombie(new Vector2(60.5f, 15.5f), type: UnitType.Giant);
                var sweepGuard = world.Spawn(1, new Vector2(62.5f, 15.5f), UnitType.Flamer);
                sweepGuard.NextAttackTick = int.MaxValue;
                world.SpawnZombie(new Vector2(63.0f, 16.0f), type: UnitType.Chubby);
                world.StartDefense();
                world.SpawnZombie(new Vector2(16.5f, 32.5f), true, UnitType.Giant);
                break;
            case "coop":
                world.StartCooperativeDefense();
                break;
            case "grid":
            case "economy":
            case "warehouse":
            case "market":
            case "bank":
            case "industry":
            case "farm":
                world.StartEconomy(cooperative: true, difficulty: name is "market" or "bank" or "industry"
                    ? HordeDifficulty.Trial : HordeDifficulty.Maximum);
                break;
            case "orders":
                for (int i = 0; i < 100; i++)
                    world.Spawn(1, new Vector2(44.5f + i % 10 * 0.55f, 73.5f + i / 10 * 0.55f));
                world.SpawnZombie(new Vector2(67.5f, 82.5f));
                world.SpawnZombie(new Vector2(70.5f, 83.5f));
                break;
            case "aggro":
                world.Spawn(1, new Vector2(65.5f, 82.5f));
                world.Spawn(1, new Vector2(66.5f, 82.5f));
                world.SpawnZombie(new Vector2(68.5f, 82.5f));
                world.SpawnZombie(new Vector2(76.5f, 82.5f));
                break;
            case "roam":
                SpawnZombies(world, map, 1000, false, 731);
                break;
            case "horde":
                world.StartDefense();
                for (int i = 0; i < 100; i++)
                    world.Spawn(1, new Vector2(60.1f + i % 10 * 0.76f, 60.1f + i / 10 * 0.76f),
                        UnitWorld.DefenderInRow(i / 10));
                SpawnZombies(world, map, 10000, true, 947);
                break;
            default:
                throw new ArgumentException($"Unknown replay scenario: {name}", nameof(name));
        }
        return world;
    }

    // Isolated encounters, also used to check the TCP client's live state.
    internal static void SpawnAbilities(UnitWorld world)
    {
        world.Spawn(1, new Vector2(10, 10), UnitType.Flamer);
        world.Spawn(2, new Vector2(11, 10));
        world.SpawnZombie(new Vector2(13, 10), type: UnitType.Chubby);
        world.Spawn(2, new Vector2(32, 10), UnitType.RocketTrooper);
        world.SpawnZombie(new Vector2(33, 10));
        world.SpawnZombie(new Vector2(41, 10), type: UnitType.Chubby);
        var sniper = world.Spawn(1, new Vector2(55, 10), UnitType.Sniper);
        sniper.Experience = sniper.Definition.VeteranThreshold - 1;
        world.SpawnZombie(new Vector2(59, 10));
        world.Spawn(1, new Vector2(78, 10), UnitType.Mech);
        world.SpawnZombie(new Vector2(83, 10));
        world.SpawnZombie(new Vector2(83, 10.5f));
        world.Spawn(2, new Vector2(100, 10), UnitType.Mutant);
        world.SpawnZombie(new Vector2(101, 10));
        world.SpawnZombie(new Vector2(101, 10.5f));
    }

    internal static void MarketOpening(UnitWorld world, Action<IWorldCommand> submit)
    {
        if (world.Tick < 26 * EconomyRules.Period) EconomyMatch.Issue(world, 1, submit);
        if (world.Tick == 30 * EconomyRules.Period)
        {
            var workshop = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Workshop);
            submit(new BuildCommand(1, 5000, BuildAction.Place, BuildingKind.Mill, new(40, 50)));
            submit(new ProductionCommand(1, 5001, workshop.Id, ProductionAction.Queue, Product.Markets));
        }
        if (world.Tick == MarketStart)
            submit(new BuildCommand(1, 5002, BuildAction.Place, BuildingKind.Market, new(84, 54)));
    }

    // Expand the market opening using ordinary orders and actual tax and harvest deliveries.
    internal static void BankOpening(UnitWorld world, Action<IWorldCommand> submit)
    {
        if (world.Tick % EconomyRules.Period != 0) return;
        MarketOpening(world, submit);
        int turn = world.Tick / EconomyRules.Period;
        int seq = 6000 + turn * 64;
        void Place(BuildingKind kind, int x, int y) =>
            submit(new BuildCommand(1, ++seq, BuildAction.Place, kind, new(x, y)));
        void Research(Product tech)
        {
            var facility = EconomyRules.Item(tech).Facility;
            int id = world.Buildings.Values.Single(b => b.Definition.Kind == facility).Id;
            submit(new ProductionCommand(1, ++seq, id, ProductionAction.Queue, tech));
        }
        switch (turn)
        {
            case 35: submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Tent, new(85, 51))); break;
            case 36: Research(Product.StoneWorkshops); break;
            case 38: Place(BuildingKind.Mill, 33, 119); break;
            case 40: Place(BuildingKind.Mill, 39, 119); break;
            case 42: Place(BuildingKind.Mill, 45, 119); break;
            case 46: Place(BuildingKind.StoneWorkshop, 98, 79); break;
            case 49: Place(BuildingKind.Farm, 2, 2); break;
            case 52: Place(BuildingKind.Farm, 34, 2); break;
            case 54:
            case 56:
                for (int i = 0; i < 20; i++)
                    Place(BuildingKind.Tent, 12 + i % 10 * 2, (turn == 54 ? 54 : 59) + i / 10 * 2);
                break;
            case 58: Research(Product.Banks); break;
            case BankStart / EconomyRules.Period: Place(BuildingKind.Bank, 84, 62); break;
        }
    }

    // No injected stock, research or workers. A warehouse lifts the 2000-gold cap,
    // and a second sawmill provides wood while the power plant is running.
    internal static void IndustryOpening(UnitWorld world, Action<IWorldCommand> submit)
    {
        if (world.Tick % EconomyRules.Period != 0) return;
        int turn = world.Tick / EconomyRules.Period;
        if (turn < 58)
        {
            BankOpening(world, cmd => { if (cmd.PlayerId == 1) submit(cmd); });
            return;
        }
        int seq = 10000 + turn * 64;
        void Build(BuildingKind kind, int x, int y) =>
            submit(new BuildCommand(1, ++seq, BuildAction.Place, kind, new(x, y)));
        void Queue(Product product)
        {
            var kind = EconomyRules.Item(product).Facility;
            int id = world.Buildings.Values.Single(b => b.Definition.Kind == kind && b.OwnerId == 1).Id;
            submit(new ProductionCommand(1, ++seq, id, ProductionAction.Queue, product));
        }
        switch (turn)
        {
            case 58:
                Build(BuildingKind.Warehouse, 83, 76);
                Queue(Product.Cottages);
                Queue(Product.PowerPlants);
                break;
            case 59: Build(BuildingKind.Sawmill, 12, 70); break;
            case 62: Queue(Product.Foundries); break;
            case 65: Build(BuildingKind.PowerPlant, 72, 80); break;
            case 73: Build(BuildingKind.Foundry, 90, 81); break;
            case 74:
            case 82:
                int y = turn == 74 ? 54 : 56;
                for (int i = 0; i < 6; i++)
                {
                    var home = world.Buildings.Values.Single(b => b.Origin == new Vector2I(90 + i * 2, y));
                    submit(new ProductionCommand(1, ++seq, home.Id, ProductionAction.Upgrade));
                }
                break;
            case 77: Queue(Product.OilPlatforms); break;
            case 80: Build(BuildingKind.OilPlatform, 81, 55); break;
            case 84: Queue(Product.EngineeringCenters); break;
            case 90: Build(BuildingKind.EngineeringCenter, 107, 85); break;
            case 93: Queue(Product.Flamer); break;
        }
    }

    internal static void Issue(string name, UnitWorld world, Action<IWorldCommand> submit,
        Action<Vector2I, TerrainEdit> edit)
    {
        int tick = world.Tick + 1;
        int seq = tick * 10;
        if (name is "horde" or "roam") return;
        if (name == "traps")
        {
            if (tick == 1)
                for (int x = 67; x <= 72; x++)
                {
                    submit(new BuildCommand(1, ++seq, BuildAction.Place, BuildingKind.WoodenTrap, new(x, 68)));
                    submit(new BuildCommand(1, ++seq, BuildAction.Place, BuildingKind.IronTrap, new(x, 67)));
                }
            return;
        }
        if (name == "fort")
        {
            if (tick == 1) submit(new BuildCommand(1, seq, BuildAction.Place, BuildingKind.WoodWatchtower, new(68, 67)));
            if (tick == 99) submit(new BuildCommand(1, seq, BuildAction.Repair, BuildingId: world.BaseId));
            if (tick == 100) submit(new BuildCommand(1, seq, BuildAction.RepairAll));
            if (tick == 301)
                submit(new GarrisonCommand(1, seq, world.Units.Keys.OrderDescending().ToArray(),
                    world.Buildings.Values.Single(b => b.Definition.IsWatchtower).Id));
            if (tick == 460) submit(new MoveCommand(1, seq, [world.Units.Keys.Min()], new(68.5f, 69.5f)));
            return;
        }
        if (name == "grid")
        {
            if (GridCommand(world) is { } command) submit(command);
            return;
        }
        if (name == "industry")
        {
            IndustryOpening(world, submit);
            return;
        }
        if (name == "bank")
        {
            BankOpening(world, submit);
            return;
        }
        if (name == "market")
        {
            MarketOpening(world, submit);
            if (world.Tick == MarketStart)
                submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Tent, new(85, 51)));
            if (world.Tick == MarketComplete)
            {
                int market = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Market).Id;
                submit(new ProductionCommand(1, 5003, market, ProductionAction.Buy, Product.Stone));
                submit(new ProductionCommand(2, 2, market, ProductionAction.Sell, Product.Iron));
                submit(new ProductionCommand(1, 5004, market, ProductionAction.Sell, Product.Wood));
            }
            return;
        }
        if (name == "warehouse")
        {
            if (world.Tick < 20 * EconomyRules.Period)
            {
                EconomyMatch.Issue(world, 1, submit);
                EconomyMatch.Issue(world, 2, submit);
            }
            if (world.Tick == WarehouseStart)
                submit(new BuildCommand(2, seq, BuildAction.Place, BuildingKind.Warehouse, new(83, 76)));
            if (tick == Duration(name))
                submit(new BuildCommand(2, seq, BuildAction.Demolish, BuildingId:
                    world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Warehouse).Id));
            return;
        }
        if (name == "farm")
        {
            // P2 occupies one of P1's inner farm cells, then cancels the wall.
            EconomyMatch.Issue(world, 1, submit);
            if (tick == FarmComplete + 10) submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Wall, new(89, 75)));
            if (tick == FarmComplete + 20) submit(new BuildCommand(2, 2, BuildAction.Cancel, BuildingId:
                world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Wall).Id));
            return;
        }
        if (name == "economy")
        {
            if (world.Tick <= 12 * EconomyRules.Period)
            {
                EconomyMatch.Issue(world, 1, submit);
                EconomyMatch.Issue(world, 2, submit);
            }
            if (tick == EconomyReady + 1)
            {
                foreach (var barracks in world.Buildings.Values.Where(b => b.Definition.Kind == BuildingKind.Barracks).OrderBy(b => b.OwnerId))
                {
                    int player = barracks.OwnerId;
                    submit(new RallyCommand(player, 2047, barracks.Id,
                        player == 1 ? new Vector2(70.5f, 66.5f) : new Vector2(57.5f, 66.5f)));
                    submit(new ProductionCommand(player, 2048, barracks.Id, ProductionAction.Queue, Product.Ranger));
                }
                submit(new ReadyCommand(1, 2049, 1));
                submit(new ReadyCommand(2, 2049, 1));
            }
            return;
        }
        int[] soldiers = world.Units.Values.Where(u => u.CanControl(1)).Select(u => u.Id).ToArray();
        switch (name)
        {
            case "sweep":
                if (tick == 24) edit(new Vector2I(44, 32), TerrainEdit.PlaceRock);
                break;
            case "hearing":
                if (tick == 1)
                    submit(new BuildCommand(1, seq + 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(10, 10)));
                break;
            case "abilities":
                if (tick == 2)
                {
                    submit(new MoveCommand(1, 1, [1], new Vector2(3, 38), Kind: UnitOrderKind.ForceMove));
                    submit(new MoveCommand(2, 1, [2], new Vector2(11, 27), Kind: UnitOrderKind.ForceMove));
                }
                break;
            case "vault":
                if (tick == 1)
                    submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(21, 10)));
                if (tick == 2)
                    submit(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Wall, new Vector2I(22, 10)));
                break;
            case "acid":
                if (tick == 1)
                {
                    submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new(72, 50)));
                    submit(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Wall, new(73, 50)));
                }
                break;
            case "orders":
                if (tick == 1)
                {
                    var selectedTarget = world.Units.Values.First(u => u.IsZombie);
                    submit(new MoveCommand(1, seq + 1, [soldiers[0]], selectedTarget.Position,
                        Kind: UnitOrderKind.AttackUnit, TargetUnitId: selectedTarget.Id));
                    submit(new MoveCommand(1, seq + 2, soldiers.Skip(1).ToArray(), new Vector2(63.5f, 66.5f)));
                    submit(new BuildCommand(1, seq + 3, BuildAction.Place, BuildingKind.Wall, new Vector2I(64, 84)));
                }
                if (tick == 8) edit(new Vector2I(59, 66), TerrainEdit.BuildBridge);
                if (tick == 25)
                    submit(new MoveCommand(1, seq + 1, soldiers, new Vector2(67.5f, 82.5f), Kind: UnitOrderKind.ForceMove));
                if (tick == 50)
                    submit(new MoveCommand(1, seq + 1, soldiers, new Vector2(65.5f, 82.5f), Kind: UnitOrderKind.AttackMove));
                if (tick == 75) submit(new HoldCommand(1, seq + 1, soldiers));
                if (tick == 90) submit(new StopCommand(1, seq + 1, soldiers));
                if (tick == 100)
                    submit(new BuildCommand(1, seq + 1, BuildAction.Demolish, BuildingId: world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Wall).Id));
                if (tick == 105)
                {
                    submit(new MoveCommand(1, seq + 1, soldiers, new Vector2(54.5f, 80.5f), Kind: UnitOrderKind.Patrol));
                    submit(new MoveCommand(1, seq + 2, soldiers, new Vector2(55.5f, 82.5f), true, UnitOrderKind.Patrol));
                }
                if (tick == 120) edit(new Vector2I(59, 66), TerrainEdit.RemoveBridge);
                if (tick == 130) edit(new Vector2I(40, 31), TerrainEdit.Dig);
                if (tick == 155) edit(new Vector2I(44, 32), TerrainEdit.PlaceRock);
                if (tick == 170) edit(new Vector2I(44, 32), TerrainEdit.Dig);
                if (tick == 180)
                    submit(new MoveCommand(1, seq + 1, soldiers, new Vector2(67.5f, 82.5f)));
                break;
            case "aggro":
                if (tick == 1)
                {
                    // Two runners cross. The zombie should switch before either runner fires.
                    submit(new MoveCommand(1, 1, [1], new Vector2(75.5f, 82.5f), Kind: UnitOrderKind.ForceMove));
                    submit(new MoveCommand(1, 2, [2], new Vector2(53.5f, 82.5f), Kind: UnitOrderKind.ForceMove));
                }
                if (tick == 12) submit(new StopCommand(1, 3, soldiers));
                break;
            case "coop":
                int id = world.Units.Values.First(u => u.CanControl(2)).Id;
                var gate = new Vector2I(59, 65);
                if (tick == 1)
                {
                    var target = new Vector2(65, 65);
                    submit(new MoveCommand(2, 1, [id], target));
                    submit(new MoveCommand(2, 2, [id], target + Vector2.Down, true, UnitOrderKind.ForceMove));
                    submit(new MoveCommand(2, 3, [id], target + Vector2.Right, true, UnitOrderKind.AttackMove));
                    submit(new StopCommand(2, 3, [id])); // Duplicate must not clear the queue.
                    var wall = new BuildCommand(2, 4, BuildAction.Place, BuildingKind.Wall, new Vector2I(82, 82));
                    submit(wall);
                    submit(wall with { PlayerId = 1, Sequence = 1 });
                }
                if (tick == 2)
                {
                    submit(new MoveCommand(2, 5, [id], (Vector2)gate + Vector2.One / 2));
                    submit(new ReadyCommand(2, 6, 1));
                }
                if (tick == 20) submit(new StopCommand(2, 7, [id]));
                if (tick == 21) edit(gate, TerrainEdit.BuildBridge);
                if (tick == 22) submit(new ReadyCommand(1, 2, 1));
                break;
            default:
                throw new ArgumentException($"Unknown replay scenario: {name}", nameof(name));
        }
    }

    internal static void Check(string name, UnitWorld world, TestMap map)
    {
        int soldiers = world.Units.Values.Count(u => !u.IsZombie);
        int zombies = world.Units.Values.Count(u => u.IsZombie);
        if (world.Units.Values.Any(u => !map.IsWalkable((Vector2I)u.Position, friendly: !u.IsZombie)))
            throw new Exception($"{name}: unit ended on blocked terrain");
        switch (name)
        {
            case "traps":
                foreach (var kind in new[] { BuildingKind.WoodenTrap, BuildingKind.IronTrap })
                    if (!world.Buildings.Values.Any(b => b.Definition.Kind == kind && b.Health < b.Definition.MaxHealth))
                        throw new Exception($"traps: assault did not trigger {kind}");
                break;
            case "fort":
                if (world.Units.Values.Count(u => u.Garrisoned) != 3 ||
                    world.Units[world.Units.Keys.Min()].GarrisonId != 0 || world.BaseHealth != 5000)
                    throw new Exception("fort: repair, four-place garrison or exit diverged");
                break;
            case "abilities":
                if (!world.Units[7].Veteran || world.Units.Values.Any(u => u.Burning) ||
                    world.Units[2].HealthHundredths <= 10600)
                    throw new Exception("abilities: promotion, burn expiry or passive healing");
                break;
            case "vault":
                if (world.Units[2].HealthHundredths != 10200 || world.Buildings.Count != 2 ||
                    world.Buildings.Values.Any(b => b.Health != b.Definition.MaxHealth))
                    throw new Exception("vault: expected a melee hit on the guard and intact walls");
                break;
            case "acid":
                // The second impact lands before regeneration and restarts its delay.
                if (world.Tick != Duration(name) || world.Units[2].HealthHundredths != 9000 ||
                    world.Units[2].RegenAtTick != 91 ||
                    world.Buildings[map.BuildingAt(new(72, 50))].Health != 300 ||
                    world.Buildings[map.BuildingAt(new(73, 50))].Health != 240 ||
                    world.AcidShots.Count != 0 || !world.Events.Any(e => e.Kind == CombatEventKind.AcidImpact &&
                        e.SourceId == 1 && e.TargetId == 0 && e.Amount == 30))
                    throw new Exception("acid: expected delayed splash and the second ground-locked impact");
                break;
            case "hearing":
                if (world.Units[3].Position.X <= 56 || world.Units[5].Position.X >= 30 ||
                    world.Units[3].State != ZombieState.Investigate || world.Units[5].State != ZombieState.Investigate ||
                    world.Units[4].State != ZombieState.Wander || world.Units[6].State != ZombieState.Wander)
                    throw new Exception("hearing: only behemoths should approach the two noise sources");
                break;
            case "sweep":
                var routeGiant = world.Units.Values.Single(u => u.Definition.Type == UnitType.Giant && u.Id != 1);
                var hq = world.Buildings[world.BaseId];
                bool reachedHq = hq.Health < hq.Definition.MaxHealth ||
                    (routeGiant.TargetId == hq.Id && routeGiant.State == ZombieState.Windup);
                if (world.Tick != Duration(name) || !world.CanStandWide(routeGiant.Position) ||
                    map.TerrainVersion < 1 || map[new Vector2I(44, 32)] != Terrain.Rock || !reachedHq)
                    throw new Exception("sweep: giant entered the one-cell passage or ended off its wide route");
                break;
            case "orders":
                if (soldiers != 100 || zombies != 0 || world.Points(1) != 495)
                    throw new Exception($"orders: population/tick mismatch soldiers={soldiers} zombies={zombies} tick={world.Tick}");
                if (world.Buildings.Count != 0 || map.TerrainVersion != 5 || map[new Vector2I(59, 66)] != Terrain.Water ||
                    map[new Vector2I(40, 31)] != Terrain.Grass || map[new Vector2I(44, 32)] != Terrain.Grass)
                    throw new Exception("orders: construction/demolition or terrain edits did not resolve");
                break;
            case "aggro":
                if (soldiers != 2 || zombies != 0)
                    throw new Exception($"aggro: soldiers={soldiers} zombies={zombies}");
                break;
            case "coop":
                var unit = world.Units.Values.First(u => u.CanControl(2));
                if (unit.Destination.HasValue || map[new Vector2I(59, 65)] != Terrain.Bridge ||
                    world.Phase != DefensePhase.Fighting || world.TotalSpawned != 50 ||
                    world.Points(2) != 795 || world.Points(1) != 800)
                    throw new Exception("coop: stopped order, build race or ready command");
                break;
            case "grid":
                if (world.Tick != Duration(name) || !world.Buildings.Values.Any(b =>
                        b.OwnerId == 2 && b.Definition.Kind == BuildingKind.Tent && b.Complete && b.Powered))
                    throw new Exception("grid: second player's tent did not finish after reconnection");
                break;
            case "industry":
                if (world.Tick != Duration(name) || world.Economy(1) is not
                    { WoodUpkeep: 10, OilUpkeep: 1, OilRate: 9, Population: 454 } ||
                    !world.Units.Values.Any(u => u.OwnerId == 1 && u.Definition.Type == UnitType.Flamer))
                    throw new Exception($"industry: incomplete production chain {world.Economy(1)}");
                break;
            case "bank":
                if (world.Tick != Duration(name) || world.Economy(1) is not
                    { ActiveBanks: 1, BankGoldBonus: 40, MarketFoodSaved: 20 } ||
                    world.Economy(2) is not { BankCount: 0, BankGoldBonus: 2, MarketFoodSaved: 1 })
                    throw new Exception($"bank: coverage or ownership changed {world.Economy(1)} / {world.Economy(2)}");
                break;
            case "market":
                if (world.Tick != Duration(name) || world.Economy(2).ActiveMarkets != 0 ||
                    world.Economy(2).MarketFoodSaved != 1 || world.Economy(1).MarketFoodSaved != 20)
                    throw new Exception("market: food savings or market ownership changed");
                break;
            case "warehouse":
                if (world.Tick != Duration(name) || world.Economy(2).Capacity != 50 ||
                    world.Economy(2).Wood <= 50 || world.Economy(1).WoodRate != 10)
                    throw new Exception("warehouse: stale bonus or lost surplus after demolition");
                break;
            case "farm":
                if (world.Tick != Duration(name) || map.BuildingAt(new(89, 75)) != 0)
                    throw new Exception("farm: teammate's cancelled wall still occupies farmland");
                break;
            case "economy":
                var first = world.Economy(1);
                var second = world.Economy(2);
                if (world.Tick != Duration(name) || world.TotalSpawned < 50 || world.Wave < 1 ||
                    world.Buildings.Values.Count(b => b.Definition.Kind == BuildingKind.Fisher && b.Complete) != 2 ||
                    world.Buildings.Values.Count(b => b.Definition.Kind == BuildingKind.Barracks && b.Complete &&
                        b.RallyPoint.HasValue && b.Definition.SupportsRally) != 2 ||
                    world.Units.Values.Count(u => !u.IsZombie && u.OwnerId == 1 && u.Definition.Type == UnitType.Ranger) < 5 ||
                    world.Units.Values.Count(u => !u.IsZombie && u.OwnerId == 2 && u.Definition.Type == UnitType.Ranger) < 5 ||
                    first.Gold < 0 || second.Gold < 0 || first.Wood > EconomyRules.Capacity || second.Wood > EconomyRules.Capacity)
                    throw new Exception($"economy: chain/first wave mismatch tick={world.Tick} wave={world.Wave} spawned={world.TotalSpawned} gold={first.Gold}/{second.Gold}");
                break;
            case "roam":
                if (zombies != 1000 || !world.Units.Values.Any(u => u.State == ZombieState.Wander && u.NextWanderTick > world.Tick))
                    throw new Exception("roam: missing wander decisions");
                break;
            case "horde":
                if (world.Tick != Duration(name) || world.AssaultCount != zombies || zombies is <= 0 or >= 10000 ||
                    world.BaseHealth <= 0 || !world.Units.Values.Any(u => u.State == ZombieState.Assault && u.Position != u.PreviousPosition))
                    throw new Exception($"horde: troops={soldiers} zombies={zombies} tick={world.Tick} hp={world.BaseHealth}");
                break;
            default:
                throw new ArgumentException($"Unknown replay scenario: {name}", nameof(name));
        }
    }

    internal static int Duration(string name) => name switch
    {
        "orders" => 400,
        "coop" => 40,
        "aggro" => 160,
        "roam" => 120,
        "horde" => 120,
        "abilities" => 160,
        "vault" => 11,
        "acid" => 51,
        "hearing" => 8,
        "sweep" => 480,
        "grid" => 1800,
        "fort" => 520,
        "traps" => 240,
        "economy" => EconomyReady + 400,
        "farm" => FarmComplete + 20,
        "warehouse" => WarehouseComplete + 6 * EconomyRules.Period,
        "market" => MarketComplete + EconomyRules.HarvestPeriod,
        "bank" => BankComplete + EconomyRules.Period,
        "industry" => 95 * EconomyRules.Period,
        _ => throw new ArgumentException($"Unknown replay scenario: {name}", nameof(name))
    };

    // P2 relies on P1's relay. Dismantle it mid-build, then connect the site again.
    internal static BuildCommand? GridCommand(UnitWorld world) => world.Tick switch
    {
        600 or 1200 => new(1, world.Tick, BuildAction.Place, BuildingKind.Relay, new(70, 73)),
        1010 => new(2, world.Tick, BuildAction.Place, BuildingKind.Tent, new(70, 78)),
        1110 => new(1, world.Tick, BuildAction.Demolish, BuildingId:
            world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Relay).Id),
        _ => null
    };

    internal static void ObserveGrid(UnitWorld world)
    {
        bool connected = world.Tick is >= 1000 and <= 1110 or >= 1600;
        if (world.IsPowered(new(70, 78)) != connected)
            throw new Exception($"grid: stale relay coverage at {world.Tick}");
        if (world.Tick <= 1010) return;
        var tent = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Tent);
        if (tent.Powered != connected || world.Tick is > 1110 and <= 1600 && tent.ProgressTicks != 100)
            throw new Exception($"grid: disconnected construction at {world.Tick}");
    }

    internal static void Observe(string name, UnitWorld world)
    {
        if (name == "orders" && world.Tick == 1 &&
            (!world.Units[1].Orders.TryPeek(out var attack) || attack.Kind != UnitOrderKind.AttackUnit ||
             attack.TargetUnitId != 101))
            throw new Exception("orders: AttackUnit target ID was lost on the first replay step");
        if (name == "grid") ObserveGrid(world);
        if (name == "fort" && (world.Tick == 99 && world.BaseHealth != 4800 ||
            world.Tick == 100 && world.BaseHealth != 5000 ||
            world.Tick == 459 && world.Units.Values.Count(unit => unit.Garrisoned) != 4))
            throw new Exception($"fort: unexpected repair or garrison at {world.Tick}");
        if (name == "bank" && world.Tick is BankComplete - 1 or BankComplete)
        {
            bool active = world.Tick == BankComplete;
            var balance = world.Economy(1);
            if (balance.BankCount != 1 || balance.BankGoldBonus != (active ? 40 : 0) ||
                world.Economy(2).BankGoldBonus != (active ? 2 : 0))
                throw new Exception($"bank: wrong activation tick at {world.Tick}: {balance}");
        }
        if (name == "market" && world.Tick is MarketComplete or MarketComplete + 1)
        {
            var balance = world.Economy(1);
            bool traded = world.Tick > MarketComplete;
            if (balance.ActiveMarkets != 1 || balance.Wood != (traded ? 25 : 30) ||
                balance.Stone != (traded ? 20 : 15) || balance.Iron != 50)
                throw new Exception($"market: wrong quantities at {world.Tick}: {balance}");
        }
        if (name == "warehouse" && world.Tick is WarehouseStart + 1 or WarehouseComplete)
        {
            bool active = world.Tick == WarehouseComplete;
            var farm = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Farm);
            if (world.Economy(1).Capacity != 50 || world.Economy(2).Capacity != (active ? 100 : 50) ||
                world.Economy(1).WoodRate != (active ? 12 : 10) ||
                world.EffectiveHarvest(farm).Food != (active ? 72 : 60))
                throw new Exception($"warehouse: teammate coverage or storage diverged at {world.Tick}");
        }
        if (name == "farm" && world.Tick >= FarmComplete)
        {
            var farm = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Farm);
            // Two iron deposits in the north-east corner. Derived yield is not on the wire.
            int expected = world.Tick - FarmComplete is >= 10 and < 20 ? 58 : 60;
            if (!farm.Complete || farm.Harvest.Food != expected)
                throw new Exception($"farm: expected {expected} food at {world.Tick}, got {farm.Harvest.Food}");
        }
        int lastSequence = 0;
        foreach (var e in world.Events)
        {
            if (e.Tick != world.Tick || e.Sequence <= lastSequence)
                throw new Exception($"{name}: combat events are not ordered at tick {world.Tick}");
            lastSequence = e.Sequence;
        }
        if (name == "vault" && world.Tick <= UnitWorld.VaultTicks && world.Units[1].State != ZombieState.Vaulting)
            throw new Exception($"vault: missing windup at tick {world.Tick}");
        if (name == "vault" && world.Tick == 6 &&
            ((Vector2I)world.Units[1].Position != new Vector2I(23, 10) || world.Units[1].TargetId != 2 ||
             world.Units[1].Position.DistanceTo(world.Units[2].Position) < 0.4f))
            throw new Exception("vault: missed the landing beside the guard");
        if (name == "acid" && world.Tick == 1 &&
            (!world.Events.Any(e => e.Kind == CombatEventKind.AcidLaunch && e.SourceId == 1 &&
                e.TargetId == 2 && e.Amount == 30) || world.AcidShots.Count != 1))
            throw new Exception("acid: first launch/flight snapshot missing");
        if (name == "acid" && world.Tick == 11 &&
            (!world.Events.Any(e => e.Kind == CombatEventKind.AcidImpact && e.TargetId == 0 && e.Amount == 30) ||
             world.Units[2].HealthHundredths != 10500))
            throw new Exception("acid: first impact timing or poison resistance");
        if (name == "acid" && world.Tick == 41 &&
            !world.Events.Any(e => e.Kind == CombatEventKind.AcidLaunch && e.SourceId == 1))
            throw new Exception("acid: cooldown missed the exact 40-tick interval");
        if (name == "hearing" && world.Tick == 1 &&
            (!world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == 1) ||
             world.Units[3].Investigation != null || world.Units[5].Investigation != null))
            throw new Exception("hearing: gunfire or construction noise should remain unconsumed in its emission step");
        if (name == "hearing" && world.Tick == 2 &&
            (world.Units[3].Investigation is not Vector2 gunPoint || !gunPoint.IsEqualApprox(new Vector2(72.5f, 10.5f)) ||
             world.Units[4].Investigation != null || world.Units[5].Investigation is not Vector2 buildPoint ||
             !buildPoint.IsEqualApprox(new Vector2(10.5f, 10.5f)) || world.Units[6].Investigation != null))
            throw new Exception("hearing: following-step hearing failed or giant reacted");
        if (name == "sweep" && world.Tick == 6)
        {
            var sweep = world.Events.SingleOrDefault(e => e.Kind == CombatEventKind.Sweep && e.SourceId == 1);
            if (sweep.Kind != CombatEventKind.Sweep || sweep.TargetId != 2 ||
                sweep.From != new Vector2(60.5f, 15.5f) || sweep.To != world.Units[2].Position ||
                sweep.Amount != (int)UnitType.Giant || world.Units[3].Health == world.Units[3].Definition.MaxHealth)
                throw new Exception("sweep: replay missed the locked giant sweep or its infected collateral hit");
        }
        if (name == "abilities" && world.Tick == 1)
        {
            if (!world.Units[2].Burning || !world.Units[3].Burning || !world.Units[4].MeleeMode ||
                !world.Units[7].Veteran || world.Units[7].NextAttackTick != 45)
                throw new Exception("abilities: missed opening combat effects");
        }
        if (name == "abilities" && world.Tick == 61 && (world.Units[4].MeleeMode ||
            !world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == 4 && e.TargetId == 6 && e.Amount == 70)))
            throw new Exception($"abilities: rocket failed to switch back after three punches, next={world.Units[4].NextAttackTick}, target={world.Units[4].TargetId}, chubby={world.Units[6].Position}");
        if (name == "aggro")
        {
            if ((world.Tick == 1 && world.Units[3].TargetId != 2) || (world.Tick == 8 && world.Units[3].TargetId != 1))
                throw new Exception("aggro: expected nearest target switch");
            if ((world.Tick == 12 && !world.Events.Any(e => e.Kind == CombatEventKind.Shot)) ||
                (world.Tick == 13 && world.Units[4].State != ZombieState.Investigate))
                throw new Exception("aggro: no shot or missing noise investigation");
        }
        if (name == "coop")
        {
            var unit = world.Units.Values.First(u => u.CanControl(2));
            if (world.Tick == 1 && !unit.Orders.Select(o => o.Kind).SequenceEqual(
                new[] { UnitOrderKind.Move, UnitOrderKind.ForceMove, UnitOrderKind.AttackMove }))
                throw new Exception("coop: appended orders or duplicate");
            if (world.Tick == 19 && (!unit.Waiting || world.ReadyMask != 2))
                throw new Exception("coop: expected a waiting soldier and just one ready player");
        }
        if (name == "orders" && world.Tick == 1 && !world.Events.Any(e => e.Kind == CombatEventKind.Noise))
            throw new Exception("orders: construction did not produce noise");
        if (name == "economy" && world.Tick == EconomyReady + 1 &&
            (world.Phase != DefensePhase.Fighting || world.Wave != 1 || world.Buildings.Values.Count(b => b.Definition.Kind == BuildingKind.Barracks && b.Complete) != 2))
            throw new Exception($"economy: incomplete expansion before wave one: phase={world.Phase} wave={world.Wave} " +
                $"barracks={world.Buildings.Values.Count(b => b.Definition.Kind == BuildingKind.Barracks && b.Complete)} " +
                $"P1={world.Economy(1)} P2={world.Economy(2)}");
    }

    private static void SpawnZombies(UnitWorld world, TestMap map, int count, bool assault, int seed)
    {
        var random = new Random(seed);
        for (int i = 0; i < count; i++)
        {
            Vector2 p;
            do
            {
                p = new Vector2(random.NextSingle() * (TestMap.Size - 1), random.NextSingle() * (TestMap.Size - 1));
            } while (!map.IsWalkable((Vector2I)p) || (assault &&
                (p.DistanceSquaredTo(new Vector2(70, 62)) < 19 * 19 ||
                 (p.X >= 92 && p.X < 103 && p.Y >= 90 && p.Y < 101))));
            world.SpawnZombie(p, assault);
        }
    }
}
