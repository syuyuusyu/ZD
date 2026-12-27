using Godot;
using System;
using System.IO;
using System.Linq;

// Coverage for the first real combat roster. These checks use the normal simulation API.
public partial class RosterTests : Node
{
    public override void _Ready()
    {
        try
        {
            TestDefinitions();
            TestSpawnValidation();
            TestArmor();
            TestDifferentZombieSight();
            TestShotNoiseAndDamage();
            TestNoiseBoundaries();
            TestWeaponRangeAndIntervals();
            TestDefenseRoster();
            TestSnapshot();
            GD.Print("ZD_ROSTER_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_ROSTER_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void TestDefinitions()
    {
        var ranger = UnitDefinition.For(UnitType.Ranger);
        var soldier = UnitDefinition.For(UnitType.Soldier);
        var sniper = UnitDefinition.For(UnitType.Sniper);
        var walker = UnitDefinition.For(UnitType.Walker);
        var runner = UnitDefinition.For(UnitType.Runner);
        var executive = UnitDefinition.For(UnitType.Executive);
        var chubby = UnitDefinition.For(UnitType.Chubby);
        Check(ranger != null && ranger.MaxHealth == 60 && ranger.MoveSpeed == 4 &&
              ranger.Weapon.Damage == 10 && ranger.Weapon.AttackTicks == 20 &&
              ranger.Weapon.AttackRange == 6 && ranger.Weapon.NoiseRadius == 6, "Ranger definition");
        Check(soldier != null && soldier.MaxHealth == 120 && soldier.MoveSpeed == 2.4f &&
              soldier.Weapon.Damage == 16 && soldier.Weapon.AttackTicks == 10 &&
              soldier.Weapon.AttackRange == 5 && soldier.Weapon.NoiseRadius == 16, "Soldier definition");
        Check(sniper != null && sniper.MaxHealth == 150 && sniper.MoveSpeed == 1.8f &&
              sniper.Weapon.Damage == 100 && sniper.Weapon.AttackTicks == 44 &&
              sniper.Weapon.AttackRange == 8 && sniper.Weapon.NoiseRadius == 24, "Sniper definition");
        Check(walker != null && walker.IsZombie && walker.MaxHealth == 35 && walker.MoveSpeed == 0.4f && walker.WalkSpeed == 0.13f &&
              walker.Weapon.Damage == 6 && walker.Weapon.AttackTicks == 20 && walker.Weapon.AttackRange == 0.5f,
            "Walker definition");
        Check(runner != null && runner.IsZombie && runner.MaxHealth == 45 && runner.MoveSpeed == 1.75f && runner.WalkSpeed == 0.3f &&
              runner.Weapon.Damage == 10 && runner.Weapon.AttackTicks == 20 && runner.Weapon.AttackRange == 0.6f,
            "Runner definition");
        Check(executive != null && executive.IsZombie && executive.MaxHealth == 80 &&
              executive.Weapon.Damage == 12 && executive.Weapon.AttackTicks == 16 &&
              executive.Weapon.AttackRange == 0.6f, "Executive definition");
        Check(chubby != null && chubby.IsZombie && chubby.MaxHealth == 500 && chubby.MoveSpeed == 1.75f && chubby.WalkSpeed == 0.3f &&
              chubby.Weapon.Damage == 40 && chubby.Weapon.AttackTicks == 20 &&
              chubby.Weapon.AttackRange == 0.7f, "Chubby definition");
        Check(new[] { walker, runner, executive, chubby }.All(z => z.Weapon.WindupTicks == 5),
            "Zombie melee windup duration");
        Check(UnitDefinition.For((UnitType)255) == null, "Unknown definition was registered");
    }

    private static void TestSpawnValidation()
    {
        var world = new UnitWorld(new TestMap());
        var walker = world.SpawnZombie(new Vector2(60.5f, 80.5f), type: UnitType.Walker);
        var mapRunner = world.SpawnZombie(new Vector2(61.5f, 80.5f));
        var waveRunner = world.SpawnZombie(new Vector2(62.5f, 80.5f), true);
        Check(!mapRunner.Assailant && waveRunner.Assailant && mapRunner.Definition == waveRunner.Definition,
            "Unit type and zombie origin were coupled");
        void RejectWalker(bool assault)
        {
            try { world.SpawnZombie(new Vector2(63.5f, 80.5f), assault, UnitType.Walker); }
            catch (ArgumentOutOfRangeException) { return; }
            throw new Exception("Walker allowed outside initial map population");
        }
        RejectWalker(true);
        world.Step();
        RejectWalker(false);
        Check(!walker.Assailant && world.ZombieCount == 3 && world.AssaultCount == 1, "Walker origin or counters");
        bool rejectedPlayer = false, rejectedZombie = false;
        try { world.Spawn(1, new Vector2(62.5f, 80.5f), UnitType.Chubby); }
        catch (ArgumentOutOfRangeException) { rejectedPlayer = true; }
        try { world.SpawnZombie(new Vector2(63.5f, 80.5f), type: UnitType.Sniper); }
        catch (ArgumentOutOfRangeException) { rejectedZombie = true; }
        Check(rejectedPlayer && rejectedZombie, "Spawn accepted a type from the wrong faction");
    }

    private static void TestArmor()
    {
        var soldier = UnitDefinition.For(UnitType.Soldier);
        Check(soldier.Defense.DamageHundredths(100, DamageType.Physical) == 6000,
            "Soldier physical armor calculation");
        Check(soldier.Defense.DamageHundredths(100, DamageType.Fire) == 5000 &&
              soldier.Defense.DamageHundredths(100, DamageType.Poison) == 5000,
            "Soldier elemental resistance calculation");
        var ranger = UnitDefinition.For(UnitType.Ranger);
        Check(ranger.Defense.DamageHundredths(10, DamageType.Physical) == 950,
            "Fractional damage was rounded before application");
        var world = new UnitWorld(new TestMap());
        world.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Ranger);
        var target = world.SpawnZombie(new Vector2(69.5f, 82.5f), type: UnitType.Runner);
        for (int i = 0; i < 21; i++) world.Step();
        Check(target.HealthHundredths == 2600 && target.Health == 26,
            "Fractional damage did not accumulate across two attacks");
    }

    private static void TestDifferentZombieSight()
    {
        static Unit Target(UnitType type)
        {
            var world = new UnitWorld(new TestMap());
            world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(70, 82)));
            world.Step();
            var zombie = world.SpawnZombie(new Vector2(64.5f, 82.5f), type: type);
            world.Step();
            return zombie;
        }
        Check(Target(UnitType.Runner).TargetId != 0, "Six-tile sight failed to acquire a building");
        Check(Target(UnitType.Chubby).TargetId == 0, "Five-tile sight acquired a distant building");
    }

