using Godot;
using System;
using System.Linq;

// Focused M8.2 combat checks through the normal headless simulation API.
public partial class AbilityTests : Node
{
    public override void _Ready()
    {
        try
        {
            TestWeaponDefinitionsAndThreat();
            TestRocketModesAndSplash();
            TestMeleeShapes();
            TestFireAndFriendlyDamage();
            TestVeterancyAndRegen();
            GD.Print("ZD_ABILITY_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_ABILITY_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static UnitWorld World() => new(new TestMap());

    private static void TestWeaponDefinitionsAndThreat()
    {
        var rocket = UnitDefinition.For(UnitType.RocketTrooper);
        var mech = UnitDefinition.For(UnitType.Mech);
        var mutant = UnitDefinition.For(UnitType.Mutant);
        var flamer = UnitDefinition.For(UnitType.Flamer);
        Check(rocket.SecondaryWeapon is { Shape: AttackShape.Cone, AttackRange: 1.5f, Radius: 1, ArcDegrees: 120 } &&
              rocket.Weapon is { Shape: AttackShape.Circle, MinRange: 3, AttackRange: 10, Radius: 1.8f, DirectDamage: 0 },
            "Rocket melee and rocket minimum/maximum range definitions");
        Check(mech.SightRange == 12 && mech.Weapon is { Shape: AttackShape.Circle, Radius: 0.8f, Damage: 36 } &&
              mutant.Weapon is { Shape: AttackShape.Cone, Radius: 2.6f, ArcDegrees: 120 } &&
              flamer.Weapon is { Shape: AttackShape.Cone, AttackRange: 3.5f, ArcDegrees: 20, Damage: 24,
                  DamageType: DamageType.Fire, Ignites: true }, "Area weapon definitions");

        var world = World();
        var sniper = world.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Sniper);
        world.SpawnZombie(new Vector2(67.5f, 80.5f), type: UnitType.Walker);
        world.SpawnZombie(new Vector2(68.5f, 82.5f), type: UnitType.Runner);
        world.SpawnZombie(new Vector2(69.5f, 84.5f), type: UnitType.Executive);
        var chubby = world.SpawnZombie(new Vector2(70.5f, 82.5f), type: UnitType.Chubby);
        world.Step();
        Check(world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == sniper.Id && e.TargetId == chubby.Id),
            "Sniper did not prefer the highest-threat visible zombie");
        Check(UnitDefinition.For(UnitType.Walker).Threat < UnitDefinition.For(UnitType.Runner).Threat &&
              UnitDefinition.For(UnitType.Runner).Threat < UnitDefinition.For(UnitType.Executive).Threat &&
              UnitDefinition.For(UnitType.Executive).Threat < UnitDefinition.For(UnitType.Chubby).Threat,
            "Zombie threat order");
    }

    private static void TestRocketModesAndSplash()
    {
        var close = World();
        var rocket = close.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.RocketTrooper);
        var adjacent = close.SpawnZombie(new Vector2(65.7f, 82.5f), type: UnitType.Chubby);
        close.Step();
        Check(rocket.MeleeMode && close.Events.Any(e => e.Kind == CombatEventKind.Shot &&
              e.SourceId == rocket.Id && e.TargetId == adjacent.Id), "Rocket did not switch to close-range punch");
        Check(adjacent.HealthHundredths == 50000 - 20 * 85, "Rocket punch damage");

        var blind = World();
        var launcher = blind.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.RocketTrooper);
        blind.SpawnZombie(new Vector2(66.5f, 82.5f), type: UnitType.Chubby);
        blind.Step();
        Check(!blind.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == launcher.Id),
            "Rocket fired inside its minimum-range blind zone");

        var splash = World();
        var artillery = splash.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.RocketTrooper);
        var primary = splash.SpawnZombie(new Vector2(70.5f, 82.5f), type: UnitType.Chubby);
        var secondary = splash.SpawnZombie(new Vector2(71.5f, 82.5f), type: UnitType.Chubby);
        var edge = splash.SpawnZombie(new Vector2(72.2f, 82.5f), type: UnitType.Chubby);
        var outside = splash.SpawnZombie(new Vector2(73.0f, 82.5f), type: UnitType.Chubby);
        var beyondRange = splash.SpawnZombie(new Vector2(75.5f, 82.5f), type: UnitType.Chubby);
        splash.Step();
        Check(!artillery.MeleeMode && splash.Events.Any(e => e.Kind == CombatEventKind.Shot &&
              e.SourceId == artillery.Id && e.TargetId == primary.Id), "Rocket failed to fire outside its minimum range");
        Check(primary.HealthHundredths == 50000 - 70 * 85 && secondary.HealthHundredths == 50000 - 70 * 85 &&
              edge.HealthHundredths == 50000 - 70 * 85 && outside.HealthHundredths == 50000 &&
              beyondRange.HealthHundredths == 50000,
            "Rocket 70-damage circular splash boundary");
        Check(primary.TargetId == artillery.Id && secondary.TargetId == artillery.Id && edge.TargetId == artillery.Id &&
              outside.AggroSourceId == 0 && beyondRange.AggroSourceId == 0,
            "Rocket retaliation did not match the area actually damaged");

        var blockedPunch = World();
        var wallShooter = blockedPunch.Spawn(1, new Vector2(64.8f, 82.5f), UnitType.RocketTrooper);
        blockedPunch.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(65, 82)));
        var behindWall = blockedPunch.SpawnZombie(new Vector2(66.2f, 82.5f), type: UnitType.Chubby);
        blockedPunch.Step();
        Check(!blockedPunch.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == wallShooter.Id) &&
              behindWall.Health == behindWall.Definition.MaxHealth, "Rocket punch crossed a wall");
    }

    private static void TestMeleeShapes()
    {
        var world = World();
        var mech = world.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Mech);
        var primary = world.SpawnZombie(new Vector2(68.5f, 82.5f), type: UnitType.Chubby);
        var splash = world.SpawnZombie(new Vector2(69.2f, 82.5f), type: UnitType.Chubby);
        var outside = world.SpawnZombie(new Vector2(69.7f, 82.5f), type: UnitType.Chubby);
        world.Step();
        Check(world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == mech.Id && e.TargetId == primary.Id) &&
              primary.HealthHundredths == 50000 - 36 * 85 && splash.HealthHundredths == 50000 - 36 * 85 &&
              outside.HealthHundredths == 50000, "Mech 36-damage, 0.8-tile circular attack");

        var mutantWorld = World();
        var mutant = mutantWorld.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Mutant);
        var forward = mutantWorld.SpawnZombie(new Vector2(65.5f, 82.5f), type: UnitType.Chubby);
        var insideArc = mutantWorld.SpawnZombie(new Vector2(66, 83), type: UnitType.Chubby);
        var outsideArc = mutantWorld.SpawnZombie(new Vector2(65.2f, 83.8f), type: UnitType.Chubby);
        mutantWorld.Step();
        Check(mutantWorld.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == mutant.Id &&
              e.TargetId == forward.Id) && insideArc.HealthHundredths == 50000 - 30 * 85 &&
              outsideArc.Health == outsideArc.Definition.MaxHealth,
            "Mutant two-tile, 120-degree melee cone");
    }

    private static void TestFireAndFriendlyDamage()
    {
        var world = World();
        var flamer = world.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Flamer);
        var target = world.SpawnZombie(new Vector2(67.5f, 82.5f), type: UnitType.Chubby);
        var ally = world.Spawn(2, new Vector2(66.5f, 82.5f), UnitType.Ranger);
        var fireproof = world.Spawn(1, new Vector2(65.5f, 82.5f), UnitType.Flamer);
        world.Enqueue(new MoveCommand(1, 1, [fireproof.Id], new Vector2(65.5f, 88.5f), Kind: UnitOrderKind.ForceMove));
        world.Enqueue(new MoveCommand(2, 1, [ally.Id], new Vector2(66.5f, 88.5f), Kind: UnitOrderKind.ForceMove));
        world.Step();
        Check(world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == flamer.Id && e.TargetId == target.Id) &&
              target.Health == target.Definition.MaxHealth - 24 && ally.Health == ally.Definition.MaxHealth - 24,
            "Flamer cone damage, fire damage type, or cross-player friendly fire");
        Check(!fireproof.Burning && fireproof.Health == fireproof.Definition.MaxHealth && ally.Burning,
            "Fire immunity or allied ignition");
        Check(target.Burning, "Flamer did not ignite its primary target");
        int deadline = target.AggroUntilTick;
        world.Enqueue(new MoveCommand(1, 2, [flamer.Id], new Vector2(60, 82.5f), Kind: UnitOrderKind.ForceMove));
        for (int i = 0; i < 5; i++) world.Step();
        Check(target.AggroSourceId == flamer.Id && target.AggroUntilTick == deadline && target.Health == 475,
            "A periodic burn should damage the target without refreshing retaliation");
        var burnWorld = World();
        var firstFlamer = burnWorld.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Flamer);
        var secondFlamer = burnWorld.Spawn(2, new Vector2(64.5f, 83.5f), UnitType.Flamer);
        var burning = burnWorld.SpawnZombie(new Vector2(67.5f, 82.5f), type: UnitType.Chubby);
        burnWorld.Step();
        Check(burning.Health == 452 && burning.NextBurnTick == burnWorld.Tick + 5,
            "Simultaneous ignites stacked burn damage or delayed its first tick");
        burnWorld.Destroy(firstFlamer.Id);
        burnWorld.Destroy(secondFlamer.Id);
        for (int i = 0; i < 5; i++) burnWorld.Step();
        Check(burning.HealthHundredths == 45100, "Burn did not deal one periodic point after five ticks");

        for (int i = 0; i < 20; i++) burnWorld.Step();
        Check(!burning.Burning && burning.HealthHundredths == 44800, "Burn did not expire after four ticks");

        var wallWorld = World();
        var wallFlamer = wallWorld.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Flamer);
        wallWorld.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(65, 82)));
        var wallTarget = wallWorld.SpawnZombie(new Vector2(67.5f, 82.5f), type: UnitType.Chubby);
        wallWorld.Step();
        Check(!wallWorld.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == wallFlamer.Id) &&
              wallTarget.Health == wallTarget.Definition.MaxHealth, "Flame cone crossed a wall");

        var rocketWorld = World();
        var rocket = rocketWorld.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.RocketTrooper);
        rocketWorld.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(65, 82)));
        var rocketTarget = rocketWorld.SpawnZombie(new Vector2(70.5f, 82.5f), type: UnitType.Chubby);
        rocketWorld.Step();
        Check(rocketWorld.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == rocket.Id &&
              e.TargetId == rocketTarget.Id), "Rocket could not fire over a wall");
    }

    private static void TestVeterancyAndRegen()
    {
        foreach (var (type, threshold, range, damage, ticks) in new[]
        {
            (UnitType.Ranger, 60, 6.5f, 120, 10),
            (UnitType.Soldier, 80, 5.5f, 26, 8),
            (UnitType.Sniper, 140, 8f, 110, 22)
        })
        {
            var world = World();
            var shooter = world.Spawn(1, new Vector2(64.5f, 82.5f), type);
            var ally = world.Spawn(2, new Vector2(64.5f, 83.5f), type);
            shooter.Experience = threshold - 1;
            int nextShot = 1 + shooter.Weapon.AttackTicks;
            var runner = world.SpawnZombie(new Vector2(68.5f, 82.5f));
            runner.Health = 1;
            world.Step();
            Check(runner.Health == 0 && shooter.Experience == threshold && ally.Experience == 0 &&
                  shooter.Veteran && shooter.Weapon.AttackRange == range &&
                  shooter.Weapon.Damage == damage && shooter.Weapon.AttackTicks == ticks &&
                  shooter.NextAttackTick == nextShot, $"{type} promotion, credit or cooldown");
            world.Destroy(ally.Id);
            world.SpawnZombie(new Vector2(68.5f, 82.5f), type: UnitType.Chubby);
            while (world.Tick < nextShot - 1) world.Step();
            Check(shooter.NextAttackTick == nextShot, $"{type} fired early after promotion");
            world.Step();
            Check(shooter.NextAttackTick == nextShot + ticks, $"{type} did not use veteran cooldown");
        }

        var regenWorld = World();
        var soldier = regenWorld.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Soldier);
        var attacker = regenWorld.SpawnZombie(new Vector2(65, 82.5f), type: UnitType.Runner);
        int wait = 0;
        while (soldier.Health == soldier.Definition.MaxHealth && wait++ < 10) regenWorld.Step();
        Check(soldier.Health < soldier.Definition.MaxHealth, "Could not establish combat damage for regen test");
        regenWorld.Destroy(attacker.Id);
        int injured = soldier.HealthHundredths;
        int quietTicks = 2 * UnitWorld.TicksPerSecond;
        for (int i = 0; i < quietTicks - 1; i++) regenWorld.Step();
        Check(soldier.HealthHundredths == injured, "Regeneration began before 40 out-of-combat ticks");
        regenWorld.Step();
        Check(soldier.HealthHundredths == injured + 480,
            "Soldier did not regenerate 4% of maximum health after 40 quiet ticks");
    }
}
