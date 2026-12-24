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
            TestNearest();
            TestSightBuckets();
            TestAttraction();
            TestKiting();
            TestWallBeforeTower();
            TestConstructionNoise();
            TestShotInvestigation();
            TestPursuit();
            TestCooldownAndDeath();
            TestTowerCompletion();
            TestOrders();
            GD.Print("ZD_COMBAT_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_COMBAT_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestNearest()
    {
        foreach (bool wave in new[] { false, true })
        {
            var world = new UnitWorld(new TestMap());
            var zombie = world.SpawnZombie(new Vector2(65.5f, 82.5f), wave);
            var first = world.Spawn(1, new Vector2(70.5f, 82.5f));
            world.Step();
            Check(zombie.TargetId == first.Id, "Did not immediately acquire nearby soldier");
            var closer = world.Spawn(2, new Vector2(65.5f, 82));
            world.Step();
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
        world.Step();
        Check(!world.Buildings.ContainsKey(wall.Id) && tower.Health == tower.Definition.MaxHealth,
            "Tower behind wall prevented an immediate melee attack");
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
            world.Step();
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
        var wave = world.SpawnZombie(new Vector2(47.5f, 80.5f), true);
        var runner = world.Spawn(1, new Vector2(43.5f, 80.5f));
        world.Enqueue(new MoveCommand(1, 1, [runner.Id], new Vector2(19.5f, 80.5f), Kind: UnitOrderKind.ForceMove));
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Wall, new Vector2I(56, 80)));
        for (int i = 0; i < 12; i++) world.Step();
        Check(wave.TargetId == runner.Id && wave.Position.X < 47 && wave.AssaultBaseId == world.BaseId,
            "Moving soldier could not lure wave away from base");
        for (int i = 0; i < 50 && wave.TargetId == runner.Id; i++) world.Step();
        var turn = wave.Position;
        Check(wave.State == ZombieState.Assault && wave.Investigation == null, "Wave investigated noise or last sighting");
        for (int i = 0; i < 8; i++) world.Step();
        Check(wave.Position.X > turn.X && wave.AssaultBaseId == world.BaseId, "Wave did not resume marching");
    }

    private static void TestPursuit()
    {
        var world = new UnitWorld(new TestMap());
        var zombie = world.SpawnZombie(new Vector2(66.5f, 82.5f));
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
}