    private static (int Noise, int Health, int HealthHundredths) Fire(UnitType type, Vector2 targetPosition)
    {
        var world = new UnitWorld(new TestMap());
        var shooter = world.Spawn(1, new Vector2(64.5f, 82.5f), type);
        var target = world.SpawnZombie(targetPosition, type: UnitType.Runner);
        world.Step();
        var noise = world.Events.Single(e => e.Kind == CombatEventKind.Noise && e.SourceId == shooter.Id);
        return (noise.Amount, target.Health, target.HealthHundredths);
    }

    private static void TestShotNoiseAndDamage()
    {
        var ranger = Fire(UnitType.Ranger, new Vector2(69.5f, 82.5f));
        var soldier = Fire(UnitType.Soldier, new Vector2(69.5f, 82.5f));
        var sniper = Fire(UnitType.Sniper, new Vector2(72.5f, 82.5f));
        Check(ranger.Noise == 6 && ranger.HealthHundredths == 3550 && ranger.Health == 36,
            "Ranger shot/noise/range");
        Check(soldier.Noise == 16 && soldier.HealthHundredths == 2980 && soldier.Health == 30,
            "Soldier shot/noise/range");
        Check(sniper.Noise == 24 && sniper.Health == 0, "Sniper shot/noise/one-hit kill");
    }

    private static bool ListenerInvestigates(UnitType type, float distance)
    {
        var world = new UnitWorld(new TestMap());
        var shooter = world.Spawn(1, new Vector2(64.5f, 82.5f), type);
        world.SpawnZombie(new Vector2(69.5f, 82.5f), type: UnitType.Runner);
        var listener = world.SpawnZombie(new Vector2(64.5f, 82.5f - distance), type: UnitType.Walker);
        world.Step();
        Check(world.Events.Any(e => e.Kind == CombatEventKind.Noise && e.SourceId == shooter.Id),
            "Shooter did not emit sound");
        world.Step();
        return listener.Investigation.HasValue;
    }

