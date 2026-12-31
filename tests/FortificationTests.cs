using Godot;
using System;
using System.IO;
using System.Linq;

public partial class FortificationTests : Node
{
    public override void _Ready()
    {
        try
        {
            RepairRules();
            RepairAllRules();
            GarrisonCommandsAndSnapshots();
            GarrisonFocus();
            RangeAndDestruction();
            FireThroughFortifications();
            DeveloperSaveReplay();
            LanRoundTrip();
            GD.Print("ZD_FORTIFICATION_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_FORTIFICATION_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void RepairRules()
    {
        var world = new UnitWorld(new TestMap());
        world.StartDefense();
        CommandResult? result = null;
        world.Resolved += (command, value) =>
        {
            if (command is BuildCommand { Action: BuildAction.Repair }) result = value;
        };

        world.Submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new(20, 20)));
        world.Step();
        var wall = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Wall);
        wall.Health = 120;
        Check(world.CheckManagement(1, wall, BuildAction.Repair) == CommandResult.Invalid,
            "Unfinished wall was repairable");
        while (!wall.Complete) world.Step();
        Check(world.CheckManagement(2, wall, BuildAction.Repair) == CommandResult.Forbidden,
            "Another player could repair this wall");
        wall.RepairAllowedTick = world.Tick + 2;
        int before = world.Points(1);
        world.Submit(new BuildCommand(1, 2, BuildAction.Repair, BuildingId: wall.Id));
        world.Step();
        Check(result == CommandResult.RepairCooldown && wall.Health == 120 && world.Points(1) == before,
            "Repair ignored the damage cooldown or charged on refusal");
        world.Step();

        var cost = world.RepairCost(wall);
        Check(cost.Gold == 2, $"Wall repair rounding changed: expected 2 points, got {cost.Gold}");
        world.Submit(new BuildCommand(1, 3, BuildAction.Repair, BuildingId: wall.Id));
        world.Step();
        Check(result == CommandResult.Success && wall.Health == wall.Definition.MaxHealth &&
            world.Points(1) == before - cost.Gold, "Repair did not restore health or charge the rounded cost");

        world.Submit(new BuildCommand(1, 4, BuildAction.Repair, BuildingId: wall.Id));
        world.Step();
        Check(result == CommandResult.Undamaged && world.Points(1) == before - cost.Gold,
            "Undamaged building accepted a paid repair");

        var economy = new UnitWorld(new TestMap());
        economy.StartDeveloperTrial();
        var hq = economy.Buildings[economy.BaseId];
        hq.Health -= 100;
        var stock = economy.Economy(1);
        Check(stock.Stone == 0 && economy.RepairCost(hq).Stone == 1,
            "Expected a headquarters repair with missing stone");
        economy.Submit(new BuildCommand(1, 1, BuildAction.Repair, BuildingId: hq.Id));
        economy.Step();
        var remaining = economy.Economy(1);
        Check(hq.Health == hq.Definition.MaxHealth - 100 && remaining.Gold == stock.Gold &&
            remaining.Wood == stock.Wood && remaining.Stone == 0, "Failed repair partially charged resources or healed");

        var home = new Building(1, 1, EconomyRules.Building(BuildingKind.Tent).Definition, new(20, 20));
        home.ProgressTicks = home.Definition.BuildTicks;
        home.Health--;
        home.Infected = true;
        Check(economy.CheckManagement(1, home, BuildAction.Repair) == CommandResult.Infected,
            "Repair bypassed disinfection");
        home.Infected = false;
        home.UpgradeTicks = 0;
        Check(economy.CheckManagement(1, home, BuildAction.Repair) == CommandResult.Upgrading,
            "Housing upgrade allowed concurrent repairs");

        var free = new UnitWorld(new TestMap());
        free.StartDeveloperTrial();
        free.SetFreeBuild(true);
        var freeBaseline = new UnitWorld(new TestMap());
        freeBaseline.StartDeveloperTrial();
        freeBaseline.SetFreeBuild(true);
        var headquarters = free.Buildings[free.BaseId];
        headquarters.Health -= 100;
        var baselineHeadquarters = freeBaseline.Buildings[freeBaseline.BaseId];
        baselineHeadquarters.Health -= 100;
        Check(free.RepairCost(headquarters) == default, "FreeBuild repair cost was not zero");
        free.Submit(new BuildCommand(1, 1, BuildAction.Repair, BuildingId: headquarters.Id));
        free.Step();
        freeBaseline.Step();
        Check(headquarters.Health == headquarters.Definition.MaxHealth &&
            free.Economy(1).Gold == freeBaseline.Economy(1).Gold,
            "FreeBuild repair charged resources or missed its target");
    }

