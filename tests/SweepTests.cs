using Godot;
using System;
using System.IO;
using System.Linq;

// Regression checks for the M8.3 giant sweep and footprint rules.
public partial class SweepTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override void _Ready()
    {
        try
        {
            CheckWeaponRules();
            CheckWindupAndGiantFriendlyFire();
            CheckBehemothNoFriendlyFire();
            CheckConeRadiusAndAngle();
            CheckMulticellBuildingDamagedOnce();
            CheckInvalidLockedTargetDoesNotRetarget();
            CheckWideFootprintAndNarrowRoute();
            CheckSweepHitsBothWallLayersAndRearGuard();
            CheckEscapeAndResume();
            CheckDynamicPassage();
            CheckShoulderClearance();
            GD.Print("ZD_SWEEP_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_SWEEP_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void CheckWeaponRules()
    {
        var behemoth = UnitRules.Default.For(UnitType.Behemoth).Weapon;
        var giant = UnitRules.Default.For(UnitType.Giant).Weapon;
        Check(behemoth is { AttackRange: 2, Damage: 30, WindupTicks: 5, Shape: AttackShape.Cone,
                Radius: 2.6f, ArcDegrees: 120 } &&
            giant is { AttackRange: 3, Damage: 160, WindupTicks: 5, Shape: AttackShape.Cone,
                Radius: 3.5f, ArcDegrees: 120 }, "M8.3 sweep weapon values");
    }

    private static (UnitWorld World, Unit Attacker, Unit Main, Unit Side) CreateSweep(UnitType type)
    {
        var world = new UnitWorld(new TestMap());
        var attacker = world.SpawnZombie(new Vector2(50.5f, 50.5f), type: type);
        var main = world.Spawn(1, new Vector2(52.5f, 50.5f), UnitType.Soldier);
        main.NextAttackTick = int.MaxValue;
        var side = world.SpawnZombie(new Vector2(53.1f, 51.0f), type: UnitType.Runner);
        side.NextWanderTick = int.MaxValue;
        return (world, attacker, main, side);
    }

    private static void CheckWindupAndGiantFriendlyFire()
    {
        var (world, attacker, main, side) = CreateSweep(UnitType.Giant);
        int mainHealth = main.HealthHundredths;
        int sideHealth = side.HealthHundredths;
        world.Step();
        Check(attacker.State == ZombieState.Windup && attacker.TargetId == main.Id &&
            !world.Events.Any(e => e.Kind == CombatEventKind.Sweep), "Giant did not lock its target for the five tick windup");
        for (int i = 0; i < 4; i++)
        {
            world.Step();
            Check(!world.Events.Any(e => e.Kind == CombatEventKind.Sweep), "Giant sweep fired before five windup ticks");
        }
        world.Step();
        var sweep = world.Events.SingleOrDefault(e => e.Kind == CombatEventKind.Sweep && e.SourceId == attacker.Id);
        Check(sweep.Kind == CombatEventKind.Sweep && sweep.TargetId == main.Id &&
            sweep.From == new Vector2(50.5f, 50.5f) && sweep.To == main.Position && sweep.Amount == (int)UnitType.Giant,
            "Giant Sweep event did not encode locked origin, aim and attacker type");
        Check(main.HealthHundredths < mainHealth && side.HealthHundredths < sideHealth,
            "Giant sweep missed its main or in-cone infected target");
        Check(attacker.HealthHundredths == attacker.Definition.MaxHealth * 100,
            "Giant sweep damaged its source");
    }

    private static void CheckBehemothNoFriendlyFire()
    {
        var world = new UnitWorld(new TestMap());
        var attacker = world.SpawnZombie(new Vector2(50.5f, 50.5f), type: UnitType.Behemoth);
        var main = world.Spawn(1, new Vector2(51.5f, 50.5f));
        main.NextAttackTick = int.MaxValue;
        var side = world.SpawnZombie(new Vector2(52.2f, 51.0f));
        side.NextWanderTick = int.MaxValue;
        int mainHealth = main.HealthHundredths;
        int sideHealth = side.HealthHundredths;
        for (int i = 0; i < 6; i++) world.Step();
        Check(main.HealthHundredths < mainHealth, "Behemoth sweep missed its main target");
        Check(side.HealthHundredths == sideHealth, "Behemoth sweep damaged another infected unit");
        Check(world.Events.Count(e => e.Kind == CombatEventKind.Sweep) == 1,
            "Behemoth should emit one sweep event for the attack");
    }

    private static void CheckConeRadiusAndAngle()
    {
        var world = new UnitWorld(new TestMap());
        world.SpawnZombie(new Vector2(50.5f, 50.5f), type: UnitType.Giant);
        var main = world.Spawn(1, new Vector2(51.5f, 50.5f));
        main.NextAttackTick = int.MaxValue;
        var inside = world.Spawn(1, new Vector2(53.5f, 52.0f)); // inside 3.5 radius and +/-60 degrees
        var outsideAngle = world.Spawn(1, new Vector2(51.0f, 53.0f)); // beyond the 120 degree total arc
        var outsideRadius = world.Spawn(1, new Vector2(54.0f, 52.5f)); // in arc, beyond 3.5 radius
        var nearEdge = world.Spawn(1, new Vector2(52.25f, 53.5f)); // just inside both limits
        foreach (var guard in new[] { main, inside, outsideAngle, outsideRadius, nearEdge })
            guard.NextAttackTick = int.MaxValue;
        int insideHealth = inside.HealthHundredths;
        int angleHealth = outsideAngle.HealthHundredths;
        int radiusHealth = outsideRadius.HealthHundredths;
        int edgeHealth = nearEdge.HealthHundredths;
        for (int i = 0; i < 6; i++) world.Step();
        Check(inside.HealthHundredths < insideHealth && nearEdge.HealthHundredths < edgeHealth,
            "Giant missed an in-cone target or a target near the radius/angle boundary");
        Check(outsideAngle.HealthHundredths == angleHealth && outsideRadius.HealthHundredths == radiusHealth,
            "Giant sweep exceeded its 120 degree arc or 3.5 radius");
    }

    private static void CheckInvalidLockedTargetDoesNotRetarget()
    {
        var world = new UnitWorld(new TestMap());
        var giant = world.SpawnZombie(new Vector2(60.5f, 60.5f), type: UnitType.Giant);
        var locked = world.Spawn(1, new Vector2(62.5f, 60.5f));
        var alternate = world.Spawn(1, new Vector2(62.5f, 61.0f));
        world.Step();
        Check(giant.State == ZombieState.Windup && giant.TargetId == locked.Id, "Giant did not lock first target");
        int alternateHealth = alternate.HealthHundredths;
        world.Destroy(locked.Id);
        for (int i = 0; i < 5; i++) world.Step();
        Check(alternate.HealthHundredths == alternateHealth &&
            !world.Events.Any(e => e.Kind == CombatEventKind.Sweep && e.SourceId == giant.Id),
            "Invalid locked target must cancel the whole swing without selecting an alternate");
    }

    private static void CheckMulticellBuildingDamagedOnce()
    {
        var world = new UnitWorld(new TestMap());
        world.StartDefense();
        var hq = world.Buildings[world.BaseId];
        var giant = world.SpawnZombie(new Vector2(65.5f, 62.5f), type: UnitType.Giant);
        int before = hq.Health;
        for (int i = 0; i < 6; i++) world.Step();
        Check(world.Events.Count(e => e.Kind == CombatEventKind.Sweep && e.SourceId == giant.Id && e.TargetId == hq.Id) == 1 &&
            hq.Health == before - UnitRules.Default.For(UnitType.Giant).Weapon.Damage,
            "Sweep should damage a multi-cell building once per swing");
    }

    private static void CheckWideFootprintAndNarrowRoute()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        world.StartDefense();
        world.EnqueueEdit(new Vector2I(44, 32), TerrainEdit.PlaceRock);
        var giant = world.SpawnZombie(new Vector2(16.5f, 32.5f), true, UnitType.Giant);
        Check(world.CanStandWide(giant.Position), "Giant rejected a clear two-cell footprint");
        // The map's one-cell corridor at y=32 is not wide enough for a giant's 2x2 footprint.
        Check(!world.CanStandWide(new Vector2(24.5f, 32.5f)),
            "Giant footprint incorrectly fits in the one-cell passage");
        for (int i = 0; i < 480; i++) world.Step();
        Check(world.CanStandWide(giant.Position) && giant.Position.X > 43 &&
            (world.Buildings[world.BaseId].Health < world.Buildings[world.BaseId].Definition.MaxHealth ||
             (giant.TargetId == world.BaseId && giant.State == ZombieState.Windup)) &&
            map[new Vector2I(44, 32)] == Terrain.Rock,
            "Giant did not route around the one-cell passage and reach the base");
    }

    private static void CheckEscapeAndResume()
    {
        var world = new UnitWorld(new TestMap());
        var giant = world.SpawnZombie(new(12, 14), type: UnitType.Giant);
        var guard = world.Spawn(1, new(15, 14), UnitType.Ranger);
        world.Step();
        Check(giant.State == ZombieState.Windup, "Exact attack range excluded");
        using var bytes = new MemoryStream();
        using var writer = new BinaryWriter(bytes);
        world.WriteSnapshot(writer);
        bytes.Position = 0;
        using var reader = new BinaryReader(bytes);
        var restored = new UnitWorld(new TestMap());
        restored.ReadSnapshot(reader);
        world.Enqueue(new MoveCommand(1, 1, [guard.Id], new(23, 14), Kind: UnitOrderKind.ForceMove));
        for (int i = 0; i < 5; i++)
        {
            world.Step();
            restored.Step();
        }
        Check(guard.Position.X > 15 && guard.Health == guard.Definition.MaxHealth &&
            !world.Events.Any(e => e.Kind == CombatEventKind.Sweep), "Escaped target still triggered sweep");
        Check(restored.Events.Single(e => e.Kind == CombatEventKind.Sweep).TargetId == guard.Id &&
            !restored.Units.ContainsKey(guard.Id), "Restored windup lost its target or fired late");
    }

    private static void CheckDynamicPassage()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        world.StartDefense();
        for (int y = 0; y < TestMap.Size; y++)
            if (y != 50) world.EnqueueEdit(new(30, y), TerrainEdit.PlaceRock);
        var beast = world.SpawnZombie(new(24, 50.5f), true, UnitType.Behemoth);
        var giant = world.SpawnZombie(new(24, 51), true, UnitType.Giant);
        for (int i = 0; i < 40; i++) world.Step();
        Check(beast.Position.X > 31 && giant.Position.X < 30 && world.AssaultBlocked,
            "Single gap must pass only the behemoth");
        world.EnqueueEdit(new(30, 51), TerrainEdit.Dig);
        for (int i = 0; i < 60; i++)
        {
            world.Step();
            Check(world.CanStandWide(giant.Position), "Giant clipped the rock corner");
        }
        Check(giant.Position.X > 31 && !world.AssaultBlocked, "Widened two-cell passage did not restore assault");
    }

    private static void CheckShoulderClearance()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        world.SpawnZombie(new(12.25f, 12.5f), type: UnitType.Giant);
        var corner = new Vector2I(11, 11);
        Check(world.CheckPlacement(1, BuildingKind.Wall, corner) == CommandResult.Occupied &&
            world.CheckPlacement(1, BuildingKind.Wall, new(10, 11)) == CommandResult.Success,
            "Construction did not respect the giant footprint");
        world.EnqueueEdit(corner, TerrainEdit.PlaceRock);
        world.EnqueueEdit(new(13, 13), TerrainEdit.PlaceRock);
        world.Step();
        Check(map.TerrainVersion == 0, "Terrain changed under the giant");
        try { world.SpawnZombie(new(24, 32.5f), type: UnitType.Giant); }
        catch (ArgumentOutOfRangeException) { return; }
        throw new Exception("Giant spawned inside the one-cell rock passage");
    }

    private static void CheckSweepHitsBothWallLayersAndRearGuard()
    {
        var world = new UnitWorld(new TestMap());
        var firstCell = new Vector2I(20, 14);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, firstCell));
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Wall, firstCell + Vector2I.Right));
        for (int i = 0; i < BuildingDefinition.Wall.BuildTicks; i++) world.Step();
        var walls = world.Buildings.Values.OrderBy(b => b.Origin.X).ToArray();
        Check(walls.Length == 2 && walls.All(w => w.Complete), "Double wall setup failed");
        var guard = world.Spawn(1, new Vector2(22.2f, 14.5f));
        guard.NextAttackTick = int.MaxValue;
        var giant = world.SpawnZombie(new Vector2(19.0f, 14.5f), type: UnitType.Giant);
        int firstHealth = walls[0].Health;
        int secondHealth = walls[1].Health;
        int guardHealth = guard.HealthHundredths;
        for (int i = 0; i < 30 && !world.Events.Any(e => e.Kind == CombatEventKind.Sweep); i++) world.Step();
        Check(world.Events.Any(e => e.Kind == CombatEventKind.Sweep && e.SourceId == giant.Id),
            "Giant did not sweep the double wall");
        Check(walls[0].Health < firstHealth && walls[1].Health < secondHealth && guard.HealthHundredths < guardHealth,
            "Sweep failed to hit front and rear wall layers plus the guard behind them");
    }
}