    private static void TestNoiseBoundaries()
    {
        Check(ListenerInvestigates(UnitType.Ranger, 5.5f) && !ListenerInvestigates(UnitType.Ranger, 6.5f),
            "Ranger noise boundary");
        Check(ListenerInvestigates(UnitType.Soldier, 15.5f) && !ListenerInvestigates(UnitType.Soldier, 16.5f),
            "Soldier noise boundary");
        Check(ListenerInvestigates(UnitType.Sniper, 23.5f) && !ListenerInvestigates(UnitType.Sniper, 24.5f),
            "Sniper noise boundary");
    }

    private static void TestWeaponRangeAndIntervals()
    {
        var outOfRange = new UnitWorld(new TestMap());
        var sniper = outOfRange.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Sniper);
        outOfRange.SpawnZombie(new Vector2(73.5f, 82.5f), type: UnitType.Chubby);
        for (int i = 0; i < 5; i++)
        {
            outOfRange.Step();
            Check(!outOfRange.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == sniper.Id),
                "Sniper fired beyond maximum range");
        }

        static int[] ShotTicks(UnitType type, UnitType targetType, int steps)
        {
            var world = new UnitWorld(new TestMap());
            var shooter = world.Spawn(1, new Vector2(64.5f, 82.5f), type);
            world.SpawnZombie(new Vector2(68.5f, 82.5f), type: targetType);
            var ticks = new System.Collections.Generic.List<int>();
            for (int i = 0; i < steps; i++)
            {
                world.Step();
                ticks.AddRange(world.Events.Where(e => e.Kind == CombatEventKind.Shot && e.SourceId == shooter.Id)
                    .Select(e => e.Tick));
            }
            return ticks.ToArray();
        }
        var rangerShots = ShotTicks(UnitType.Ranger, UnitType.Chubby, 45);
        var soldierShots = ShotTicks(UnitType.Soldier, UnitType.Chubby, 25);
        var sniperShots = ShotTicks(UnitType.Sniper, UnitType.Chubby, 95);
        Check(rangerShots.Length >= 3 && rangerShots.Zip(rangerShots.Skip(1), (a, b) => b - a).All(d => d == 20),
            "Ranger attack interval");
        Check(soldierShots.Length >= 3 && soldierShots.Zip(soldierShots.Skip(1), (a, b) => b - a).All(d => d == 10),
            "Soldier attack interval");
        Check(sniperShots.Length >= 2 && sniperShots.Zip(sniperShots.Skip(1), (a, b) => b - a).All(d => d == 44),
            "Sniper attack interval");
    }

    private static void TestSnapshot()
    {
        var world = new UnitWorld(new TestMap());
        world.StartCooperativeDefense();
        var runner = world.SpawnZombie(new Vector2(64.5f, 82.5f), true, UnitType.Runner);
        runner.HealthHundredths = 3550;
        var replica = new UnitWorld(new TestMap());
        replica.StartCooperativeDefense();
        // Same ID and origin, stale definition. Applying a full state must also repair the index.
        var stale = replica.SpawnZombie(runner.Position, true, UnitType.Chubby);
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        world.WriteSnapshot(writer);
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes);
        replica.ReadSnapshot(reader);
        Check(bytes.Position == bytes.Length && replica.Units.Count == world.Units.Count &&
            replica.AssaultCount == 1 && replica.ZombieCount == 25, "Snapshot counters");
        foreach (var unit in world.Units.Values)
        {
            var other = replica.Units[unit.Id];
            Check(other.Definition.Type == unit.Definition.Type && unit.HealthHundredths == other.HealthHundredths &&
                other.OwnerId == unit.OwnerId && other.Assailant == unit.Assailant, "Snapshot lost unit state");
        }
        Check(stale.Health == 0 && replica.QueryRadius(runner.Position, 0.1f).Single() == replica.Units[runner.Id],
            "Snapshot kept a stale unit in the index");
    }

    private static void TestDefenseRoster()
    {
        var coop = new UnitWorld(new TestMap());
        coop.StartCooperativeDefense();
        foreach (int owner in new[] { 1, 2 })
        {
            var units = coop.Units.Values.Where(u => u.OwnerId == owner).ToArray();
            Check(units.Length == 50 && units.Count(u => u.Definition.Type == UnitType.Ranger) == 10 &&
                  units.Count(u => u.Definition.Type == UnitType.Soldier) == 30 &&
                  units.Count(u => u.Definition.Type == UnitType.Sniper) == 10,
                $"Co-op roster for player {owner}");
        }
    }
}