    private static void RepairAllRules()
    {
        var world = NewDeveloperWorld();
        int sequence = 0;
        Building Place(BuildingKind kind, Vector2I origin)
        {
            world.Submit(new BuildCommand(1, ++sequence, BuildAction.Place, kind, origin));
            world.Step();
            return world.Buildings.Values.Single(b => b.Origin == origin && b.Definition.Kind == kind && b.Complete);
        }

        // Create the more expensive defenses and the technology buildings first to test sorting.
        var workshop = Place(BuildingKind.Workshop, new(46, 48));
        var wonder = Place(BuildingKind.CrystalPalace, new(52, 48));
        var tower = Place(BuildingKind.Tower, new(60, 48));
        var first = Place(BuildingKind.Wall, new(64, 48));
        var second = Place(BuildingKind.Wall, new(65, 48));
        var home = Place(BuildingKind.Tent, new(68, 48));
        world.SetFreeBuild(false);
        static bool Full(Building b) => b.Health == b.Definition.MaxHealth;
        var result = CommandResult.Invalid;
        world.BuildResolved += (_, value) => result = value;
        void Repair(Price stock, CommandResult expected = CommandResult.Success)
        {
            world.IndustryTestSetStock(stock);
            world.Submit(new BuildCommand(1, ++sequence, BuildAction.RepairAll));
            world.Step();
            Check(result == expected, $"RepairAll expected {expected}, received {result}");
        }

        first.Health -= 150; // 2 gold, 1 wood per wall
        second.Health -= 150;
        tower.Health -= 20; // 5 gold, 1 wood
        home.Health--; // 1 gold
        Repair(new Price(2, 1));
        Check(Full(first) && !Full(second) && !Full(tower) && !Full(home) &&
            world.Economy(1) is { Gold: 0, Wood: 0 }, "Defense priority or equal-cost ID order changed");
        world.Submit(new BuildCommand(1, sequence, BuildAction.RepairAll));
        world.Step();
        Check(result == CommandResult.Duplicate, "Repeated global repair was accepted");
        Repair(new Price(5, 1));
        Check(Full(second) && !Full(tower) && Full(home) && world.Economy(1) is { Gold: 2, Wood: 0 },
            "RepairAll did not prefer the cheaper wall and skip the unaffordable tower");

        home.Health -= 12; // 3 gold, more expensive than repairing the workshop
        workshop.Health--;
        wonder.Health--;
        tower.RepairAllowedTick = world.Tick + 5;
        Repair(new Price(3, 1, 1, 1));
        Check(Full(home) && !Full(workshop) && !Full(wonder), "Technology was repaired before housing");
        Repair(new Price(3, 2, 1, 1));
        Check(Full(workshop) && Full(wonder) && !Full(tower), "Technology or wonder repair failed");
        Repair(default, CommandResult.RepairCooldown);
        Repair(default, CommandResult.RepairCooldown);
        Repair(default, CommandResult.InsufficientResources);
        Repair(world.RepairCost(tower));
        Check(Full(tower) && tower.RepairAllowedTick == 0, "Repair missed a tower after its cooldown");
        Repair(default, CommandResult.Undamaged);
    }

