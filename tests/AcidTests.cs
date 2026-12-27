using Godot;
using System;
using System.IO;
using System.Linq;

// Headless rules checks for the delayed, ground-targeted acid attack.
public partial class AcidTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override void _Ready()
    {
        try
        {
            TestDefinitionAndFlightTiming();
            TestGroundLockAndDodging();
            TestSplashResistanceAndInfectionImmunity();
            TestWallsWaterAndRockSight();
            TestRetaliationAndSight();
            TestDoubleWallDamage();
            TestCooldownAndNewEntrant();
            TestTowerFootprintAndSourceDeath();
            TestSnapshotFlight();
            GD.Print("ZD_ACID_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_ACID_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestDefinitionAndFlightTiming()
    {
        var definition = UnitDefinition.For(UnitType.Spitter);
        Check(definition != null && definition.IsZombie && definition.SightRange == 8 &&
            definition.MoveSpeed == 1.75f && definition.WalkSpeed == 0.4f && definition.MaxHealth == 120 &&
            definition.Defense.Physical == 10 && definition.Defense.Poison == 100 && definition.Defense.Fire == -50 &&
            definition.ExperienceReward == 10 && definition.Threat == 6 &&
            definition.Weapon.AttackRange == 4 && definition.Weapon.Damage == 30 &&
            definition.Weapon.AttackTicks == 40 && definition.Weapon.NoiseRadius == 10 &&
            definition.Weapon.DamageType == DamageType.Poison && definition.Weapon.Shape == AttackShape.Circle &&
            definition.Weapon.Radius == 0.75f && UnitWorld.AcidFlightTicks == 10,
            "Spitter definition values");

        var world = new UnitWorld(new TestMap());
        var spitter = world.SpawnZombie(new Vector2(50.5f, 50.5f), type: UnitType.Spitter);
        var guard = world.Spawn(1, new Vector2(54.5f, 50.5f));
        world.Step();
        var launch = world.Events.Single(e => e.Kind == CombatEventKind.AcidLaunch);
        Check(launch.Tick == 1 && launch.SourceId == spitter.Id && launch.TargetId == guard.Id &&
            launch.From == spitter.Position && launch.To == guard.Position && launch.Amount == 30,
            "Acid launch event fields or range");
        Check(world.Events.Any(e => e.Kind == CombatEventKind.Noise && e.SourceId == spitter.Id && e.Amount == 10),
            "Acid launch noise");
        Check(world.AcidShots.Count == 1 && world.AcidShots[0] ==
            new AcidShot(spitter.Id, spitter.Position, guard.Position, 1 + UnitWorld.AcidFlightTicks),
            "Flight record or exact impact tick");
        for (int i = 0; i < UnitWorld.AcidFlightTicks - 1; i++) world.Step();
        Check(guard.Health == guard.Definition.MaxHealth && !world.Events.Any(e => e.Kind == CombatEventKind.AcidImpact),
            "Acid impacted before ten full flight ticks");
        world.Step();
        Check(world.Tick == 1 + UnitWorld.AcidFlightTicks && world.AcidShots.Count == 0 &&
            world.Events.Any(e => e.Kind == CombatEventKind.AcidImpact && e.TargetId == 0 && e.Amount == 30),
            "Acid impact timing/event");

        var fireWorld = new UnitWorld(new TestMap());
        fireWorld.Spawn(1, new Vector2(50.5f, 50.5f), UnitType.Flamer);
        var fireVulnerable = fireWorld.SpawnZombie(new Vector2(53.5f, 50.5f), type: UnitType.Spitter);
        fireWorld.Step();
        Check(fireVulnerable.HealthHundredths == 8400,
            "Spitter did not take 150% fire damage from its -50% fire resistance");
    }

    private static void TestGroundLockAndDodging()
    {
        var world = new UnitWorld(new TestMap());
        world.SpawnZombie(new Vector2(40.5f, 50.5f), type: UnitType.Spitter);
        var fleeing = world.Spawn(1, new Vector2(44.5f, 50.5f), UnitType.Ranger);
        world.Step();
        var locked = world.AcidShots.Single().To;
        world.Enqueue(new MoveCommand(1, 1, [fleeing.Id], new Vector2(54.5f, 50.5f),
            Kind: UnitOrderKind.ForceMove));
        for (int i = 0; i < UnitWorld.AcidFlightTicks; i++) world.Step();
        Check(fleeing.Position.DistanceTo(locked) > 1 && fleeing.Health == fleeing.Definition.MaxHealth,
            "Ground-locked acid tracked a fleeing target or could not be dodged");
        Check(world.Events.Any(e => e.Kind == CombatEventKind.AcidImpact && e.To == locked),
            "Impact did not retain the launch-time ground point");
    }

    private static void TestSplashResistanceAndInfectionImmunity()
    {
        var world = new UnitWorld(new TestMap());
        world.SpawnZombie(new Vector2(30.5f, 50.5f), type: UnitType.Spitter);
        var center = world.Spawn(1, new Vector2(34.5f, 50.5f));
        var diagonal = world.Spawn(2, new Vector2(35.5f, 51.5f));
        var edge = world.Spawn(2, new Vector2(35.25f, 50.5f));
        var outside = world.Spawn(1, new Vector2(35.26f, 50.5f));
        var flamer = world.Spawn(1, new(34.5f, 51.2f), UnitType.Flamer);
        foreach (var guard in world.Units.Values)
            if (!guard.IsZombie) guard.NextAttackTick = 1000;
        for (int i = 0; i < UnitWorld.AcidFlightTicks; i++) world.Step();
        var infection = world.SpawnZombie(new Vector2(35.2f, 50.5f), type: UnitType.Runner);
        infection.NextAttackTick = 1000;
        world.Step();
        Check(center.HealthHundredths == 10500 && edge.HealthHundredths == 10500,
            "0.75-tile acid radius edge or 50% poison resistance precision");
        Check(flamer.HealthHundredths == 48950, "65% resistance rounded off the half point");
        Check(diagonal.HealthHundredths == 12000 && outside.HealthHundredths == 12000 && infection.HealthHundredths == 4500,
            "Acid affected an outside target or an infection");
    }

    private static void TestWallsWaterAndRockSight()
    {
        static bool LaunchesAcross(Vector2I? wall, Vector2I? rock)
        {
            var map = new TestMap();
            var world = new UnitWorld(map);
            if (rock.HasValue) world.EnqueueEdit(rock.Value, TerrainEdit.PlaceRock);
            if (wall.HasValue)
            {
                world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, wall.Value));
                world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Wall, wall.Value + Vector2I.Right));
            }
            var spitter = world.SpawnZombie(new Vector2(60.5f, 80.5f), type: UnitType.Spitter);
            var guard = world.Spawn(1, new Vector2(64.5f, 80.5f));
            world.Step();
            return world.Events.Any(e => e.Kind == CombatEventKind.AcidLaunch &&
                e.SourceId == spitter.Id && e.TargetId == guard.Id);
        }

        Check(LaunchesAcross(null, null), "Open line of sight did not launch acid");
        Check(LaunchesAcross(new Vector2I(62, 80), null), "Double wall blocked acid sight");
        Check(!LaunchesAcross(null, new Vector2I(62, 80)), "Acid sight passed through rock");

        // The lake is three cells wide along this row.
        var water = new UnitWorld(new TestMap());
        var waterSpitter = water.SpawnZombie(new Vector2(53.5f, 60.5f), type: UnitType.Spitter);
        water.Spawn(1, new Vector2(57.5f, 60.5f));
        water.Step();
        Check(water.Events.Any(e => e.Kind == CombatEventKind.AcidLaunch && e.SourceId == waterSpitter.Id),
            "Water blocked acid line of sight");
    }

    private static void TestRetaliationAndSight()
    {
        var world = new UnitWorld(new TestMap());
        var shooter = world.Spawn(1, new(14.5f, 10.5f));
        var closer = world.Spawn(2, new(11.5f, 10.5f));
        closer.NextAttackTick = 100;
        var spitter = world.SpawnZombie(new(10.5f, 10.5f), type: UnitType.Spitter);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new(13, 10)));
        world.Step();
        Check(spitter.TargetId == shooter.Id && world.AcidShots.Single().To == shooter.Position,
            "Missed the attacker over a wall at the exact four-tile boundary");

        var blocked = new UnitWorld(new TestMap());
        var guard = blocked.Spawn(1, new(15, 10.5f));
        var attacker = blocked.SpawnZombie(new(10.5f, 10.5f), type: UnitType.Spitter);
        blocked.Step();
        blocked.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tower, new(12, 10)));
        blocked.Step();
        Check(attacker.AggroSourceId == guard.Id && attacker.TargetId == blocked.Buildings.Values.Single().Id,
            "Spitter could still see an attacker behind a tower");
    }

    private static void TestCooldownAndNewEntrant()
    {
        var world = new UnitWorld(new TestMap());
        var spitter = world.SpawnZombie(new Vector2(70.5f, 50.5f), type: UnitType.Spitter);
        var first = world.Spawn(1, new Vector2(74.5f, 50.5f));
        first.NextAttackTick = 1000;
        world.Step();
        Check(world.AcidShots.Count == 1, "First acid shot missing");
        world.Destroy(first.Id);
        var entrant = world.Spawn(2, new Vector2(74.5f, 50.5f));
        entrant.NextAttackTick = 1000;
        for (int tick = 2; tick <= UnitWorld.AcidFlightTicks + 1; tick++) world.Step();
        Check(entrant.HealthHundredths == 10500,
            "A unit entering the locked splash area during flight was not hit");
        while (world.Tick < 41) world.Step();
        Check(world.Events.Any(e => e.Tick == 41 && e.Kind == CombatEventKind.AcidLaunch && e.SourceId == spitter.Id),
            "Spitter cooldown was not exactly 40 ticks");
        while (world.Tick < 51) world.Step();
        Check(entrant.HealthHundredths == 9000 &&
            world.Events.Any(e => e.Tick == 51 && e.Kind == CombatEventKind.AcidImpact),
            "Second acid shot did not impact after ten flight ticks");
    }

    private static void TestDoubleWallDamage()
    {
        CheckWalls(UnitRules.Default, 300);
        var wider = UnitRules.Default.WithChanges(new System.Collections.Generic.Dictionary<(UnitType, string), decimal>
        {
            [(UnitType.Spitter, "Radius")] = 1
        });
        CheckWalls(wider, 270);
    }

    private static void CheckWalls(UnitRules rules, int expectedRearHealth)
    {
        var world = new UnitWorld(new TestMap(), rules: rules);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(62, 80)));
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Wall, new Vector2I(63, 80)));
        var spitter = world.SpawnZombie(new Vector2(60.5f, 80.5f), type: UnitType.Spitter);
        world.Step();
        var walls = world.Buildings.Values.OrderBy(b => b.Origin.X).ToArray();
        Check(walls.Length == 2 && world.Events.Any(e => e.Kind == CombatEventKind.AcidLaunch &&
            e.SourceId == spitter.Id && e.TargetId == walls[0].Id), "Spitter did not target the nearer wall");
        for (int i = 0; i < UnitWorld.AcidFlightTicks; i++) world.Step();
        Check(walls[0].Health == 270 && walls[1].Health == expectedRearHealth,
            "Splash did not respect the configured distance to the rear wall");
    }

    private static void TestTowerFootprintAndSourceDeath()
    {
        var world = new UnitWorld(new TestMap());
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tower, new Vector2I(72, 80)));
        world.Step();
        var tower = world.Buildings.Values.Single();
        for (int i = 1; i < tower.Definition.BuildTicks; i++) world.Step();
        tower.NextAttackTick = 1000;
        var spitter = world.SpawnZombie(new Vector2(68.5f, 81), type: UnitType.Spitter);
        world.Step();
        Check(world.Events.Any(e => e.Kind == CombatEventKind.AcidLaunch && e.SourceId == spitter.Id &&
            e.TargetId == tower.Id && e.To == new Vector2(72, 81)),
            "Spitter did not lock a point on the tower's nearest outer edge");
        world.Destroy(spitter.Id);
        for (int i = 0; i < UnitWorld.AcidFlightTicks; i++) world.Step();
        Check(tower.Health == tower.Definition.MaxHealth - 30 && world.AcidShots.Count == 0,
            "Source death cancelled the shot or the multi-cell tower was damaged more than once");
    }

    private static void TestSnapshotFlight()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        var spitter = world.SpawnZombie(new Vector2(20.5f, 20.5f), type: UnitType.Spitter);
        var guard = world.Spawn(1, new Vector2(24.5f, 20.5f));
        guard.NextAttackTick = 1000;
        world.Step();
        world.Step();

        var replica = new UnitWorld(new TestMap());
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        world.WriteSnapshot(writer);
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes);
        replica.ReadSnapshot(reader);
        Check(bytes.Position == bytes.Length && replica.AcidShots.SequenceEqual(world.AcidShots),
            "Snapshot lost in-flight acid");
        while (world.Tick < 1 + UnitWorld.AcidFlightTicks)
        {
            world.Step();
            replica.Step();
            Check(replica.AcidShots.SequenceEqual(world.AcidShots) &&
                replica.Events.SequenceEqual(world.Events), "Snapshot replay diverged during acid flight");
        }
        Check(replica.Units[2].HealthHundredths == world.Units[2].HealthHundredths,
            "Snapshot changed the acid impact result");
    }
}
