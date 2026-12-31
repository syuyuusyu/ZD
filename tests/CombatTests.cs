using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

// Deterministic, headless simulation checks. No scene or audio playback is required.
public partial class CombatTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override void _Ready()
    {
        try
        {
            TestShotAggroExpiry();
            TestShotAggroSourceDeath();
            TestShotAggroSourcesAndWalls();
            TestTowerShotAggro();
            TestNearest();
            TestSightBuckets();
            TestAttraction();
            TestKiting();
            TestZombieWindup();
            TestWallBeforeTower();
            TestGateBreach();
            TestConstructionNoise();
            TestShotInvestigation();
            TestPursuit();
            TestCooldownAndDeath();
            TestTrapDamageSlowAndRepair();
            TestTowerCompletion();
            TestOrders();
            TestAttackUnitOrder();
            TestPatrolEngagement();
            GD.Print("ZD_COMBAT_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_COMBAT_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static (UnitWorld World, Unit Zombie, Unit Shooter) StartRangedAttack()
    {
        var world = new UnitWorld(new TestMap());
        world.StartDefense();
        var zombie = world.SpawnZombie(new Vector2(64.5f, 59.5f), true, UnitType.Chubby);
        var shooter = world.Spawn(1, new Vector2(57.5f, 59.5f), UnitType.Sniper);

        world.Step();
        Check(zombie.TargetId == world.BaseId && world.Events.Any(e => e.Kind == CombatEventKind.Damage &&
            e.SourceId == shooter.Id && e.TargetId == zombie.Id), "Expected a sniper hit while pursuing the base");
        return (world, zombie, shooter);
    }

    private static void TestShotAggroExpiry()
    {
        var (world, zombie, shooter) = StartRangedAttack();
        int hitTick = world.Tick;
        Check(zombie.AggroSourceId == shooter.Id && zombie.AggroUntilTick == hitTick + UnitWorld.AggroTicks,
            "Shot did not set the source and exact 60-tick aggro deadline");
        world.Enqueue(new MoveCommand(1, 1, [shooter.Id], new Vector2(49.5f, 59.5f),
            Kind: UnitOrderKind.ForceMove));
        world.Step();
        Check(zombie.TargetId == shooter.Id,
            "Wave zombie did not retaliate against the soldier that last hit it from beyond three tiles");
        while (world.Tick < hitTick + UnitWorld.AggroTicks - 1) world.Step();
        Check(zombie.AggroSourceId == shooter.Id && zombie.TargetId == shooter.Id && zombie.Position.X < 60,
            "Shot aggro expired before 60 ticks");
        world.Step();
        Check(zombie.AggroSourceId == 0 && zombie.State == ZombieState.Assault && zombie.AssaultBaseId == world.BaseId,
            "Shot aggro did not expire exactly at 60 ticks");
    }

    private static void TestShotAggroSourceDeath()
    {
        var (world, zombie, shooter) = StartRangedAttack();
        world.Step();
        Check(zombie.TargetId == shooter.Id, "Could not establish aggro before source death");
        world.Destroy(shooter.Id);
        world.Step();
        Check(zombie.AggroSourceId == 0 && zombie.TargetId == world.BaseId,
            "Zombie retained aggro on a destroyed attacker");
    }

    private static void TestShotAggroSourcesAndWalls()
    {
        var (world, zombie, first) = StartRangedAttack();
        var last = world.Spawn(2, new Vector2(57.5f, 58.5f), UnitType.Sniper);
        world.Step();
        Check(zombie.TargetId == first.Id && zombie.AggroSourceId == last.Id &&
            zombie.AggroUntilTick == world.Tick + UnitWorld.AggroTicks,
            "Most recent hit did not replace the previous aggro source");
        world.Step();
        Check(zombie.TargetId == last.Id, "Zombie did not retaliate against the latest attacker");

        var blocked = new UnitWorld(new TestMap());
        blocked.StartDefense();
        blocked.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(60, 59)));
        var wallZombie = blocked.SpawnZombie(new Vector2(64.5f, 59.5f), true, UnitType.Chubby);
        var hiddenShooter = blocked.Spawn(1, new Vector2(57.5f, 59.5f), UnitType.Sniper);
        blocked.Step();
        var wall = blocked.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Wall);
        Check(blocked.Events.Any(e => e.Kind == CombatEventKind.Damage && e.SourceId == hiddenShooter.Id &&
                e.TargetId == wallZombie.Id), "Shooter did not hit through the low wall setup");
        blocked.Step();
        Check(wallZombie.TargetId == wall.Id && wallZombie.TargetId != hiddenShooter.Id,
            "Zombie targeted an attacker through a wall instead of attacking the wall first");
    }

    private static void TestTowerShotAggro()
    {
        var world = new UnitWorld(new TestMap());
        world.StartDefense();
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tower, new Vector2I(58, 58)));
        world.Step();
        var tower = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Tower);
        for (int i = 1; i < tower.Definition.BuildTicks; i++) world.Step();
        var zombie = world.SpawnZombie(new Vector2(64.5f, 59.5f), true, UnitType.Chubby);
        world.Step();
        Check(zombie.AggroSourceId == tower.Id, "Zombie did not record a tower as its last attacker");
        world.Step();
        Check(zombie.TargetId == tower.Id, "Zombie did not retaliate against the attacking tower");
    }

    private static void TestNearest()
    {
        foreach (bool wave in new[] { false, true })
        {
            var world = new UnitWorld(new TestMap());
            var zombie = world.SpawnZombie(new Vector2(65.5f, 82.5f), wave);
            var first = world.Spawn(1, new Vector2(67.5f, 82.5f));
            first.NextAttackTick = 10; // Isolate ordinary target ranking from retaliation.
            world.Step();
            Check(zombie.TargetId == first.Id, "Did not immediately acquire nearby soldier");
            var closer = world.Spawn(2, new Vector2(65.5f, 82));
            closer.NextAttackTick = 10;
            for (int i = 0; i < 6; i++) world.Step();
            Check(zombie.TargetId == closer.Id && closer.Health < closer.Definition.MaxHealth,
                "Retained distant target instead of attacking nearer soldier");
        }
    }

    private static void TestSightBuckets()
    {
        var world = new UnitWorld(new TestMap());
        var wall = new Vector2I(57, 80);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, wall));
        var zombie = world.SpawnZombie(new Vector2(64, 80.5f));
        world.Step();
        var site = world.Buildings.Values.Single();
        Check(zombie.TargetId == site.Id, "Missed a footprint exactly at sight range across a bucket edge");
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Cancel, BuildingId: site.Id));
        world.Enqueue(new BuildCommand(1, 3, BuildAction.Place, BuildingKind.Wall, wall));
        world.Step();
        Check(zombie.TargetId != site.Id && zombie.TargetId == world.Buildings.Values.Single().Id,
            "Stale building after replacement");
        var ally = world.Spawn(2, new Vector2(65, 80.5f));
        world.Step();
        Check(zombie.TargetId == ally.Id, "Soldier did not supersede a distant wall");
        world.Destroy(ally.Id);
        world.Spawn(1, new Vector2(84, 80.5f));
        world.Step();
        Check(zombie.TargetId == world.Buildings.Values.Single().Id, "Dead ally remained in target index");
    }

    private static void TestGateBreach()
    {
        var world = BuildingTestMap.Create(UnitRules.Default, out var map);
        var gate = new Vector2I(70, 29);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.WoodGate, gate,
            Direction: GateDirection.DiagonalDown));
        world.Step();
        var building = world.Buildings[map.BuildingAt(gate)];
        var zombie = world.SpawnZombie(new Vector2(68.5f, 28.5f), true);
        var endpoint = gate - Vector2I.One;
        Check(!new GridNavigation(map).Clear(new(69.5f, 29.5f), new(70.5f, 28.5f)) &&
            new GridNavigation(map, friendly: true).Clear(new(69.5f, 29.5f), new(70.5f, 28.5f)),
            "Diagonal gate allowed enemy corner cutting or blocked an ally");
        building.Health = zombie.Definition.Weapon.Damage;
        for (int i = 0; i <= zombie.Definition.Weapon.WindupTicks; i++)
        {
            world.Step();
            Check(zombie.Position.X < endpoint.X, "Zombie walked through a standing gate");
        }
        Check(!world.Buildings.ContainsKey(building.Id) && map.IsWalkable(endpoint) &&
            map.IsWalkable(gate) && map.IsWalkable(gate + Vector2I.One),
            "A strike at the far end of a gate did not clear all three cells");
    }

    private static void TestWallBeforeTower()
    {
        var world = new UnitWorld(new TestMap());
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(65, 82)));
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Tower, new Vector2I(66, 82)));
        world.Step();
        var wall = world.Buildings.Values.First();
        var tower = world.Buildings.Values.Last();
        var zombie = world.SpawnZombie(new Vector2(64.5f, 82.5f), true);
        wall.Health = zombie.Definition.Weapon.Damage;
        for (int i = 0; i <= zombie.Definition.Weapon.WindupTicks; i++) world.Step();
        Check(!world.Buildings.ContainsKey(wall.Id) && tower.Health == tower.Definition.MaxHealth,
            "Tower behind wall prevented a melee attack");
        for (int i = 0; i < zombie.Definition.Weapon.AttackTicks; i++) world.Step();
        Check(tower.Health < tower.Definition.MaxHealth, "Did not hit tower after breach");
    }

    private static void TestAttraction()
    {
        static (Unit Zombie, Unit Soldier, Building Wall) Encounter(float soldierX,
            Func<ZombieTarget, ZombieTarget, bool> prefer = null)
        {
            var world = new UnitWorld(new TestMap(), prefer);
            world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(65, 82)));
            world.Step();
            var zombie = world.SpawnZombie(new Vector2(64.5f, 82.5f));
            var soldier = world.Spawn(1, new Vector2(soldierX, 82.5f));
            soldier.NextAttackTick = 10;
            for (int i = 0; i <= zombie.Definition.Weapon.WindupTicks; i++) world.Step();
            return (zombie, soldier, world.Buildings.Values.Single());
        }
        var tie = Encounter(64);
        Check(tie.Soldier.Health < tie.Soldier.Definition.MaxHealth, "Equal distance did not favor soldier");
        var farther = Encounter(63.9f);
        Check(farther.Wall.Health < farther.Wall.Definition.MaxHealth, "Attraction overrode shorter distance");
        var alternate = Encounter(63.9f, (a, b) => a.Attraction > b.Attraction);
        Check(alternate.Zombie.TargetId == alternate.Soldier.Id, "Target preference not replaceable");

        var world = new UnitWorld(new TestMap());
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(65, 82)));
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Tower, new Vector2I(62, 82)));
        var attacker = world.SpawnZombie(new Vector2(64.5f, 82.5f));
        world.Step();
        Check(world.Buildings[attacker.TargetId].Definition.Kind == BuildingKind.Tower, "Tower and wall tie");
    }

    private static void TestKiting()
    {
        var world = new UnitWorld(new TestMap());
        world.StartDefense();
        var front = world.SpawnZombie(new Vector2(47.5f, 80.5f), true);
        var rear = world.SpawnZombie(new Vector2(48.5f, 80.5f), true);
        var runner = world.Spawn(1, new Vector2(45.5f, 80.5f));
        // Keep this lure from firing: this test covers the old three-tile wave rule.
        runner.NextAttackTick = 1000;
        world.Step();
        Check(front.TargetId == runner.Id && rear.TargetId == runner.Id, "Three-tile attraction boundary");
        world.Enqueue(new MoveCommand(1, 1, [runner.Id], new Vector2(19.5f, 80.5f), Kind: UnitOrderKind.ForceMove));
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Wall, new Vector2I(56, 80)));
        for (int i = 0; i < 12; i++) world.Step();
        Check(front.TargetId == runner.Id && front.Position.X < 47 && front.AssaultBaseId == world.BaseId,
            "Moving soldier could not lure the front of a wave");
        Check(rear.State == ZombieState.Assault && rear.TargetId == 0 && rear.Position.X > 48.5f,
            "Rear zombies continued following the group beyond three tiles");
        for (int i = 0; i < 50 && front.TargetId == runner.Id; i++) world.Step();
        var turn = front.Position;
        Check(front.State == ZombieState.Assault && front.Investigation == null, "Wave investigated noise or last sighting");
        for (int i = 0; i < 8; i++) world.Step();
        Check(front.Position.X > turn.X && front.AssaultBaseId == world.BaseId, "Wave did not resume marching");
    }

    private static void TestZombieWindup()
    {
        foreach (string action in new[] { "stay", "flee", "die" })
        {
            var world = new UnitWorld(new TestMap());
            var start = new Vector2(64.5f, 82.5f);
            var zombie = world.SpawnZombie(start, type: UnitType.Chubby);
            var target = world.Spawn(1, new Vector2(65, 82.5f));
            world.Step();
            Check(zombie.State == ZombieState.Windup && zombie.TargetId == target.Id &&
                target.Health == target.Definition.MaxHealth, "Melee damage on windup start");
            // A closer soldier appears during the swing. Never redirect that blow.
            var closer = world.Spawn(2, new Vector2(64.5f, 82.6f));
            if (action == "die") world.Destroy(target.Id);
            if (action == "flee")
                world.Enqueue(new MoveCommand(1, 1, [target.Id], new Vector2(75, 82.5f), Kind: UnitOrderKind.ForceMove));

            var hits = new List<int>();
            for (int tick = 2; tick <= 26; tick++)
            {
                world.Step();
                if (tick <= 6) Check(zombie.Position == start, "Moved before impact");
                if (tick < 6)
                    Check(zombie.State == ZombieState.Windup && (action == "die" || zombie.TargetId == target.Id),
                        "Interrupted windup or switched target");
                if (tick == 6) Check(zombie.TargetId == closer.Id, "Did not resume nearest targeting on impact");
                foreach (var e in world.Events.Where(e => e.Kind == CombatEventKind.Damage && e.SourceId == zombie.Id))
                {
                    Check(e.TargetId == (tick == 6 ? target.Id : closer.Id), "Melee damage redirected");
                    hits.Add(tick);
                }
            }
            Check(hits.SequenceEqual(action == "stay" ? new[] { 6, 26 } : new[] { 26 }),
                $"Melee timing or cooldown after {action}: {string.Join(",", hits)}");
        }
    }

    private static void TestPursuit()
    {
        var world = new UnitWorld(new TestMap());
        var zombie = world.SpawnZombie(new Vector2(66.5f, 82.5f), type: UnitType.Chubby);
        world.Step();
        Check(zombie.State == ZombieState.Wander && zombie.TargetId == 0 && !zombie.CanControl(0), "Idle zombie controllable");
        var soldier = world.Spawn(1, new Vector2(68.5f, 82.5f));
        world.Step();
        Check(zombie.State == ZombieState.Chase && zombie.TargetId == soldier.Id, "Did not chase visible soldier");
        for (int i = 0; i < 30 && zombie.State != ZombieState.Attack; i++) world.Step();
        Check(zombie.State == ZombieState.Attack && soldier.Health < soldier.Definition.MaxHealth,
            "Melee did not damage soldier");
        var start = zombie.Position;
        world.Destroy(soldier.Id);
        world.Step();
        Check(zombie.TargetId == 0 && zombie.State == ZombieState.Wander && zombie.Investigation == null,
            "Map zombie retained a lost target");
        for (int i = 0; i < 20; i++) world.Step();
        Check(zombie.State == ZombieState.Wander && zombie.Position.DistanceTo(start) > 0.2f, "Did not resume roaming");
    }

    private static void TestShotInvestigation()
    {
        var world = new UnitWorld(new TestMap());
        var soldier = world.Spawn(1, new Vector2(64.5f, 82.5f));
        world.SpawnZombie(new Vector2(69.5f, 82.5f));
        var listener = world.SpawnZombie(new Vector2(77.5f, 82.5f));
        var wave = world.SpawnZombie(new Vector2(77.5f, 83.5f), true);
        world.Step();
        var shot = world.Events.Single(e => e.Kind == CombatEventKind.Noise && e.SourceId == soldier.Id);
        Check(!listener.Investigation.HasValue, "Noise consumed in its emission tick");
        world.Enqueue(new MoveCommand(1, 1, [soldier.Id], new Vector2(57.5f, 82.5f),
            Kind: UnitOrderKind.ForceMove));
        world.Step();
        Check(listener.Investigation.HasValue && listener.Investigation.Value.IsEqualApprox(shot.From),
            "Listener did not investigate the shot's recorded position");
        Check(wave.State == ZombieState.Assault && wave.Investigation == null, "Wave followed gunfire");
        for (int i = 0; i < 10; i++) world.Step();
        Check(listener.Investigation.HasValue && listener.Investigation.Value.IsEqualApprox(shot.From),
            "Listener tracked the moving source");
    }

    private static void TestConstructionNoise()
    {
        var world = new UnitWorld(new TestMap());
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(64, 82)));
        world.Step();
        var site = world.Buildings.Values.Single();
        var noise = world.Events.Single(e => e.Kind == CombatEventKind.Noise && e.SourceId == site.Id);
        Check(noise.Amount > 0, "Construction noise has no range");
        var zombie = world.SpawnZombie(noise.From + new Vector2(9, 0));

        world.Enqueue(new BuildCommand(1, 2, BuildAction.Pause, BuildingId: site.Id));
        int progress = site.ProgressTicks;
        for (int i = 0; i < 25; i++)
        {
            world.Step();
            Check(!world.Events.Any(e => e.Kind == CombatEventKind.Noise && e.SourceId == site.Id),
                "Paused site emitted noise");
        }
        Check(site.ProgressTicks == progress, "Paused site advanced");
        world.Enqueue(new BuildCommand(1, 3, BuildAction.Resume, BuildingId: site.Id));
        world.Step();
        Check(world.Events.Any(e => e.Kind == CombatEventKind.Noise && e.SourceId == site.Id),
            "Resumed site did not emit noise");
        var resumed = world.Events.First(e => e.Kind == CombatEventKind.Noise && e.SourceId == site.Id);
        world.Enqueue(new BuildCommand(1, 4, BuildAction.Cancel, BuildingId: site.Id));
        world.Step();
        Check(!world.Buildings.ContainsKey(site.Id), "Cancelled site still exists");
        Check(zombie.Investigation.HasValue && zombie.Investigation.Value.IsEqualApprox(resumed.From),
            "Zombie did not investigate the recorded location after source disappeared");
        Check(!world.Events.Any(e => e.Kind == CombatEventKind.Noise && e.SourceId == site.Id),
            "Cancelled site emitted noise");
    }

    private static void TestCooldownAndDeath()
    {
        var world = new UnitWorld(new TestMap());
        var soldier = world.Spawn(1, new Vector2(64.5f, 82.5f));
        var ally = world.Spawn(2, new Vector2(65.5f, 82.5f));
        var zombie = world.SpawnZombie(new Vector2(69.5f, 82.5f));
        var shots = new List<int>();
        int deaths = 0, damage = 0, noises = 0;
        for (int i = 0; i < 80; i++)
        {
            world.Step();
            int last = -1;
            foreach (var e in world.Events)
            {
                Check(e.Tick == world.Tick && e.Sequence > last, "Events out of order");
                last = e.Sequence;
                if (e.Kind == CombatEventKind.Shot && e.SourceId == soldier.Id) shots.Add(e.Tick);
                if (e.Kind == CombatEventKind.Noise && e.SourceId == soldier.Id) noises++;
                if (e.Kind == CombatEventKind.Damage && e.TargetId == zombie.Id) damage += e.Amount;
                if (e.Kind == CombatEventKind.Death && e.TargetId == zombie.Id) deaths++;
            }
        }
        Check(shots.Count >= 2 && shots.Zip(shots.Skip(1), (a, b) => b - a).All(delta => delta >= 10),
            "Shot cooldown violated");
        Check(noises == shots.Count, "Shot noise missing");
        Check(deaths == 1 && damage == zombie.Definition.MaxHealth && world.ZombieCount == 0,
            "Death or damage accounting");
        Check(ally.Health == ally.Definition.MaxHealth, "Friendly unit was damaged");
        Check(soldier.TargetId != zombie.Id && ally.TargetId != zombie.Id, "Dead target retained");
    }

    private static void TestTrapDamageSlowAndRepair()
    {
        var world = BuildingTestMap.CreateEconomy(EconomyMatch.WideGrid, out var map);
        world.SetFreeBuild(true);
        world.FillDeveloperStock();
        var woodCell = new Vector2I(68, 46);
        var ironCell = woodCell + Vector2I.Right;
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.WoodenTrap, woodCell));
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.IronTrap, ironCell));
        world.Step();
        var wood = world.Buildings[map.TrapAt(woodCell)];
        var iron = world.Buildings[map.TrapAt(ironCell)];
        wood.ProgressTicks = wood.Definition.BuildTicks - 1;
        world.Step();

        // Spawn just before the pulse so construction noise cannot draw the test subjects off the tile.
        void BeforePulse()
        {
            while ((world.Tick + 1) % BuildingDefinition.TrapInterval != 0) world.Step();
        }
        BeforePulse();
        wood.Powered = false;
        var a = world.SpawnZombie(wood.Center);
        var b = world.SpawnZombie(iron.Center);
        int health = a.Health;
        world.Step();
        Check(a.Health == health && b.Health == health && wood.Health == wood.Definition.MaxHealth,
            "Unpowered or unfinished traps triggered");
        world.Destroy(a.Id);
        world.Destroy(b.Id);

        wood.Powered = true;
        iron.ProgressTicks = iron.Definition.BuildTicks - 1;
        BeforePulse();
        a = world.SpawnZombie(wood.Center);
        b = world.SpawnZombie(wood.Center);
        var c = world.SpawnZombie(iron.Center);
        world.Step();
        int woodHit = a.Definition.Defense.DamageHundredths(8, DamageType.Physical);
        int ironHit = c.Definition.Defense.DamageHundredths(16, DamageType.Physical);
        Check(a.HealthHundredths == health * 100 - woodHit && b.HealthHundredths == a.HealthHundredths &&
            c.HealthHundredths == health * 100 - ironHit &&
            wood.Health == wood.Definition.MaxHealth - 2 && iron.Health == iron.Definition.MaxHealth - 1 &&
            a.TargetId != wood.Id && c.TargetId != iron.Id,
            $"Trap pulse hit for {health - a.Health}/{health - b.Health}/{health - c.Health}, durability {wood.Health}/{iron.Health}");
        world.Destroy(a.Id);
        world.Destroy(b.Id);
        world.Destroy(c.Id);
        Check(wood.RepairAllowedTick == world.Tick + UnitWorld.TicksPerSecond * 5 &&
            world.CheckManagement(1, wood, BuildAction.Repair) == CommandResult.RepairCooldown,
            "A trap could be repaired before its combat cooldown ended");
        while (world.Tick < wood.RepairAllowedTick) world.Step();
        world.Enqueue(new BuildCommand(1, 3, BuildAction.Repair, BuildingId: wood.Id));
        world.Step();
        Check(wood.Health == wood.Definition.MaxHealth && wood.RepairAllowedTick == 0,
            "Repair did not restore trap durability");

        var woodMover = world.SpawnZombie(wood.Center, assault: true);
        var ironMover = world.SpawnZombie(iron.Center, assault: true);
        for (int i = 0; i < 3; i++) world.Step();
        float woodDistance = wood.Center.DistanceTo(woodMover.Position);
        float ironDistance = iron.Center.DistanceTo(ironMover.Position);
        Check(ironDistance > 0 && ironDistance < woodDistance * 0.85f,
            $"Iron trap did not slow a walking zombie more strongly than wood ({woodDistance} vs {ironDistance})");
        world.Destroy(woodMover.Id);
        world.Destroy(ironMover.Id);

        BeforePulse();
        int version = map.Version;
        wood.Health = 1;
        var ally = world.Spawn(1, wood.Center);
        ally.NextAttackTick = int.MaxValue;
        a = world.SpawnZombie(wood.Center);
        b = world.SpawnZombie(wood.Center);
        a.Health = b.Health = 1;
        world.Step();
        Check(ally.Health == ally.Definition.MaxHealth && !world.Units.ContainsKey(a.Id) && b.Health == 1 &&
            !world.Buildings.ContainsKey(wood.Id) && map.BuildingAt(woodCell) == 0 && map.Version == version,
            "The last point of durability must hit only the first zombie and immediately clear the trap");
    }

    private static void TestTowerCompletion()
    {
        var world = new UnitWorld(new TestMap());
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tower, new Vector2I(64, 82)));
        world.Step();
        var tower = world.Buildings.Values.Single();
        for (int i = 1; i < tower.Definition.BuildTicks - 2; i++) world.Step();
        world.SpawnZombie(new Vector2(70.5f, 82.5f));
        bool fired = false;
        while (!tower.Complete)
        {
            world.Step();
            bool shot = world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == tower.Id);
            Check(!shot || tower.Complete, "Unfinished tower fired");
            fired |= shot;
        }
        for (int i = 0; i < 15 && !fired; i++)
        {
            world.Step();
            fired = world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == tower.Id);
        }
        Check(fired, "Completed tower did not fire");
    }

    private static void TestOrders()
    {
        var world = new UnitWorld(new TestMap());
        var soldier = world.Spawn(1, new Vector2(64.5f, 82.5f));
        var other = world.Spawn(2, new Vector2(62.5f, 82.5f));
        var zombie = world.SpawnZombie(new Vector2(69.5f, 82.5f));
        var target = new Vector2(75.5f, 82.5f);
        var next = new Vector2(78.5f, 82.5f);
        world.Enqueue(new MoveCommand(1, 1, [soldier.Id], target, Kind: UnitOrderKind.ForceMove));
        for (int i = 0; i < 3; i++)
        {
            world.Step();
            Check(!world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == soldier.Id),
                "Forced movement engaged enemy");
        }
        world.Enqueue(new MoveCommand(1, 2, [soldier.Id], target, Kind: UnitOrderKind.AttackMove));
        world.Enqueue(new MoveCommand(1, 3, [soldier.Id], next, Append: true, Kind: UnitOrderKind.AttackMove));
        bool engaged = false;
        Vector2? engagementPosition = null;
        for (int i = 0; i < 100 && world.ZombieCount > 0; i++)
        {
            world.Step();
            if (world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == soldier.Id))
                engaged = true;
            if (soldier.TargetId == zombie.Id && world.ZombieCount > 0)
            {
                if (engagementPosition is Vector2 position)
                    Check(soldier.Position.IsEqualApprox(position), "Attack move did not pause while engaged");
                else engagementPosition = soldier.Position;
                Check(soldier.CurrentOrder == UnitOrderKind.AttackMove, "Engagement discarded current order");
            }
        }
        Check(engaged && engagementPosition.HasValue && world.ZombieCount == 0, "Attack move failed to engage");
        for (int i = 0; i < 250 && soldier.Destination.HasValue; i++) world.Step();
        Check(soldier.Position.DistanceTo(next) < 0.1f, "Attack move lost queued destination");

        var start = soldier.Position;
        world.SpawnZombie(start + new Vector2(4, 0));
        world.Enqueue(new HoldCommand(1, 4, [soldier.Id, other.Id]));
        bool heldShot = false;
        for (int i = 0; i < 40; i++)
        {
            world.Step();
            heldShot |= world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == soldier.Id);
        }
        Check(soldier.Holding && soldier.Position == start && heldShot, "Hold failed to fire in place");
        Check(!other.Holding, "Hold affected another player's unit");
    }

    private static void TestPatrolEngagement()
    {
        var world = new UnitWorld(new TestMap());
        var soldier = world.Spawn(1, new Vector2(60.5f, 82.5f), UnitType.Sniper);
        var zombie = world.SpawnZombie(new Vector2(65.5f, 82.5f));
        zombie.Health = 1;
        var patrolPoint = new Vector2(72.5f, 82.5f);
        world.Enqueue(new MoveCommand(1, 1, [soldier.Id], patrolPoint, Kind: UnitOrderKind.Patrol));

        bool engaged = false;
        for (int i = 0; i < 150 && world.ZombieCount > 0; i++)
        {
            world.Step();
            engaged |= soldier.TargetId == zombie.Id ||
                world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == soldier.Id && e.TargetId == zombie.Id);
            if (engaged)
                Check(soldier.CurrentOrder == UnitOrderKind.Patrol,
                    "Patrol engagement discarded the active patrol order");
        }
        Check(engaged && world.ZombieCount == 0,
            "A patrol unit did not automatically engage and defeat an encountered enemy");

        var positionAfterFight = soldier.Position;
        var destinationAfterFight = soldier.Destination;
        bool resumedPatrol = false;
        for (int i = 0; i < 120 && !resumedPatrol; i++)
        {
            world.Step();
            resumedPatrol = soldier.Position.DistanceTo(positionAfterFight) > 0.5f ||
                soldier.Destination is Vector2 destination && destinationAfterFight is Vector2 previous &&
                !destination.IsEqualApprox(previous);
        }
        Check(resumedPatrol && soldier.CurrentOrder == UnitOrderKind.Patrol && soldier.TargetId == 0,
            "The patrol did not resume its route after the encountered enemy was killed");
    }

    private static void TestAttackUnitOrder()
    {
        var world = new UnitWorld(new TestMap());
        var guard = world.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Sniper);
        world.SpawnZombie(new Vector2(67.5f, 82.5f), type: UnitType.Chubby);
        var target = world.SpawnZombie(new Vector2(70.5f, 82.5f), type: UnitType.Chubby);
        world.Enqueue(new MoveCommand(1, 1, [guard.Id], target.Position, Kind: UnitOrderKind.AttackUnit,
            TargetUnitId: target.Id));
        world.Step();
        Check(guard.Orders.TryPeek(out var order) && order.Kind == UnitOrderKind.AttackUnit &&
            order.TargetUnitId == target.Id, "AttackUnit did not retain the selected target ID");
        var shots = new List<CombatEvent>();
        shots.AddRange(world.Events.Where(e => e.Kind == CombatEventKind.Shot && e.SourceId == guard.Id));
        for (int i = 0; i < 12; i++)
        {
            world.Step();
            shots.AddRange(world.Events.Where(e => e.Kind == CombatEventKind.Shot && e.SourceId == guard.Id));
        }
        Check(shots.Count > 0 && shots.All(e => e.TargetId == target.Id),
            "AttackUnit fired at a different, nearer zombie");

        var pursuitWorld = new UnitWorld(new TestMap());
        var pursuer = pursuitWorld.Spawn(1, new Vector2(58.5f, 82.5f));
        var moving = pursuitWorld.SpawnZombie(new Vector2(76.5f, 82.5f));
        // Give the runner a nearby distraction so it moves across the pursuer's path.
        var bait = pursuitWorld.Spawn(2, new Vector2(76.5f, 85));
        bait.NextAttackTick = int.MaxValue;
        var clicked = moving.Position;
        pursuitWorld.Enqueue(new MoveCommand(1, 1, [pursuer.Id], clicked, Kind: UnitOrderKind.AttackUnit,
            TargetUnitId: moving.Id));
        float initialDistance = pursuer.Position.DistanceTo(moving.Position);
        for (int i = 0; i < 50; i++) pursuitWorld.Step();
        Check(pursuer.FormationCenter.DistanceTo(clicked) >= 1 && pursuer.FormationCenter.DistanceTo(moving.Position) < 1 &&
            pursuer.Orders.TryPeek(out var chase) &&
            chase.TargetUnitId == moving.Id && pursuer.Position.DistanceTo(moving.Position) < initialDistance,
            $"AttackUnit failed to track {moving.State} at {moving.Position} from {pursuer.Position}, " +
            $"aim {pursuer.FormationCenter}, slot {pursuer.Slot}, order {pursuer.CurrentOrder}");

        var fogWorld = new UnitWorld(new TestMap());
        var watcher = fogWorld.Spawn(1, new Vector2(20.5f, 20.5f));
        var observer = fogWorld.Spawn(1, new Vector2(64.5f, 82.5f));
        var hidden = fogWorld.SpawnZombie(new Vector2(68.5f, 82.5f));
        fogWorld.EnableFog();
        Check(fogWorld.Fog.IsVisible((Vector2I)hidden.Position), "Fog test target should start visible");
        fogWorld.Enqueue(new MoveCommand(1, 1, [watcher.Id], hidden.Position, Kind: UnitOrderKind.AttackUnit,
            TargetUnitId: hidden.Id));
        fogWorld.Step();
        fogWorld.Destroy(observer.Id);
        fogWorld.Step();
        Check(!fogWorld.Fog.IsVisible((Vector2I)hidden.Position) && watcher.CurrentOrder == null &&
            fogWorld.Units.ContainsKey(hidden.Id), "An unseen target did not terminate the AttackUnit order");
        fogWorld.Enqueue(new HoldCommand(1, 2, [watcher.Id]));
        fogWorld.Enqueue(new MoveCommand(1, 3, [watcher.Id], hidden.Position, Kind: UnitOrderKind.AttackUnit,
            TargetUnitId: hidden.Id));
        fogWorld.Step();
        Check(watcher.Holding && watcher.CurrentOrder == null, "A stale click on an unseen enemy replaced Hold");

        var invalidWorld = new UnitWorld(new TestMap());
        var alliedGuard = invalidWorld.Spawn(1, new Vector2(64.5f, 82.5f));
        var friendly = invalidWorld.Spawn(1, new Vector2(68.5f, 82.5f));
        invalidWorld.Enqueue(new MoveCommand(1, 1, [alliedGuard.Id], friendly.Position,
            Kind: UnitOrderKind.AttackUnit, TargetUnitId: friendly.Id));
        invalidWorld.Step();
        Check(alliedGuard.CurrentOrder == null, "AttackUnit accepted a friendly target");

        var deathWorld = new UnitWorld(new TestMap());
        var attacker = deathWorld.Spawn(1, new Vector2(64.5f, 82.5f));
        var doomed = deathWorld.SpawnZombie(new Vector2(68.5f, 82.5f));
        var afterDeath = new Vector2(75.5f, 82.5f);
        deathWorld.Enqueue(new MoveCommand(1, 1, [attacker.Id], doomed.Position,
            Kind: UnitOrderKind.AttackUnit, TargetUnitId: doomed.Id));
        deathWorld.Enqueue(new MoveCommand(1, 2, [attacker.Id], afterDeath, Append: true));
        deathWorld.Step();
        deathWorld.Destroy(doomed.Id);
        for (int i = 0; i < 180 && attacker.Destination != afterDeath; i++) deathWorld.Step();
        Check(attacker.Orders.Count == 1 && attacker.CurrentOrder == UnitOrderKind.Move &&
            attacker.Destination == afterDeath, "Target death did not advance to the Shift appended order");
    }
}