    private static void GarrisonCommandsAndSnapshots()
    {
        var world = NewDeveloperWorld();
        int sequence = 1;
        var tower = PlaceLookout(world, new(73, 64), ref sequence);
        var first = world.Spawn(1, new(77.5f, 71.5f), UnitType.Soldier);
        var second = world.Spawn(1, new(77.5f, 73.5f), UnitType.Sniper);
        var ineligible = world.Spawn(1, new(76.5f, 70.5f), UnitType.Mutant);
        var replies = new System.Collections.Generic.List<CommandResult>();
        world.Resolved += (command, result) =>
        {
            if (command is GarrisonCommand) replies.Add(result);
        };

        world.Submit(new GarrisonCommand(1, sequence++, [first.Id, second.Id], tower.Id));
        world.Step();
        Check(replies.Last() == CommandResult.Success && first.GarrisonId == tower.Id &&
            second.GarrisonId == tower.Id && !first.Garrisoned && !second.Garrisoned,
            "Garrison command did not reserve units while they travelled");

        var travellingCopy = RestoreSnapshot(world);
        Check(travellingCopy.Units[first.Id].GarrisonId == tower.Id && !travellingCopy.Units[first.Id].Garrisoned &&
            travellingCopy.Units[second.Id].GarrisonId == tower.Id,
            "Snapshot lost an in-flight garrison order");

        world.Submit(new GarrisonCommand(2, 1, [first.Id], tower.Id));
        world.Step();
        Check(replies.Last() == CommandResult.Forbidden && first.GarrisonId == tower.Id,
            "Enemy player garrisoned a friendly lookout");
        world.Submit(new GarrisonCommand(1, sequence++, [ineligible.Id], tower.Id));
        world.Step();
        Check(replies.Last() == CommandResult.Invalid && ineligible.GarrisonId == 0,
            "A non-garrisonable unit entered the lookout");

        var third = world.Spawn(1, new(78.5f, 70.5f), UnitType.Ranger);
        var fourth = world.Spawn(1, new(78.5f, 74.5f), UnitType.RocketTrooper);
        var fifth = world.Spawn(1, new(77.5f, 69.5f), UnitType.Soldier);
        world.Submit(new GarrisonCommand(1, sequence++, [third.Id, fourth.Id, fifth.Id], tower.Id));
        world.Step();
        Check(replies.Last() == CommandResult.Success && third.GarrisonId == tower.Id &&
            fourth.GarrisonId == tower.Id && fifth.GarrisonId == 0,
            "Lookout capacity did not reserve exactly four eligible defenders");
        world.Submit(new GarrisonCommand(1, sequence++, [fifth.Id], tower.Id));
        world.Step();
        Check(replies.Last() == CommandResult.Limit, "Fifth reservation was not rejected");
        world.Submit(new StopCommand(1, sequence++, [third.Id, fourth.Id]));
        world.Step();
        Check(third.GarrisonId == 0 && fourth.GarrisonId == 0, "Stopped troops held slots");

        for (int i = 0; i < 240 && (!first.Garrisoned || !second.Garrisoned); i++) world.Step();
        Check(first.Garrisoned && second.Garrisoned && first.Position == tower.Center && second.Position == tower.Center,
            "Assigned defenders did not enter the lookout");
        var insideCopy = RestoreSnapshot(world);
        Check(insideCopy.Units[first.Id].Garrisoned && insideCopy.Units[first.Id].GarrisonId == tower.Id &&
            insideCopy.Units[second.Id].Garrisoned,
            "Snapshot lost occupants already inside the lookout");

        world.Submit(new MoveCommand(1, sequence++, [first.Id], new(83, 75)));
        world.Step();
        Check(first.GarrisonId == 0 && !first.Garrisoned,
            "A move order did not release a defender from its lookout");
        world.Submit(new BuildCommand(1, sequence, BuildAction.Demolish, BuildingId: tower.Id));
        world.Step();
        Check(!world.Buildings.ContainsKey(tower.Id) && second.GarrisonId == 0 && !second.Garrisoned,
            "Destroying a lookout did not release its remaining defender");
    }

