using Godot;
using System;
using System.IO;
using System.Linq;

public partial class ObserverTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override void _Ready()
    {
        try
        {
            TestWorkshopAndQuickSave();
            TestObserverLifecycle();
            GD.Print("ZD_OBSERVER_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_OBSERVER_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void TestWorkshopAndQuickSave()
    {
        var world = BuildingTestMap.CreateEconomy(EconomyMatch.WideGrid, out _);
        world.SetFreeBuild(true);
        world.SetInstantProduction(true);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Workshop, new Vector2I(67, 68)));
        world.Step();
        var workshop = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Workshop);
        Check(workshop.Complete && !world.Economy(1).Unlocked(Product.ObserverResearch) &&
            world.CheckProduction(1, workshop.Id, ProductionAction.Queue, Product.ObserverResearch) == CommandResult.InsufficientResources,
            "A complete Workshop must offer paid Observer research without unlocking it automatically");

        world.SetInstantProduction(false);
        world.SetFreeBuild(false);
        world.IndustryTestSetStock(ObserverCost);
        world.Enqueue(new ProductionCommand(1, 2, workshop.Id, ProductionAction.Queue, Product.ObserverResearch));
        world.Step();
        Check(workshop.Jobs.SequenceEqual([Product.ObserverResearch]) &&
            !world.Economy(1).Unlocked(Product.ObserverResearch) &&
            world.Economy(1).Gold == 0 && world.Economy(1).Wood == 0 &&
            world.Economy(1).Stone == 0 && world.Economy(1).Iron == 0,
            "Observer research did not charge its complete material cost");
        workshop.WorkTicks = EconomyRules.Item(Product.ObserverResearch).Ticks / 2;
        var researchCopy = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out _, buildingTrial: true);
        var researchReplica = researchCopy.Buildings[workshop.Id];
        Check(researchReplica.Jobs.SequenceEqual([Product.ObserverResearch]) &&
            researchReplica.WorkTicks == workshop.WorkTicks &&
            !researchCopy.Economy(1).Unlocked(Product.ObserverResearch),
            "Developer quicksave lost in-progress Observer research or granted it early");

        workshop.WorkTicks = EconomyRules.Item(Product.ObserverResearch).Ticks - 1;
        world.Step();
        Check(workshop.Jobs.Count == 0 && world.Economy(1).Unlocked(Product.ObserverResearch),
            "Observer research did not complete after its full work time");
        world.RemoveBuilding(workshop);
        world.IndustryTestSetStock(ObserverCost);
        Check(world.CheckProduction(1, world.BaseId, ProductionAction.Queue, Product.Observer) == CommandResult.Success,
            "Completed Observer research should persist after removing the Workshop");

        world.SetInstantProduction(false);
        world.Enqueue(new ProductionCommand(1, 3, world.BaseId, ProductionAction.Queue, Product.Observer));
        world.Step();
        Check(world.Buildings[world.BaseId].Jobs.SequenceEqual([Product.Observer]) &&
            world.Economy(1).Gold == 0 && world.Economy(1).Wood == 0 &&
            world.Economy(1).Stone == 0 && world.Economy(1).Iron == 0,
            "Observer roof installation did not charge its second complete material cost");
        var installCopy = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out _, buildingTrial: true);

        installCopy.Enqueue(new ProductionCommand(1, 4, installCopy.BaseId, ProductionAction.CancelLast));
        installCopy.Step();
        Check(installCopy.Buildings[installCopy.BaseId].Jobs.Count == 0 &&
            installCopy.Economy(1) is { Gold: 2000, Wood: 50, Stone: 50, Iron: 50 } &&
            installCopy.Economy(1).Unlocked(Product.ObserverResearch),
            "Quick load lost the paid Observer installation job or over-refunded it");
        world.SetInstantProduction(true);
        world.Step();
        installCopy = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out _, buildingTrial: true);
        Check(installCopy.Buildings[installCopy.BaseId] is { HasObserver: true, Health: 7500 },
            "Completed Observer did not survive quick load");
    }

    private static void TestObserverLifecycle()
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        world.StartEconomy(cooperative: true);
        var baseOne = world.Buildings[world.BaseId];
        var baseTwo = world.Buildings[world.SecondBaseId];

        Check(world.CheckProduction(1, baseOne.Id, ProductionAction.Queue, Product.Observer) == CommandResult.Locked,
            "Observer must remain locked until research completes");

        world.IndustryTestSetTech(1, Product.ObserverResearch);
        world.IndustryTestSetStock(new Price(6999, 100, 100, 150));
        Check(world.CheckProduction(1, baseOne.Id, ProductionAction.Queue, Product.Observer) ==
            CommandResult.InsufficientResources, "Observer must reject a one-gold short account");
        world.IndustryTestSetStock(ObserverCost);
        Check(world.CheckProduction(1, baseOne.Id, ProductionAction.Queue, Product.Observer) == CommandResult.Success,
            "Unlocked Observer with exact materials should be accepted");

        world.IndustryTestSetTech(2, Product.ObserverResearch);
        world.IndustryTestSetStock(ObserverCost, 2);
        var resolved = new System.Collections.Generic.List<CommandResult>();
        world.Resolved += (_, result) => resolved.Add(result);
        world.Enqueue(new ProductionCommand(1, 100, baseOne.Id, ProductionAction.Queue, Product.Observer));
        using var packet = new MemoryStream();
        using var writer = new BinaryWriter(packet);
        LanCommands.Write(writer, new ProductionCommand(2, 100, baseTwo.Id, ProductionAction.Queue, Product.Observer));
        packet.Position = 0;
        using var reader = new BinaryReader(packet);
        var guest = (ProductionCommand)LanCommands.Read(reader);
        Check(guest.Product == Product.Observer && guest.PlayerId == 2, "LAN lost the Observer command");
        world.Enqueue(guest);
        world.Step();
        Check(resolved.TakeLast(2).SequenceEqual([CommandResult.Success, CommandResult.Duplicate]) &&
            baseOne.Jobs.Contains(Product.Observer) && baseTwo.Jobs.Count == 0 &&
            world.Economy(1).Gold == 0 && world.Economy(1).Wood == 0 &&
            world.Economy(1).Stone == 0 && world.Economy(1).Iron == 0 && world.Economy(2).Gold == 7000,
            "The first shared Observer order must reserve one slot and deduct all four materials once");

        Check(world.CheckProduction(1, baseOne.Id, ProductionAction.Queue, Product.Observer) == CommandResult.Duplicate,
            "Existing installation must reserve the unique slot");
        world.Enqueue(new ProductionCommand(1, 101, baseOne.Id, ProductionAction.CancelLast));
        world.Step();
        Check(baseOne.Jobs.Count == 0 && baseOne.WorkTicks == 0 &&
            world.Economy(1) is { Gold: 2000, Wood: 50, Stone: 50, Iron: 50 } &&
            world.CheckProduction(2, baseTwo.Id, ProductionAction.Queue, Product.Observer) == CommandResult.Success,
            "Cancel must refund up to current storage limits and free the team slot");

        world.IndustryTestSetStock(ObserverCost);
        baseOne.Health -= 350;
        int damagedHealth = baseOne.Health;
        world.Enqueue(new ProductionCommand(1, 102, baseOne.Id, ProductionAction.Queue, Product.Observer));
        world.Step();
        for (int i = 0; i < 599; i++) world.Step();
        Check(baseOne.WorkTicks == 600 && baseOne.Jobs.Contains(Product.Observer) && !baseOne.HasObserver,
            "Observer must still be under construction after 600 steps");

        var replica = SnapshotCopy(world, map);
        var lost = SnapshotCopy(world, map);
        lost.RemoveBuilding(lost.Buildings[baseOne.Id]);
        Check(lost.Economy(1).Wood == 0 &&
            lost.CheckProduction(2, baseTwo.Id, ProductionAction.Queue, Product.Observer) == CommandResult.Success,
            "Losing the site must free the slot without a refund");
        var replicaBase = replica.Buildings[baseOne.Id];
        Check(replicaBase.Jobs.Contains(Product.Observer) &&
            replicaBase.WorkTicks == baseOne.WorkTicks && !replicaBase.HasObserver,
            "Snapshot lost in-progress Observer state or exact construction progress");

        for (int i = 0; i < 1199; i++)
        {
            world.Step();
            replica.Step();
        }
        Check(baseOne.WorkTicks == 1799 && !baseOne.HasObserver, "Observer completed too early");
        world.Step();
        replica.Step();
        Check(baseOne.HasObserver && replicaBase.HasObserver &&
            baseOne.Definition.MaxHealth == 7500 &&
            replicaBase.Definition.MaxHealth == baseOne.Definition.MaxHealth &&
            baseOne.Health == damagedHealth + 2500 && replicaBase.Health == baseOne.Health &&
            world.Economy(1) == replica.Economy(1) && world.Economy(2) == replica.Economy(2),
            "Observer must complete after 1800 ticks, preserve lost health and match snapshot continuation");

        var completedReplica = SnapshotCopy(world, map);
        var restoredBase = completedReplica.Buildings[baseOne.Id];
        Check(restoredBase.HasObserver && restoredBase.Health == baseOne.Health &&
            restoredBase.Definition.MaxHealth == baseOne.Definition.MaxHealth,
            "Completed Observer state and health bonus did not survive a snapshot");

        baseTwo.Jobs.Add(Product.Observer);
        try
        {
            SnapshotCopy(world, map);
            throw new Exception("Snapshot accepted a second Observer");
        }
        catch (InvalidDataException) { }
        baseTwo.Jobs.Clear();

        world.RemoveBuilding(baseOne);
        Check(!world.Buildings.ContainsKey(baseOne.Id) &&
            world.CheckProduction(2, baseTwo.Id, ProductionAction.Queue, Product.Observer) == CommandResult.Success,
            "Destroying the completed host must release the shared slot");

        var fresh = new UnitWorld(new TestMap(), rules: EconomyMatch.WideGrid);
        fresh.StartEconomy();
        Check(fresh.Buildings.Values.All(b => !b.HasObserver) &&
            fresh.CheckProduction(1, fresh.BaseId, ProductionAction.Queue, Product.Observer) == CommandResult.Locked,
            "A restarted world must not inherit Observer research or installation state");
    }

    internal static UnitWorld SnapshotCopy(UnitWorld source, TestMap sourceMap)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true))
        {
            sourceMap.WriteTerrain(writer, null);
            source.WriteSnapshot(writer);
        }
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var map = new TestMap();
        Check(map.ReadTerrain(reader, out bool full) && full, "Missing snapshot terrain");
        var replica = new UnitWorld(map, rules: EconomyMatch.WideGrid);
        replica.ReadSnapshot(reader);
        return replica;
    }

    private static Price ObserverCost => new(7000, 100, 100, 150);
}
