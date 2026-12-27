using Godot;
using System;
using System.IO;
using System.Linq;

// Focused, headless checks for the M8.3 special hearing rules.
public partial class HearingTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override void _Ready()
    {
        try
        {
            TestDefinitionsAndRangeEdges();
            TestPendingNoiseSnapshot();
            TestListenerIndex();
            TestDelayedGunfireAndConstruction();
            TestNormalizedPriorityAndStableTie();
            TestInvestigationIsNotRetargeted();
            TestGiantSightAndRetaliation();
            TestAssaultIgnoresNoise();
            GD.Print("ZD_HEARING_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_HEARING_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestPendingNoiseSnapshot()
    {
        var map = new TestMap();
        var source = new UnitWorld(map);
        var listener = source.SpawnZombie(new Vector2(10.5f, 10.5f), type: UnitType.Behemoth);
        source.EmitNoise(100, new Vector2(25.5f, 10.5f), 8);
        using var bytes = new MemoryStream();
        using (var writer = new BinaryWriter(bytes, System.Text.Encoding.UTF8, true)) source.WriteSnapshot(writer);
        bytes.Position = 0;
        var replica = new UnitWorld(new TestMap());
        using (var reader = new BinaryReader(bytes, System.Text.Encoding.UTF8, true)) replica.ReadSnapshot(reader);
        replica.Step();
        Check(replica.Units[listener.Id].Investigation is Vector2 heard && heard.IsEqualApprox(new Vector2(25.5f, 10.5f)),
            "Pending noise was lost across a snapshot roundtrip");
    }

    private static void TestListenerIndex()
    {
        var world = new UnitWorld(new TestMap());
        var beast = world.SpawnZombie(new(15.9f, 10), type: UnitType.Behemoth);
        var grid = new SpatialGrid();
        var heard = new System.Collections.Generic.List<Unit>();
        grid.Add(beast);
        world.EmitNoise(0, new(30, 10), 8);
        world.Step();
        world.Step();
        Check(beast.Position.X >= 16, "Listener failed to cross a bucket boundary");
        grid.Remove(beast, beast.PreviousPosition);
        grid.Add(beast);
        grid.QueryHearing(new(20, 10), 2, heard);
        Check(heard.Single() == beast, "Listener missing in its new bucket");
        grid.Add(world.SpawnZombie(new(60, 10), type: UnitType.Behemoth));
        grid.Remove(beast, beast.Position);
        grid.QueryHearing(new(16, 10), 2, heard);
        Check(heard.Count == 0, "Removed listener retained in the old or new bucket");
    }

    private static void TestDefinitionsAndRangeEdges()
    {
        var ordinary = UnitDefinition.For(UnitType.Runner);
        var behemoth = UnitDefinition.For(UnitType.Behemoth);
        var giant = UnitDefinition.For(UnitType.Giant);
        Check(ordinary.HearingMultiplier == 1 && behemoth.HearingMultiplier == 2 && giant.HearingMultiplier == 0,
            "Hearing multipliers must be 1, 2 and 0");
        Check(behemoth.MoveSpeed == 6 && behemoth.SightRange == 12 && giant.MoveSpeed == 4 && giant.SightRange == 10,
            "Special hearing movement/sight definitions changed");

        bool Hears(UnitType type, float distance)
        {
            var world = new UnitWorld(new TestMap());
            var listener = world.SpawnZombie(new Vector2(10.5f, 10.5f), type: type);
            world.EmitNoise(100, new Vector2(10.5f + distance, 10.5f), 8);
            world.Step();
            return listener.Investigation.HasValue;
        }
        Check(Hears(UnitType.Behemoth, 15.99f), "Behemoth missed a point just inside twice the noise radius");
        Check(Hears(UnitType.Behemoth, 16f), "Behemoth missed the exact twice-radius boundary");
        Check(!Hears(UnitType.Behemoth, 16.01f), "Behemoth heard beyond twice the noise radius");
        Check(Hears(UnitType.Runner, 7.99f) && !Hears(UnitType.Runner, 8.01f),
            "Ordinary zombie range boundary changed");
        Check(!Hears(UnitType.Giant, 2.5f), "Giant must ignore nearby noise");
    }

    private static void TestDelayedGunfireAndConstruction()
    {
        var gunWorld = new UnitWorld(new TestMap());
        var shooter = gunWorld.Spawn(1, new Vector2(60.5f, 40.5f));
        gunWorld.SpawnZombie(new Vector2(64.5f, 40.5f));
        var listener = gunWorld.SpawnZombie(new Vector2(78.5f, 40.5f), type: UnitType.Behemoth);
        gunWorld.Step();
        var shot = gunWorld.Events.Single(e => e.Kind == CombatEventKind.Noise && e.SourceId == shooter.Id);
        Check(listener.Investigation == null, "Gunfire noise was consumed in its emission tick");
        gunWorld.Step();
        Check(listener.Investigation is Vector2 point && point.IsEqualApprox(shot.From),
            "Behemoth did not investigate the actual gunshot position on the following tick");

        var buildWorld = new UnitWorld(new TestMap());
        buildWorld.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new Vector2I(10, 10)));
        var builderNoiseListener = buildWorld.SpawnZombie(new Vector2(10.5f, 24.5f), type: UnitType.Behemoth);
        var muteGiant = buildWorld.SpawnZombie(new Vector2(11.5f, 21.5f), type: UnitType.Giant);
        buildWorld.Step();
        var constructionNoise = buildWorld.Events.Single(e => e.Kind == CombatEventKind.Noise);
        Check(builderNoiseListener.Investigation == null && muteGiant.Investigation == null,
            "Construction noise was not delayed or giant reacted");
        buildWorld.Step();
        Check(builderNoiseListener.Investigation is Vector2 buildPoint && buildPoint.IsEqualApprox(constructionNoise.From),
            "Behemoth did not investigate actual construction noise");
        Check(muteGiant.Investigation == null, "Giant reacted to construction noise");
    }

    private static void TestNormalizedPriorityAndStableTie()
    {
        var world = new UnitWorld(new TestMap());
        var listener = world.SpawnZombie(new Vector2(64.5f, 82.5f), type: UnitType.Behemoth);
        // The second source is farther away but has proportionally greater radius.
        world.EmitNoise(10, new Vector2(60.5f, 82.5f), 8);
        world.EmitNoise(11, new Vector2(54.5f, 82.5f), 24);
        world.Step();
        Check(listener.Investigation is Vector2 point && point.IsEqualApprox(new Vector2(54.5f, 82.5f)),
            "Listener did not choose the lower normalized-distance sound");

        var tieWorld = new UnitWorld(new TestMap());
        var tieListener = tieWorld.SpawnZombie(new Vector2(64.5f, 82.5f), type: UnitType.Behemoth);
        var first = new Vector2(60.5f, 82.5f);
        tieWorld.EmitNoise(20, first, 8);
        tieWorld.EmitNoise(21, new Vector2(68.5f, 82.5f), 8);
        tieWorld.Step();
        Check(tieListener.Investigation is Vector2 tied && tied.IsEqualApprox(first),
            "Equal normalized-distance sounds did not preserve event order");
    }

    private static void TestInvestigationIsNotRetargeted()
    {
        var world = new UnitWorld(new TestMap());
        var listener = world.SpawnZombie(new Vector2(64.5f, 82.5f), type: UnitType.Behemoth);
        var first = new Vector2(52.5f, 82.5f);
        world.EmitNoise(30, first, 12);
        world.Step();
        Check(listener.Investigation is Vector2 started && started.IsEqualApprox(first), "Initial sound did not start investigation");
        world.EmitNoise(31, new Vector2(70.5f, 82.5f), 24);
        world.Step();
        Check(listener.Investigation is Vector2 retained && retained.IsEqualApprox(first),
            "A later sound redirected an active investigation");
    }

    private static void TestGiantSightAndRetaliation()
    {
        var world = new UnitWorld(new TestMap());
        var giant = world.SpawnZombie(new Vector2(64.5f, 82.5f), type: UnitType.Giant);
        var guard = world.Spawn(1, new Vector2(66.5f, 82.5f));
        world.EmitNoise(100, new Vector2(69.5f, 82.5f), 48);
        world.Step();
        Check(giant.Investigation == null && giant.TargetId == guard.Id,
            "Giant should ignore noise while acquiring a visible guard");
        for (int i = 0; i < 5; i++) world.Step();
        Check(world.Events.Any(e => e.Kind == CombatEventKind.Damage && e.SourceId == giant.Id && e.TargetId == guard.Id),
            "Giant did not land its visible-target hit on the sixth step");

        var hitWorld = new UnitWorld(new TestMap());
        var hitGiant = hitWorld.SpawnZombie(new Vector2(64.5f, 82.5f), type: UnitType.Giant);
        var hitGuard = hitWorld.Spawn(1, new Vector2(68.5f, 82.5f));
        hitWorld.Step();
        Check(hitGiant.AggroSourceId == hitGuard.Id && hitGiant.AggroUntilTick == hitWorld.Tick + 60,
            "Giant did not remember a guard that hit it from four tiles away");
        // The lower-ID giant already acted before the shooter. Its next decision is on tick two.
        hitWorld.Step();
        Check(hitGiant.TargetId == hitGuard.Id && hitGiant.State == ZombieState.Chase,
            "Giant did not acquire the attacker for retaliation");
    }

    private static void TestAssaultIgnoresNoise()
    {
        var world = new UnitWorld(new TestMap());
        var behemoth = world.SpawnZombie(new Vector2(64.5f, 82.5f), true, UnitType.Behemoth);
        var listener = world.SpawnZombie(new(64.5f, 84.5f), type: UnitType.Behemoth);
        world.EmitNoise(100, new Vector2(84.5f, 82.5f), 12);
        world.Step();
        Check(listener.Investigation.HasValue && behemoth.State == ZombieState.Assault && behemoth.Investigation == null,
            "Assault horde followed noise instead of retaining assault state");
    }
}