    private static void GarrisonFocus()
    {
        var world = NewDeveloperWorld();
        world.Submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.WoodWatchtower, new(68, 32)));
        world.Step();
        var tower = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.WoodWatchtower);
        var soldier = world.Spawn(1, tower.Center);
        world.Submit(new GarrisonCommand(1, 2, [soldier.Id], tower.Id));
        world.Step();
        var target = world.SpawnZombie(tower.Center + Vector2.Up * (soldier.Weapon.AttackRange + 1));
        world.Submit(new MoveCommand(1, 3, [soldier.Id], target.Position, Kind: UnitOrderKind.AttackUnit,
            TargetUnitId: target.Id));
        world.Submit(new MoveCommand(1, 4, [soldier.Id], tower.Center + Vector2.Right * 4, Append: true));
        world.Step();
        Check(soldier.Garrisoned && target.Health < target.Definition.MaxHealth,
            "Focusing a target within the tower bonus lost the garrison or range bonus");
        var restored = RestoreSnapshot(world);
        var guard = restored.Units[soldier.Id];
        Check(guard.Garrisoned && guard.Orders.Count == 2 && guard.Orders.Peek().TargetUnitId == target.Id,
            "Snapshot lost a garrisoned focused attack or queued order");
        restored.Destroy(target.Id);
        restored.Step();
        Check(!guard.Garrisoned && guard.CurrentOrder == UnitOrderKind.Move,
            "Finishing a garrisoned attack discarded the queued move");
        var distant = world.SpawnZombie(tower.Center + Vector2.Down * (soldier.Weapon.AttackRange + 5));
        world.Submit(new MoveCommand(1, 5, [soldier.Id], distant.Position, Kind: UnitOrderKind.AttackUnit,
            TargetUnitId: distant.Id));
        world.Step();
        Check(!soldier.Garrisoned && soldier.Orders.Peek().TargetUnitId == distant.Id,
            "A garrisoned defender did not leave to pursue a distant target");
    }

    private static void RangeAndDestruction()
    {
        foreach (var kind in new[] { BuildingKind.WoodWatchtower, BuildingKind.StoneWatchtower })
        {
            var world = NewDeveloperWorld();
            world.Submit(new BuildCommand(1, 1, BuildAction.Place, kind, new(68, 32)));
            world.Step();
            var tower = world.Buildings.Values.Single(b => b.Definition.Kind == kind);
            var soldier = world.Spawn(1, tower.Center);
            world.Submit(new GarrisonCommand(1, 2, [soldier.Id], tower.Id));
            world.Step();
            Check(soldier.Garrisoned, "Unit already on tower tile could not deploy");
            int bonus = kind == BuildingKind.WoodWatchtower ? 2 : 3;
            float range = soldier.Weapon.AttackRange + bonus;
            var far = world.SpawnZombie(tower.Center + Vector2.Up * (range + 0.3f));
            world.Step();
            Check(far.Health == far.Definition.MaxHealth, "Garrison range exceeded");
            world.Destroy(far.Id);
            var near = world.SpawnZombie(tower.Center + Vector2.Up * (range - 0.3f));
            world.Step();
            Check(near.Health < near.Definition.MaxHealth, $"Missing {kind} range bonus");
            world.Destroy(near.Id);
            soldier.NextAttackTick = int.MaxValue;
            world.SpawnZombie(tower.Center + Vector2.Up);
            for (int i = 0; i < 100 && tower.Health == tower.Definition.MaxHealth; i++) world.Step();
            Check(tower.RepairAllowedTick == world.Tick + 100 && soldier.Health == soldier.Definition.MaxHealth,
                "A real hit did not restart the five-second repair lock or bypassed the tower");
            tower.Health = 1;
            for (int i = 0; i < 100 && world.Buildings.ContainsKey(tower.Id); i++) world.Step();
            Check(!world.Buildings.ContainsKey(tower.Id) && soldier.GarrisonId == 0 &&
                !soldier.Garrisoned && soldier.Health == soldier.Definition.MaxHealth,
                "Tower destruction damaged or stranded its occupant");
        }
    }

    private static void FireThroughFortifications()
    {
        foreach (int owner in new[] { 1, 2 })
        foreach (var kind in new[]
        {
            BuildingKind.Wall, BuildingKind.StoneWall, BuildingKind.WoodGate, BuildingKind.StoneGate,
            BuildingKind.WoodWatchtower, BuildingKind.StoneWatchtower, BuildingKind.Tower, BuildingKind.Barracks
        })
        {
            var world = NewDeveloperWorld();
            var origin = kind is BuildingKind.Tower or BuildingKind.Barracks ? new Vector2I(68, 28) : new Vector2I(68, 29);
            world.Submit(new BuildCommand(1, 1, BuildAction.Place, kind, origin));
            world.Step();
            Check(world.Buildings.Values.Any(b => b.Definition.Kind == kind && b.Complete), $"Could not place {kind}");
            var sniper = world.Spawn(owner, new(68.5f, 26.5f), UnitType.Sniper);
            var zombie = world.SpawnZombie(new(68.5f, 32.5f));
            world.Step();
            bool shot = world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == sniper.Id && e.TargetId == zombie.Id);
            Check(shot == (kind != BuildingKind.Barracks), $"Incorrect P{owner} line of fire across P1 {kind}");
        }

        foreach (var type in new[] { UnitType.Mutant, UnitType.Flamer })
        {
            bool AttacksAcross(bool wallPresent)
            {
                var world = NewDeveloperWorld();
                if (wallPresent)
                {
                    world.Submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new(68, 29)));
                    world.Step();
                }
                var attacker = world.Spawn(1, new(68.5f, 28.5f), type);
                var zombie = world.SpawnZombie(new(68.5f, 30.1f));
                zombie.State = ZombieState.Idle;
                zombie.NextWanderTick = int.MaxValue;
                zombie.Approach = zombie.Position;
                for (int i = 0; i < 8; i++)
                {
                    world.Step();
                    if (world.Events.Any(e => e.Kind == CombatEventKind.Shot &&
                        e.SourceId == attacker.Id && e.TargetId == zombie.Id)) return true;
                }
                return false;
            }
            Check(AttacksAcross(false), $"{type} test target is outside its attack range");
            Check(!AttacksAcross(true), $"{type} ignored the wall obstruction");
        }
    }

    private static void DeveloperSaveReplay()
    {
        var world = NewDeveloperWorld();
        world.Submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.WoodWatchtower, new(73, 64)));
        world.Step();
        var tower = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.WoodWatchtower);
        var guard = world.Spawn(1, new(72.5f, 64.5f), UnitType.Ranger);
        var headquarters = world.Buildings[world.BaseId];
        headquarters.Health -= 100;
        headquarters.RepairAllowedTick = world.Tick + 2;
        world.Submit(new GarrisonCommand(1, 2, [guard.Id], tower.Id));
        world.Step();
        Check(guard.GarrisonId == tower.Id && !guard.Garrisoned,
            "Replay fixture did not leave a defender travelling to a lookout");

        var restored = RestoreSnapshot(world);
        Check(restored.Buildings[headquarters.Id].RepairAllowedTick == headquarters.RepairAllowedTick &&
            restored.Units[guard.Id].GarrisonId == tower.Id && !restored.Units[guard.Id].Garrisoned,
            "Developer save lost repair cooldown or travelling garrison state");
        world.Step();
        restored.Step();
        world.Submit(new BuildCommand(1, 3, BuildAction.Repair, BuildingId: headquarters.Id));
        restored.Submit(new BuildCommand(1, 3, BuildAction.Repair, BuildingId: headquarters.Id));
        world.Step();
        restored.Step();
        Check(world.Buildings[headquarters.Id].Health == restored.Buildings[headquarters.Id].Health &&
            world.Units[guard.Id].Position == restored.Units[guard.Id].Position &&
            Snapshot(world).AsSpan().SequenceEqual(Snapshot(restored)),
            "Identical repair input after developer load diverged from the original timeline");
    }

    private static void LanRoundTrip()
    {
        IWorldCommand[] commands =
        [
            new GarrisonCommand(1, 17, [4, 8, 15], 27),
            new BuildCommand(1, 18, BuildAction.Repair, BuildingId: 27)
        ];
        foreach (var command in commands)
        {
            using var stream = new MemoryStream();
            using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
                LanCommands.Write(writer, command);
            stream.Position = 0;
            using var reader = new BinaryReader(stream);
            var decoded = LanCommands.ReadForPlayer(reader, command.PlayerId);
            bool same = (command, decoded) switch
            {
                (GarrisonCommand expected, GarrisonCommand actual) => expected.PlayerId == actual.PlayerId &&
                    expected.Sequence == actual.Sequence && expected.BuildingId == actual.BuildingId &&
                    expected.UnitIds.SequenceEqual(actual.UnitIds),
                (BuildCommand expected, BuildCommand actual) => expected == actual,
                _ => false
            };
            Check(same, $"LAN command roundtrip changed {command.GetType().Name}");
        }
    }

    private static Building PlaceLookout(UnitWorld world, Vector2I origin, ref int sequence)
    {
        world.Submit(new BuildCommand(1, sequence++, BuildAction.Place, BuildingKind.WoodWatchtower, origin));
        world.Step();
        var tower = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.WoodWatchtower);
        Check(tower.Complete, "Tower construction did not complete");
        return tower;
    }

    private static UnitWorld NewDeveloperWorld() => BuildingTestMap.Create(UnitRules.Default, out _);

    private static UnitWorld RestoreSnapshot(UnitWorld source) =>
        UnitWorld.LoadDeveloperState(source.SaveDeveloperState(), out _, buildingTrial: true);

    private static byte[] Snapshot(UnitWorld world)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        world.WriteSnapshot(writer);
        return stream.ToArray();
    }
}
