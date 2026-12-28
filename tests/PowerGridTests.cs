using Godot;
using System;
using System.IO;
using System.Linq;

public partial class PowerGridTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static UnitRules GridRules() =>
        UnitRules.Default.WithPowerGrid(new PowerGridRules(12, 8));

    private static UnitWorld Start(TestMap map, bool cooperative = false) =>
        Start(map, GridRules(), cooperative);

    private static UnitWorld Start(TestMap map, UnitRules rules, bool cooperative = false)
    {
        var world = new UnitWorld(map, rules: rules);
        world.StartEconomy(cooperative);
        return world;
    }

    private static void Advance(UnitWorld world, int ticks)
    {
        for (int i = 0; i < ticks; i++) world.Step();
    }

    private static void RunExpect(UnitWorld world, IWorldCommand command, CommandResult expected)
    {
        CommandResult? result = null;
        void Capture(IWorldCommand _, CommandResult value) => result = value;
        world.Resolved += Capture;
        world.Submit(command);
        world.Step();
        world.Resolved -= Capture;
        Check(result == expected, $"Expected {expected}, got {result} for {command}");
    }

    public override void _Ready()
    {
        try
        {
            TestCoverageGeometryAndWholeFootprint();
            TestCompletedRelayChainAndSnapshot();
            TestIndependentPowerAndInfection();
            GD.Print("ZD_POWER_GRID_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_POWER_GRID_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestCoverageGeometryAndWholeFootprint()
    {
        var map = new TestMap();
        var world = Start(map);
        var grid = world.Rules.PowerGrid;
        var hq = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Headquarters);
        Check(grid.Radius(BuildingKind.Headquarters) == 12 && grid.Radius(BuildingKind.Relay) == 8 &&
            grid.Covers(BuildingKind.Headquarters, hq.Origin, new Vector2I(81, 61)) &&
            !grid.Covers(BuildingKind.Headquarters, hq.Origin, new Vector2I(82, 61)),
            "HQ coverage radius or cell-center boundary");
        Check(grid.Covers(BuildingKind.Relay, new Vector2I(89, 62), new Vector2I(97, 62)) &&
            !grid.Covers(BuildingKind.Relay, new Vector2I(89, 62), new Vector2I(98, 62)) &&
            !grid.Covers(BuildingKind.Relay, new Vector2I(-1, 62), new Vector2I(0, 62)),
            "Relay exact-radius boundary or invalid-origin handling");
        Check(world.IsPowered(new Vector2I(81, 61)) && !world.IsPowered(new Vector2I(82, 61)),
            "Initial HQ power coverage");
        Check(world.CheckPlacement(1, BuildingKind.Wall, new Vector2I(90, 80)) == CommandResult.Success,
            "Wall placement outside power coverage was rejected");

        // The near row of this 2x2 tent is covered by the HQ, but its far row is outside.
        Check(world.CheckPlacement(1, BuildingKind.Tent, new Vector2I(81, 61)) == CommandResult.NoCoverage &&
            world.CheckPlacement(1, BuildingKind.Tent, new Vector2I(80, 60)) == CommandResult.Success,
            "Building placement did not require every footprint cell to be covered");
    }

    private static void TestCompletedRelayChainAndSnapshot()
    {
        var sourceMap = new TestMap();
        var source = Start(sourceMap, cooperative: true);
        Advance(source, EconomyRules.Period);
        // This origin is within the primary HQ's radius, including the relay's cell center.
        var firstSite = new Vector2I(80, 62);
        var secondSite = firstSite + Vector2I.Right * source.Rules.PowerGrid.RelayRadius;
        RunExpect(source, new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Relay, firstSite), CommandResult.Success);
        var first = source.Buildings.Values.Single(b => b.OwnerId == 2 && b.Definition.Kind == BuildingKind.Relay);
        Check(!source.IsPowered(secondSite),
            "An unfinished relay extended coverage");
        Advance(source, first.Definition.BuildTicks - first.ProgressTicks);
        Check(first.Powered && source.IsPowered(secondSite),
            "A completed relay did not extend to its exact boundary");
        Check(source.CheckPlacement(1, BuildingKind.Relay, new Vector2I(84, 62)) == CommandResult.BuildingMargin &&
            source.CheckPlacement(1, BuildingKind.Relay, new Vector2I(85, 62)) == CommandResult.Success,
            "A relay with four clear cells and valid coverage was rejected");

        Advance(source, 2 * EconomyRules.Period - source.Tick);
        Check(source.Economy(2).Gold >= EconomyRules.Building(BuildingKind.Relay).Cost.Gold,
            "Second relay setup did not retain enough gold");
        RunExpect(source, new BuildCommand(2, 2, BuildAction.Place, BuildingKind.Relay, secondSite), CommandResult.Success);
        var second = source.Buildings.Values.Single(b => b.OwnerId == 2 && b.Definition.Kind == BuildingKind.Relay && b.Id != first.Id);
        Advance(source, second.Definition.BuildTicks - second.ProgressTicks);
        Check(source.IsPowered(new Vector2I(96, 62)) && !source.IsPowered(new Vector2I(97, 62)),
            "Relay chain did not extend coverage, or an unpowered relay self-powered");

        var remoteSite = new Vector2I(92, 60);
        Check(source.IsPowered(remoteSite) && source.CheckPlacement(1, BuildingKind.Tent, remoteSite) == CommandResult.Success,
            "Player one could not use player two's shared relay coverage");
        RunExpect(source, new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tent, remoteSite), CommandResult.Success);
        var remote = source.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Tent);
        Advance(source, remote.Definition.BuildTicks - remote.ProgressTicks);
        Check(remote.Powered, "Shared relay coverage did not mark the teammate building powered");

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        sourceMap.WriteTerrain(writer, null);
        source.WriteSnapshot(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var replicaMap = new TestMap();
        var replica = new UnitWorld(replicaMap, rules: GridRules());
        Check(replicaMap.ReadTerrain(reader, out bool full) && full, "Power-grid snapshot omitted terrain");
        replica.ReadSnapshot(reader);
        var restoredFirst = replica.Buildings.Values.Single(b => b.Id == first.Id);
        var restoredSecond = replica.Buildings.Values.Single(b => b.Id == second.Id);
        var restoredRemote = replica.Buildings.Values.Single(b => b.Id == remote.Id);
        Check(replica.IsPowered(remoteSite) && restoredFirst.Powered && restoredSecond.Powered && restoredRemote.Powered,
            "Snapshot did not rebuild the connected grid and powered building flags");

        foreach (var sim in new[] { source, replica })
            foreach (var unit in sim.Units.Values.Where(u => !u.IsZombie)) unit.NextAttackTick = int.MaxValue;
        source.SpawnZombie(first.Center + Vector2.Right);
        replica.SpawnZombie(restoredFirst.Center + Vector2.Right);
        Advance(source, 120);
        Advance(replica, 120);
        Check(first.Infected && restoredFirst.Infected && !source.IsPowered(remoteSite) && !replica.IsPowered(remoteSite) &&
            !second.Powered && !restoredSecond.Powered && !remote.Powered && !restoredRemote.Powered,
            "Infection did not sever the upstream relay chain");
        foreach (var sim in new[] { source, replica })
            foreach (int id in sim.Units.Values.Where(u => u.IsZombie).Select(u => u.Id).ToArray()) sim.Destroy(id);
        RunExpect(source, new ProductionCommand(2, 3, first.Id, ProductionAction.Disinfect), CommandResult.Success);
        RunExpect(replica, new ProductionCommand(2, 3, first.Id, ProductionAction.Disinfect), CommandResult.Success);
        Check(source.IsPowered(remoteSite) && replica.IsPowered(remoteSite),
            "Disinfecting the upstream relay did not restore downstream power");

        RunExpect(source, new BuildCommand(2, 4, BuildAction.Demolish, BuildingId: first.Id), CommandResult.Success);
        RunExpect(replica, new BuildCommand(2, 4, BuildAction.Demolish, BuildingId: first.Id), CommandResult.Success);
        RunExpect(source, new BuildCommand(2, 5, BuildAction.Demolish, BuildingId: second.Id), CommandResult.Success);
        RunExpect(replica, new BuildCommand(2, 5, BuildAction.Demolish, BuildingId: second.Id), CommandResult.Success);
        Check(!source.IsPowered(remoteSite) && !replica.IsPowered(remoteSite),
            "Removing the entire relay chain left the remote building powered");

        RunExpect(source, new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Relay, firstSite), CommandResult.Success);
        RunExpect(replica, new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Relay, firstSite), CommandResult.Success);
        var reconnected = source.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Relay);
        int relayBuildTicks = reconnected.Definition.BuildTicks - reconnected.ProgressTicks;
        Advance(source, relayBuildTicks);
        Advance(replica, relayBuildTicks);
        Check(source.Economy(2).Wood >= EconomyRules.Building(BuildingKind.Relay).Cost.Wood,
            "Second player's relay refund did not restore enough wood");
        RunExpect(source, new BuildCommand(2, 6, BuildAction.Place, BuildingKind.Relay, secondSite), CommandResult.Success);
        RunExpect(replica, new BuildCommand(2, 6, BuildAction.Place, BuildingKind.Relay, secondSite), CommandResult.Success);
        var rebuiltSecond = source.Buildings.Values.Single(b => b.OwnerId == 2 && b.Definition.Kind == BuildingKind.Relay && b.Id != first.Id);
        int secondBuildTicks = rebuiltSecond.Definition.BuildTicks - rebuiltSecond.ProgressTicks;
        Advance(source, secondBuildTicks);
        Advance(replica, secondBuildTicks);
        Check(source.IsPowered(remoteSite) && replica.IsPowered(remoteSite) && rebuiltSecond.Powered && remote.Powered &&
            source.Economy(1) == replica.Economy(1) && source.Economy(2) == replica.Economy(2),
            "Restoring the relay chain did not restore shared coverage after a snapshot");
    }

    private static void TestIndependentPowerAndInfection()
    {
        var world = Start(new TestMap(), cooperative: true);
        Advance(world, 3 * EconomyRules.Period);
        RunExpect(world, new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Mill, new Vector2I(80, 60)), CommandResult.Success);
        RunExpect(world, new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Mill, new Vector2I(51, 58)), CommandResult.Success);
        var first = world.Buildings.Values.Single(b => b.OwnerId == 1 && b.Definition.Kind == BuildingKind.Mill);
        var second = world.Buildings.Values.Single(b => b.OwnerId == 2 && b.Definition.Kind == BuildingKind.Mill);
        Check(first.Powered && second.Powered, "HQ coverage did not power both players' local solar stations");
        Advance(world, Math.Max(first.Definition.BuildTicks - first.ProgressTicks,
            second.Definition.BuildTicks - second.ProgressTicks));
        Check(world.Economy(1).Energy == 60 && world.Economy(2).Energy == 60,
            "Each completed solar station did not add its own player's 30 power");

        foreach (var unit in world.Units.Values.Where(u => !u.IsZombie)) unit.NextAttackTick = int.MaxValue;
        world.SpawnZombie(new Vector2(80.5f, 59.5f));
        Advance(world, 160);
        Check(first.Infected && world.Economy(1).Energy == 30 && world.Economy(2).Energy == 60,
            "Infection did not stop only the affected player's solar generation");
        foreach (int zombieId in world.Units.Values.Where(u => u.IsZombie).Select(u => u.Id).ToArray())
            world.Destroy(zombieId);
        RunExpect(world, new ProductionCommand(1, 2, first.Id, ProductionAction.Disinfect), CommandResult.Success);
        Check(world.Economy(1).Energy == 60 && world.Economy(2).Energy == 60,
            "Disinfecting the solar station did not restore its owner's power");
        RunExpect(world, new BuildCommand(1, 3, BuildAction.Demolish, BuildingId: first.Id), CommandResult.Success);
        Check(world.Economy(1).Energy == 30 && world.Economy(2).Energy == 60,
            "Removing a solar station changed the other player's independent power balance");
    }
}
