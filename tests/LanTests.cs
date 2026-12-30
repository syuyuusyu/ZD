using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

public sealed partial class LanSession
{
    // Simulate a lost edit at the delta collector, before TCP framing.
    internal void DropChange(TerrainChange change) => _changes.Clear();
    internal void RepeatFrame() => SendFrame(true);
}

public partial class LanTests : Node
{
    public override async void _Ready()
    {
        try
        {
            Synchronization();
            PatrolOrders();
            SharedFog();
            CustomRules();
            AbilitySnapshots();
            VaultSnapshots();
            RetaliationAndWallLimit();
            AcidSnapshots();
            HearingSnapshots();
            SweepSnapshots();
            EconomySnapshots();
            SurvivalWaves();
            WarehouseSnapshots();
            MarketSnapshots();
            BankSnapshots();
            IndustrySnapshots();
            GridSnapshots();
            GateSnapshots();
            WatchtowerSnapshots();
            Defeat();
            await Menu();
            GD.Print("ZD_LAN_OK");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr("ZD_LAN_FAILED ", e);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string reason)
    {
        if (!condition) throw new Exception(reason);
    }

    private static void Until(Func<bool> done, Action pump)
    {
        var timer = Stopwatch.StartNew();
        while (!done())
        {
            pump();
            if (timer.ElapsedMilliseconds > 5000) throw new TimeoutException("LAN test timed out");
            Thread.Yield();
        }
    }

    private static void Sync(LanSession host, LanSession guest)
    {
        Until(() => host.AcknowledgedTick == host.World.Tick, () =>
        {
            host.Pump();
            guest.Pump();
            Check(host.Error == null && guest.Error == null, host.Error ?? guest.Error);
        });
        Check(State(host).SequenceEqual(State(guest)), $"Mismatch at tick {host.World.Tick}");
    }

    internal static byte[] State(LanSession session)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        session.Map.WriteTerrain(writer, null);
        session.World.WriteSnapshot(writer);
        return buffer.ToArray();
    }

    private static void PatrolOrders()
    {
        using var host = LanSession.Host(0);
        var origin = new Vector2(10.5f, 10.5f);
        var guard = host.World.Spawn(2, origin);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var target = origin + Vector2.Right * 2;
        guest.Submit(new MoveCommand(2, 1, [guard.Id], target, Kind: UnitOrderKind.Patrol));
        Until(() => host.RemoteSequence == 1, host.Pump);
        bool returned = false;
        for (int i = 0; i < 60; i++)
        {
            host.StepHost();
            Sync(host, guest);
            var remote = guest.World.Units[guard.Id];
            Check(remote.CurrentOrder == UnitOrderKind.Patrol && remote.Destination == guard.Destination,
                "Patrol command or waypoint diverged on the guest");
            if (remote.Destination == origin) returned = true;
            else if (returned && remote.Destination == target) return;
        }
        throw new Exception("LAN patrol did not start its next lap");
    }

    private static void SharedFog()
    {
        using var host = LanSession.Host(0, EconomyMatch.WideGrid, economy: true);
        var world = host.World;
        world.EnableFog();
        var corner = new Vector2I(10, 6);
        var scout = world.Spawn(2, new Vector2(10.5f, 10.5f));
        world.Step();
        var outpostWall = new Vector2I(12, 10);
        Check(world.CheckPlacement(1, BuildingKind.Wall, outpostWall) == CommandResult.Success,
            "Scout did not reveal the initial outpost wall site");
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, outpostWall));
        world.Step();
        Check(host.Map.BuildingAt(outpostWall) != 0, "Could not build the remote vision outpost");
        world.Destroy(scout.Id);
        world.Step();
        var buildingSight = outpostWall + Vector2I.Right * 4;
        var outsideBuildingSight = buildingSight + Vector2I.Right;
        Check(world.Fog.IsExplored(corner) && !world.Fog.IsVisible(corner) &&
            world.Fog.IsVisible(buildingSight) && !world.Fog.IsVisible(outsideBuildingSight),
            "An unfinished outpost wall did not publish its four-cell vision after its scout left");
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var fog = guest.World.Fog;
        Check(fog != null && fog.IsExplored(corner) && !fog.IsVisible(corner) && fog.IsVisible(buildingSight) &&
            !fog.IsVisible(outsideBuildingSight) &&
            world.Fog.Pixels.SequenceEqual(fog.Pixels), "Initial frame lost explored terrain");
        CommandResult? reply = null;
        guest.Confirmed += (_, _, result) => reply = result;
        guest.Submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Wall, corner));
        Until(() => host.RemoteSequence == 1, host.Pump);
        host.StepHost();
        Sync(host, guest);
        Check(reply == CommandResult.Success && host.Map.BuildingAt(corner) != 0 &&
            fog.IsVisible(corner) && world.Fog.Pixels.SequenceEqual(fog.Pixels),
            "Guest construction in remembered terrain did not restore shared vision");
        guest.Submit(new BuildCommand(2, 2, BuildAction.Place, BuildingKind.Wall, buildingSight));
        Until(() => host.RemoteSequence == 2, host.Pump);
        host.StepHost();
        Sync(host, guest);
        Check(reply == CommandResult.Success && host.Map.BuildingAt(buildingSight) != 0 &&
            fog.IsVisible(outsideBuildingSight) && world.Fog.Pixels.SequenceEqual(fog.Pixels),
            "A guest could not build in a host building's shared local vision");
        var black = new Vector2I(22, 10);
        Check(!fog.IsExplored(black), "The remote wall site should start unexplored");
        var preview = guest.World.CheckPlacement(2, BuildingKind.Wall, black);
        Check(preview == CommandResult.Success, $"Unexplored wall preview failed with {preview}");
        Check(!fog.IsExplored(black), "Preview revealed an unexplored site");
        guest.Submit(new BuildCommand(2, 3, BuildAction.Place, BuildingKind.Wall, black));
        Until(() => host.RemoteSequence == 3, host.Pump);
        host.StepHost();
        Sync(host, guest);
        Check(reply == CommandResult.Success && host.Map.BuildingAt(black) != 0 &&
            guest.Map.BuildingAt(black) == host.Map.BuildingAt(black) && fog.IsVisible(black) &&
            world.Fog.Pixels.SequenceEqual(fog.Pixels), "Guest construction in black terrain did not sync");

        var scoutOnly = new Vector2I(6, 12);
        Check(!fog.IsVisible(scoutOnly), "The outposts unexpectedly covered the scout's test cell");
        world.Spawn(1, new Vector2(10.5f, 10.5f));
        host.StepHost();
        Sync(host, guest);
        Check(fog.IsVisible(scoutOnly) && world.Fog.Pixels.SequenceEqual(fog.Pixels),
            "Guest did not gain the host scout's sight on a delta frame");

        var hq = world.Buildings[world.BaseId];
        var edge = new Vector2I(125, 125);
        world.IndustryTestSetTech(1, Product.ObserverResearch);
        world.IndustryTestSetStock(EconomyRules.Item(Product.Observer).Cost);
        host.Submit(new ProductionCommand(1, 2, hq.Id, ProductionAction.Queue, Product.Observer));
        host.StepHost();
        Sync(host, guest);
        Check(!fog.IsExplored(edge), "Observer revealed the map before installation finished");
        hq.WorkTicks = EconomyRules.Item(Product.Observer).Ticks - 1;
        hq.Health -= 100;
        hq.RepairAllowedTick = world.Tick + 40;
        host.StepHost();
        Sync(host, guest);
        var remoteHq = guest.World.Buildings[hq.Id];
        Check(fog.IsVisible(edge) && world.Fog.Pixels.SequenceEqual(fog.Pixels) && remoteHq.HasObserver &&
            remoteHq.Health == hq.Health && remoteHq.RepairAllowedTick == hq.RepairAllowedTick,
            "Observer and repair state did not survive the same LAN snapshot");
        world.RemoveBuilding(hq);
        host.StepHost();
        Sync(host, guest);
        Check(!fog.IsVisible(edge) && fog.IsExplored(edge) && world.Fog.Pixels.SequenceEqual(fog.Pixels),
            "Destroying the Observer did not leave shared exploration memory");
    }

    private static void CustomRules()
    {
        var roster = UnitRules.Default.WithChanges(new Dictionary<(UnitType, string), decimal>
        {
            [(UnitType.Soldier, "MaxHealth")] = 501,
            [(UnitType.Soldier, "Damage")] = 40,
            [(UnitType.Chubby, "RegenFactor")] = 0.02m,
            [(UnitType.Spitter, "Radius")] = 2.25m
        });
        using var host = LanSession.Host(0, roster);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var remote = guest.World;
        Check(remote.Rules.ToJson() == roster.ToJson() && !ReferenceEquals(remote.Rules, roster) &&
            remote.Units.Values.First(u => u.Definition.Type == UnitType.Soldier).Health == 501,
            "Guest did not receive the host rules before its first snapshot");
        var guard = host.World.Spawn(1, new(10, 10));
        var target = host.World.SpawnZombie(new(14, 10), type: UnitType.Chubby);
        host.StepHost();
        Sync(host, guest);
        var copy = remote.Units[target.Id];
        Check(copy.Health == 466 && copy.RegenAtTick == 41, "Wrong custom damage or regeneration timer");
        host.World.Destroy(guard.Id);
        for (int i = 0; i < 100; i++)
        {
            host.StepHost();
            Sync(host, guest);
            if (remote.Tick == 40) Check(copy.Health == 466, "Early healing");
            if (remote.Tick == 41) Check(copy.Health == 476 && copy.RegenAtTick == 61, "First healing pulse");
            if (remote.Tick == 61) Check(copy.Health == 486, "Second healing pulse");
        }
        Check(copy.Health == 500 && copy.RegenAtTick == 0 &&
            UnitRules.Default.For(UnitType.Soldier).MaxHealth == 120, "Regen flag or roster leaked");
    }

    private static void Synchronization()
    {
        using var host = LanSession.Host(0);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var w = host.World;
        var g = guest.World;
        var replies = new List<(int Tick, CommandResult Result)>();
        guest.Confirmed += (tick, cmd, result) =>
        {
            Check(cmd.PlayerId == 2, "Guest identity");
            replies.Add((tick, result));
        };
        void Step(int sequence = 0)
        {
            if (sequence > 0) Until(() => host.RemoteSequence == sequence, host.Pump);
            host.StepHost();
            Sync(host, guest);
        }

        var soldier = g.Units.Values.First(u => u.OwnerId == 2);
        int id = soldier.Id;
        var own = w.Units.Values.First(u => u.OwnerId == 1);
        guest.Submit(new MoveCommand(1, 1, [own.Id], new Vector2(35, 35)));
        guest.Submit(new MoveCommand(2, 2, [id], new Vector2(65, 65)));
        guest.Submit(new MoveCommand(2, 3, [id], new Vector2(61, 67), true, UnitOrderKind.ForceMove));
        guest.Submit(new MoveCommand(2, 4, [id], new Vector2(60, 67), true, UnitOrderKind.AttackMove));
        guest.Submit(new StopCommand(2, 4, [id]));
        guest.Submit(new HoldCommand(2, 5, [own.Id]));
        Check(soldier.Orders.Count == 0, "Guest predicted a command");
        Step(5);
        Check(own.Orders.Count == 0 && !own.Holding && replies[0].Result == CommandResult.Invalid &&
            replies[4].Result == CommandResult.Duplicate && replies[5].Result == CommandResult.Invalid, "Permission or duplicate");
        Check(soldier.Orders.Select(o => o.Kind).SequenceEqual(new[] { UnitOrderKind.Move, UnitOrderKind.ForceMove, UnitOrderKind.AttackMove }), "Mixed queue");
        int delayed = w.Tick;
        guest.Submit(new HoldCommand(2, 6, [id]));
        for (int i = 0; i < 4; i++) host.StepHost();
        Check(!w.Units[id].Holding, "Undelivered command applied");
        Step(6);
        Check(soldier.Holding && soldier.Orders.Count == 0 && replies.Last() == (delayed + 5, CommandResult.Success), "Delayed hold");

        var bridge = new Vector2I(59, 65);
        var rock = new Vector2I(85, 86);
        guest.Submit(new MoveCommand(2, 7, [id], (Vector2)bridge + Vector2.One / 2));
        Step(7);
        for (int i = 0; i < 80 && !soldier.Waiting; i++) Step();
        Check(soldier.Waiting, "Did not wait for bridge");
        var stopped = soldier.Position;
        guest.Submit(new StopCommand(2, 8, [id]));
        Step(8);
        w.EnqueueEdit(bridge, TerrainEdit.BuildBridge);
        Step();
        Check(guest.Map[bridge] == Terrain.Bridge && soldier.Destination == null && soldier.Position == stopped, "Stopped order revived");
        host.Map.Changed += host.DropChange;
        w.EnqueueEdit(bridge, TerrainEdit.RemoveBridge);
        host.StepHost();
        host.Map.Changed -= host.DropChange;
        w.EnqueueEdit(rock, TerrainEdit.PlaceRock);
        host.StepHost();
        Until(() => guest.BytesReceived == host.BytesSent, guest.Pump);
        Check(g.Tick == w.Tick - 2 && guest.Map[bridge] == Terrain.Bridge && guest.Map[rock] == Terrain.Grass, "Partial frame applied");
        Sync(host, guest);
        Check(guest.Corrections == 1 && guest.Map[bridge] == Terrain.Water && guest.Map[rock] == Terrain.Rock, "Full resync");
        w.EnqueueEdit(rock, TerrainEdit.Dig);
        Step();
        Check(guest.Map[rock] == Terrain.Grass && soldier.Position == stopped, "Post-correction delta");

        var a = new Vector2I(82, 82);
        var b = new Vector2I(84, 82);
        host.Submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, a));
        guest.Submit(new BuildCommand(2, 9, BuildAction.Place, BuildingKind.Wall, a));
        guest.Submit(new BuildCommand(2, 10, BuildAction.Place, BuildingKind.Wall, b));
        Step(10);
        int wall = guest.Map.BuildingAt(a), other = guest.Map.BuildingAt(b);
        Check(replies[^2].Result == CommandResult.Occupied && g.Buildings[wall].OwnerId == 1 &&
            g.Buildings[other].OwnerId == 2 && g.Points(1) == 795 && g.Points(2) == 795, "Build race or debit");
        guest.Submit(new BuildCommand(2, 11, BuildAction.Cancel, BuildingId: wall));
        guest.Submit(new BuildCommand(2, 12, BuildAction.Cancel, BuildingId: other));
        guest.Submit(new BuildCommand(2, 12, BuildAction.Cancel, BuildingId: other));
        guest.Submit(new BuildCommand(2, 13, BuildAction.Demolish, BuildingId: w.SecondBaseId));
        var attacker = w.SpawnZombie(new Vector2(81.8f, 82.5f));
        Step(13);
        Check(g.Units[attacker.Id].State == ZombieState.Windup && g.Units[attacker.Id].TargetId == wall &&
            g.Buildings[wall].Health == 300, "Client did not observe melee windup");
        for (int i = 0; i < attacker.Definition.Weapon.WindupTicks; i++) Step();
        Check(replies[^4].Result == CommandResult.Forbidden && replies[^2].Result == CommandResult.Duplicate &&
            replies[^1].Result == CommandResult.Forbidden && g.Points(2) == 800 && !g.Buildings.ContainsKey(other) &&
            g.Buildings[wall].Health == 290, "Damage, permission or refund");

        guest.Submit(new ReadyCommand(2, 14, 2));
        guest.Submit(new ReadyCommand(2, 15, 1));
        guest.Submit(new ReadyCommand(2, 16, 1));
        w.RequestWave();
        Step(16);
        Check(replies[^3].Result == CommandResult.Invalid && g.Phase == DefensePhase.Preparing && g.ReadyMask == 2, "Ready bypass");
        host.Submit(new ReadyCommand(1, 2, 1));
        foreach (var unit in w.Units.Values.Where(u => !u.IsZombie).ToArray())
            w.SpawnZombie(unit.Position).Health = 1;
        Step();
        int deaths = g.Events.Count(e => e.Kind == CombatEventKind.Death);
        Check(g.Phase == DefensePhase.Fighting && g.ReadyMask == 0 && g.TotalSpawned == 50 && deaths == 100, $"Wave or deaths {deaths}");
        var site = (Vector2I)own.Position;
        guest.Submit(new BuildCommand(2, 17, BuildAction.Place, BuildingKind.Wall, site));
        Step(17);
        int reservation = guest.Map.BuildingAt(site);
        Check(g.Buildings[reservation].Clearing, "Teammate did not vacate");
        guest.Submit(new BuildCommand(2, 18, BuildAction.Pause, BuildingId: reservation));
        Step(18);
        Check(g.Buildings[reservation].Paused, "Pause");
        guest.Submit(new BuildCommand(2, 19, BuildAction.Resume, BuildingId: reservation));
        Step(19);
        Check(!g.Buildings[reservation].Paused, "Resume");
        int repeated = 0;
        guest.FrameApplied += () => repeated++;
        host.RepeatFrame();
        Until(() => guest.BytesReceived == host.BytesSent, guest.Pump);
        Check(repeated == 0 && replies.Count == 21, "Replayed snapshot effects");
        GD.Print($"ZD_LAN_SYNC tick={g.Tick} deaths={deaths} terrain={guest.Map.TerrainVersion} corrections={guest.Corrections} delayed_steps=4");
        guest.Dispose();
        Until(() => host.Error != null, host.Pump);
        host.StepHost();
        Check(!host.Connected && w.Tick == g.Tick, "Disconnected room advanced");
    }

    private static void AbilitySnapshots()
    {
        using var host = LanSession.Host(0);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var world = host.World;
        ReplayScenarios.SpawnAbilities(world);
        int Id(UnitType type) => world.Units.Values.Single(u => u.Definition.Type == type && u.Position.Y == 10).Id;
        int sniper = Id(UnitType.Sniper), flamer = Id(UnitType.Flamer), rocket = Id(UnitType.RocketTrooper);
        int ally = Id(UnitType.Soldier);
        host.StepHost();
        Sync(host, guest);
        var units = guest.World.Units;
        Check(units[sniper].Veteran && units[sniper].NextAttackTick == 45 && units[rocket].MeleeMode &&
            units[ally].BurnSourceId == flamer && units[ally].Burning && units[ally].RegenAtTick > 1,
            "Guest missed promotion, weapon switch, burn or regen delay");
        host.Submit(new MoveCommand(1, 1, [flamer], new Vector2(3, 10), Kind: UnitOrderKind.ForceMove));
        guest.Submit(new MoveCommand(2, 1, [ally], new Vector2(11, 27), Kind: UnitOrderKind.ForceMove));
        Until(() => host.RemoteSequence == 1, host.Pump);
        for (int i = 0; i < 20; i++)
        {
            host.StepHost();
            Sync(host, guest);
        }
        Check(!units[ally].Burning && units[ally].BurnSourceId == 0 && units[ally].NextBurnTick == 0 &&
            units[ally].HealthHundredths == 10600, $"Guest burn={units[ally].Burning}, hp={units[ally].HealthHundredths}");
    }

    private static void RetaliationAndWallLimit()
    {
        using var host = LanSession.Host(0);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        void Step()
        {
            host.StepHost();
            Sync(host, guest);
        }

        var shooter = host.World.Spawn(2, new(24.5f, 10.5f), UnitType.Sniper);
        var zombie = host.World.SpawnZombie(new(31.5f, 10.5f), true, UnitType.Chubby);
        for (int i = 0; i < 3; i++)
            host.Submit(new BuildCommand(1, i + 1, BuildAction.Place, BuildingKind.Wall, new(10 + i, 11)));
        Step();
        var remote = guest.World.Units[zombie.Id];
        Check(remote.AggroSourceId == shooter.Id && remote.AggroUntilTick == guest.World.Tick + 60 &&
            remote.TargetId == shooter.Id, "Guest missed the ranged attacker or retaliation deadline");

        // Both last cells are legal in the previous frame. The host wins the step's command order.
        var gap = new Vector2I(11, 10);
        int budget = guest.World.Points(2);
        Check(guest.World.CheckPlacement(2, BuildingKind.Wall, gap) == CommandResult.Success, "Gap already blocked");
        CommandResult? result = null;
        guest.Confirmed += (_, _, reply) => result = reply;
        host.Submit(new BuildCommand(1, 4, BuildAction.Place, BuildingKind.Wall, new(11, 12)));
        guest.Submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Wall, gap));
        Until(() => host.RemoteSequence == 1, host.Pump);
        host.World.Destroy(shooter.Id);
        Step();
        Check(remote.AggroSourceId == 0 && remote.AggroUntilTick == 0 && remote.TargetId != shooter.Id,
            "Guest retained a dead shooter on a reused zombie");
        Check(result == CommandResult.WallTooThick && guest.World.Points(2) == budget &&
            guest.Map.BuildingAt(gap) == 0 && guest.World.CheckPlacement(2, BuildingKind.Wall, gap) == result,
            "Same-step wall intersection rejection, guest budget or preview diverged");
    }

    private static void HearingSnapshots()
    {
        using var host = LanSession.Host(0);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        void Step()
        {
            host.StepHost();
            Sync(host, guest);
        }

        var beast = host.World.SpawnZombie(new(30.5f, 10.5f), type: UnitType.Behemoth);
        var giant = host.World.SpawnZombie(new(10.5f, 21.5f), type: UnitType.Giant);
        giant.Approach = giant.Position;
        giant.NextWanderTick = int.MaxValue;
        host.Submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new(10, 10)));
        Step();
        var distant = guest.World.Units[beast.Id];
        var near = guest.World.Units[giant.Id];
        var noise = guest.World.Events.Single(e => e.Kind == CombatEventKind.Noise);
        Check(noise.Amount == 12 && distant.Investigation == null && near.Investigation == null,
            "Guest consumed construction noise on the emission tick");
        Step();
        Check(distant.State == ZombieState.Investigate && distant.Investigation == noise.From &&
            near.State == ZombieState.Wander && near.Investigation == null,
            "Remote hearing did not distinguish a distant behemoth from a nearby giant");
        var guard = host.World.Spawn(2, new(10.5f, 26.5f));
        Step();
        Step();
        Check(distant.Position.X < 30.5f && distant.Investigation == noise.From &&
            near.AggroSourceId == guard.Id && near.TargetId == guard.Id && near.State == ZombieState.Chase,
            "Guest lost investigation progress or ignored a hit on the giant");
        host.World.Destroy(beast.Id);
        Step();
        Check(!guest.World.Units.ContainsKey(beast.Id), "Guest retained a removed listener");
    }

    private static void SweepSnapshots()
    {
        var rules = UnitRules.Default.WithChanges(new Dictionary<(UnitType, string), decimal>
        {
            [(UnitType.Giant, "Radius")] = 4.25m,
            [(UnitType.Giant, "ArcDegrees")] = 90
        });
        using var host = LanSession.Host(0, rules);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var giant = host.World.SpawnZombie(new(10, 10), type: UnitType.Giant);
        var guard = host.World.Spawn(2, new(11, 10));
        var victim = host.World.SpawnZombie(new(14.125f, 10), type: UnitType.Runner);
        victim.Approach = victim.Position;
        victim.NextWanderTick = int.MaxValue;
        for (int i = 0; i <= giant.Definition.Weapon.WindupTicks; i++)
        {
            host.StepHost();
            Sync(host, guest);
            if (i == 0)
                Check(guest.World.Units[giant.Id].State == ZombieState.Windup &&
                    guest.World.Rules.For(UnitType.Giant).Weapon is { Radius: 4.25f, ArcDegrees: 90 },
                    "Guest lost custom sweep rules or windup");
        }
        var swing = guest.World.Events.Single(e => e.Kind == CombatEventKind.Sweep);
        Check(swing.SourceId == giant.Id && swing.TargetId == guard.Id && swing.Amount == (int)UnitType.Giant &&
            swing.From == giant.Position && swing.To == guard.Position &&
            !guest.World.Units.ContainsKey(victim.Id) &&
            guest.World.Events.Any(e => e.Kind == CombatEventKind.Death && e.SourceId == giant.Id && e.TargetId == victim.Id),
            "Guest lost sweep aim, type or friendly casualty");
    }

    private static void AcidSnapshots()
    {
        using var host = LanSession.Host(0);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        void Step()
        {
            host.StepHost();
            Sync(host, guest);
        }

        var source = host.World.SpawnZombie(new(10.5f, 10.5f), type: UnitType.Spitter);
        var guard = host.World.Spawn(2, new(14.5f, 10.5f));
        for (int i = 1; i <= 2; i++)
            host.Submit(new BuildCommand(1, i, BuildAction.Place, BuildingKind.Wall, new(11 + i, 10)));
        Step();
        var peer = guest.World;
        var shot = peer.AcidShots.Single();
        Check(shot.SourceId == source.Id && shot.From == source.Position && shot.To == guard.Position &&
            shot.ImpactTick == peer.Tick + UnitWorld.AcidFlightTicks &&
            peer.Events.Any(e => e.Kind == CombatEventKind.AcidLaunch && e.TargetId == guard.Id),
            "Acid launch did not cross two walls");
        host.World.Destroy(source.Id);
        for (int i = 1; i < UnitWorld.AcidFlightTicks; i++)
        {
            Step();
            Check(!peer.Units.ContainsKey(source.Id) && peer.AcidShots.Single() == shot &&
                peer.Units[guard.Id].Health == 120, "Guest lost an in-flight shot or applied damage early");
        }
        Step();
        Check(peer.AcidShots.Count == 0 && peer.Units[guard.Id].Health == 105 &&
            peer.Buildings[guest.Map.BuildingAt(new(13, 10))].Health == 270 &&
            peer.Buildings[guest.Map.BuildingAt(new(12, 10))].Health == 300 &&
            peer.Events.Count(e => e.Kind == CombatEventKind.AcidImpact && e.SourceId == source.Id) == 1,
            "Guest missed acid impact, poison resistance or footprint damage");
    }

    private static void VaultSnapshots()
    {
        using var host = LanSession.Host(0);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        void Step()
        {
            host.StepHost();
            Sync(host, guest);
        }

        var start = new Vector2(10.5f, 10.5f);
        var zombie = host.World.SpawnZombie(start, type: UnitType.Vaulter);
        host.Submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new(11, 10)));
        Step();
        var remote = guest.World.Units[zombie.Id];
        Check(remote.State == ZombieState.Vaulting && remote.TargetId == guest.Map.BuildingAt(new(11, 10)) &&
              remote.VaultEndTick == guest.World.Tick + UnitWorld.VaultTicks, "Guest missed vault start");

        // Thicken the barrier while the host is waiting to land.
        guest.Submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Wall, new(12, 10)));
        Until(() => host.RemoteSequence == 1, host.Pump);
        var guard = host.World.Spawn(2, new Vector2(13.5f, 10.5f));
        for (int i = 0; i < UnitWorld.VaultTicks; i++) Step();
        var defender = guest.World.Units[guard.Id];
        Check((Vector2I)remote.Position == (Vector2I)defender.Position && remote.PreviousPosition == start &&
              remote.Position.DistanceTo(defender.Position) >= 0.4f &&
              remote.VaultEndTick == 0 && remote.VaultDirection == Vector2I.Right &&
              remote.VaultLanding == new Vector2I(13, 10) && remote.TargetId == defender.Id &&
              remote.State == ZombieState.Windup, "Guest missed landing beside the soldier behind two walls");
        for (int i = 0; i < remote.Weapon.WindupTicks; i++) Step();
        Check(defender.HealthHundredths == 10200 &&
              guest.World.Buildings[guest.Map.BuildingAt(new(11, 10))].Health == BuildingDefinition.Wall.MaxHealth,
              "Guest missed the melee hit on the soldier or recorded spurious wall damage");
    }

    private static void GridSnapshots()
    {
        using var host = LanSession.Host(0, economy: true);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        while (host.World.Tick < ReplayScenarios.Duration("grid"))
        {
            if (ReplayScenarios.GridCommand(host.World) is { } command)
            {
                if (command.PlayerId == 1) host.Submit(command);
                else
                {
                    guest.Submit(command);
                    Until(() => host.RemoteSequence == command.Sequence, host.Pump);
                }
            }
            host.StepHost();
            Sync(host, guest);
            ReplayScenarios.ObserveGrid(host.World);
            ReplayScenarios.ObserveGrid(guest.World);
        }
        ReplayScenarios.Check("grid", guest.World, guest.Map);
    }

    private static void WatchtowerSnapshots()
    {
        using var host = LanSession.Host(0, economy: true);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        void Submit(IWorldCommand command)
        {
            guest.Submit(command);
            Until(() => host.RemoteSequence == command.Sequence, host.Pump);
            host.StepHost();
            Sync(host, guest);
        }

        var cell = new Vector2I(68, 65);
        Submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.WoodWatchtower, cell));
        var tower = host.World.Buildings[host.Map.BuildingAt(cell)];
        tower.ProgressTicks = tower.Definition.BuildTicks;
        var guard = host.World.Spawn(2, tower.Center + Vector2.Down);
        Submit(new GarrisonCommand(2, 2, [guard.Id], tower.Id));
        var copy = guest.World.Units[guard.Id];
        Check(copy.GarrisonId == tower.Id && !copy.Garrisoned, "Guest missed its reserved watchtower slot");
        for (int i = 0; i < 80 && !guard.Garrisoned; i++)
        {
            host.StepHost();
            Sync(host, guest);
        }
        Check(copy.Garrisoned && copy.Position == tower.Center, "Guest did not enter its own watchtower");
        tower.Health = 300;
        tower.RepairAllowedTick = host.World.Tick + 2;
        var stock = host.World.Economy(2);
        Submit(new BuildCommand(2, 3, BuildAction.Repair, BuildingId: tower.Id));
        var remote = guest.World.Buildings[tower.Id];
        Check(remote.Health == 300 && remote.RepairAllowedTick == tower.RepairAllowedTick &&
            guest.World.Economy(2).Gold == stock.Gold, "Premature repair changed stock or lost its deadline");
        Submit(new BuildCommand(2, 4, BuildAction.Repair, BuildingId: tower.Id));
        var paid = guest.World.Economy(2);
        Check(remote.Health == 600 && paid.Gold == stock.Gold - 13 && paid.Wood == stock.Wood - 3,
            "Remote repair did not charge the exact damaged fraction at the deadline");
        Submit(new BuildCommand(2, 5, BuildAction.Demolish, BuildingId: tower.Id));
        Check(copy.GarrisonId == 0 && !copy.Garrisoned && copy.Health > 0, "Stale occupant after demolition");
    }

    private static void GateSnapshots()
    {
        using var host = LanSession.Host(0, economy: true);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var center = new Vector2I(68, 65);
        var endpoint = new Vector2I(67, 66);
        var ranger = host.World.Units.Values.Single(u => u.Position == new Vector2(68.5f, 65.5f));
        guest.Submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.WoodGate, center,
            Direction: GateDirection.DiagonalUp));
        Until(() => host.RemoteSequence == 1, host.Pump);
        host.StepHost();
        Sync(host, guest);
        int id = guest.Map.BuildingAt(endpoint);
        Check(id != 0 && guest.Map.BuildingAt(center) == id && guest.Map.BuildingAt(new(69, 64)) == id &&
            guest.Map.BuildingAt(new(69, 66)) == 0 && guest.World.Buildings[id].OwnerId == 2 &&
            guest.World.Buildings[id].ProgressTicks == 1 && ranger.Position == new Vector2(68.5f, 65.5f) &&
            guest.Map.IsWalkable(endpoint, friendly: true) && !guest.Map.IsWalkable(endpoint),
            "Guest gate displaced an ally or lost its diagonal footprint");
        guest.Submit(new BuildCommand(2, 2, BuildAction.Cancel, BuildingId: id));
        Until(() => host.RemoteSequence == 2, host.Pump);
        host.StepHost();
        Sync(host, guest);
        Check(guest.Map.IsWalkable(endpoint) && host.Map.IsWalkable(center) &&
            guest.World.Economy(2).Wood == EconomyRules.Initial.Wood, "Gate cancellation left a blocked tile or lost wood");
    }

    private static void EconomySnapshots()
    {
        using var host = LanSession.Host(0, EconomyMatch.WideGrid, economy: true);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var world = host.World;
        var peer = guest.World;
        var replies = new List<CommandResult>();
        guest.Confirmed += (_, command, result) =>
        {
            Check(command.PlayerId == 2, "Guest production was attributed to the wrong seat");
            replies.Add(result);
        };
        void Step(int sequence = 0)
        {
            if (sequence > 0) Until(() => host.RemoteSequence == sequence, host.Pump);
            host.StepHost();
            Sync(host, guest);
        }
        Check(peer.EconomyEnabled && peer.Economy(2).Gold == 100 && peer.Difficulty == HordeDifficulty.Maximum &&
            peer.SecondsLeft == 1080 && peer.WaveCount == 10, "Economy handshake");
        guest.Submit(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tent, new(10, 10)));
        host.Submit(new ReadyCommand(1, 1, 1));
        Step(1);
        int site = guest.Map.BuildingAt(new(10, 10));
        Check(peer.Buildings[site].OwnerId == 2 && peer.Economy(2).Gold == 70 && peer.Economy(1).Gold == 100,
            "Guest debited the wrong player");
        while (!world.Buildings[site].Complete) Step();
        world.SpawnZombie(new(9.75f, 10.5f), type: UnitType.Chubby);
        for (int i = 0; i < 60 && !peer.Buildings[site].Infected; i++) Step();
        Check(peer.Buildings[site].Infected && peer.ZombieCount == 2 && peer.Economy(2).Workers == 5,
            "Guest missed infection or lost worker correction");
        foreach (var unit in world.Units.Values.Where(u => u.IsZombie).ToArray()) world.Destroy(unit.Id);
        CommandResult local = CommandResult.Success;
        host.Confirmed += (_, _, result) => local = result;
        host.Submit(new ProductionCommand(1, 2, site, ProductionAction.Disinfect));
        guest.Submit(new ProductionCommand(2, 2, site, (ProductionAction)255));
        Step(2);
        Check(local == CommandResult.Forbidden && replies.Last() == CommandResult.Invalid && peer.Buildings[site].Infected,
            "Foreign or malformed production accepted");
        guest.Submit(new ProductionCommand(2, 3, site, ProductionAction.Disinfect));
        guest.Submit(new ProductionCommand(2, 3, site, ProductionAction.Disinfect));
        guest.Submit(new ProductionCommand(2, 4, site, ProductionAction.Queue, (Product)255));
        Step(4);
        Check(replies.TakeLast(3).SequenceEqual(new[] { CommandResult.Success, CommandResult.Duplicate, CommandResult.Invalid }) &&
            !peer.Buildings[site].Infected && peer.Economy(2).Gold == 61 && peer.Economy(2).Workers == 7, "Disinfection replication");
        Check(peer.ReadyMask == 1 && peer.Phase == DefensePhase.Preparing, "One seat started wave one");
        Vector2I timber = new(89, 70), mill = new(90, 70), rival = new(90, 65);
        Check(guest.Map[timber] == Terrain.Forest && !guest.Map.IsWalkable(timber) &&
            guest.Map[new(93, 69)] == Terrain.Stone && guest.Map[new(93, 72)] == Terrain.Iron &&
            guest.Map[new(41, 64)] == Terrain.Dirt && guest.Map[new(95, 82)] == Terrain.Gold &&
            peer.HarvestAt(BuildingKind.Quarry, new(94, 80)) == new Harvest(Gold: 50) &&
            peer.HarvestAt(BuildingKind.Quarry, new(93, 70)) == new Harvest(Stone: 5, Iron: 5),
            "Guest did not receive the same deposits");
        while (world.Tick < 2 * EconomyRules.Period) Step();
        int gold = peer.Economy(2).Gold;
        Check(peer.CheckPlacement(2, BuildingKind.Sawmill, rival) == CommandResult.Success,
            "Rival site should be valid before the first reservation");
        host.Submit(new BuildCommand(1, 3, BuildAction.Place, BuildingKind.Sawmill, mill));
        guest.Submit(new BuildCommand(2, 5, BuildAction.Place, BuildingKind.Sawmill, rival));
        Step(5);
        int owner = guest.Map.BuildingAt(mill);
        Check(replies.Last() == CommandResult.CollectionOverlap && peer.Economy(2).Gold == gold &&
            owner > 0 && peer.CollectorAt(BuildingKind.Sawmill, timber) == owner &&
            peer.CheckPlacement(2, BuildingKind.Sawmill, rival) == CommandResult.CollectionOverlap,
            "Same-step cross-owner claim or authoritative preview mismatch");
        host.Submit(new BuildCommand(1, 4, BuildAction.Cancel, BuildingId: owner));
        Step();
        Check(peer.CollectorAt(BuildingKind.Sawmill, timber) == 0 &&
            peer.CheckPlacement(2, BuildingKind.Sawmill, rival) == CommandResult.Success, "Guest retained cancelled area");
        guest.Submit(new BuildCommand(2, 6, BuildAction.Place, BuildingKind.Sawmill, mill));
        Step(6);
        int millId = guest.Map.BuildingAt(mill);
        int firstBatch = world.Tick - 1 + peer.Buildings[millId].Definition.BuildTicks + EconomyRules.HarvestPeriod;
        while (world.Tick < firstBatch - 1) Step();
        Check(peer.Buildings[millId].HarvestTicks == EconomyRules.HarvestPeriod - 1 && peer.Economy(2).Wood == 20,
            "Guest's independent wood timer paid early or diverged");
        Step();
        Check(peer.Economy(2) == world.Economy(2) && peer.Economy(2).Wood == 30 &&
            peer.Economy(2).WoodRate == 10 && peer.Economy(1).Wood == 20, "Harvest diverged after claim transfer");
        Vector2I shore = new(59, 67);
        int food = peer.Economy(2).Food;
        guest.Submit(new BuildCommand(2, 7, BuildAction.Place, BuildingKind.Fisher, new(60, 67)));
        Step(7);
        Check(replies.Last() == CommandResult.NeedsWater, "Diagonal shoreline allowed by host");
        guest.Submit(new BuildCommand(2, 8, BuildAction.Place, BuildingKind.Fisher, shore));
        Step(8);
        int lodge = guest.Map.BuildingAt(shore);
        Check(lodge != 0 && peer.Buildings[lodge].Harvest == new Harvest(Food: 15) &&
            peer.CollectorAt(BuildingKind.Fisher, new(56, 64)) == lodge &&
            peer.CheckPlacement(1, BuildingKind.Fisher, new(58, 69)) == CommandResult.CollectionOverlap &&
            peer.CheckPlacement(1, BuildingKind.Hunter, new(61, 67)) == CommandResult.Success,
            "Fishing reservations or preview diverged on guest");
        for (int i = 1; i < EconomyRules.Building(BuildingKind.Fisher).Definition.BuildTicks; i++) Step();
        Check(peer.Economy(2).Food == food + 15 && peer.Economy(2) == world.Economy(2),
            "Fishing food did not reach the guest account");
        // Connect both players' construction sites into one strip, then try a diagonal turn.
        for (int i = 0; i < 3; i++)
            host.Submit(new BuildCommand(1, 5 + i, BuildAction.Place, BuildingKind.Tent, new(90 + i * 2, 54)));
        Step();
        for (int i = 0; i < 3; i++)
            guest.Submit(new BuildCommand(2, 9 + i, BuildAction.Place, BuildingKind.Tent, new(90 + i * 2, 56)));
        Step(11);
        var corner = new Vector2I(96, 58);
        Check(replies.TakeLast(3).All(r => r == CommandResult.Success) &&
            peer.CheckPlacement(2, BuildingKind.Tent, corner) == CommandResult.TentTooDeep &&
            peer.CheckPlacement(2, BuildingKind.Tent, corner + Vector2I.Down) == CommandResult.Success,
            "Guest preview missed the shared two-row limit or the one-cell break");
        int beforeTurn = peer.Economy(2).Gold;
        guest.Submit(new BuildCommand(2, 12, BuildAction.Place, BuildingKind.Tent, corner));
        Step(12);
        Check(replies.Last() == CommandResult.TentTooDeep && peer.Economy(2).Gold == beforeTurn &&
            guest.Map.BuildingAt(corner) == 0, "Rejected turn consumed gold or occupied land");
        // A guest's gold seam is independent of both the HQ and its older sawmill.
        for (int i = 0; i < EconomyRules.Building(BuildingKind.Tent).Definition.BuildTicks; i++) Step();
        Vector2I mine = new(94, 80);
        guest.Submit(new BuildCommand(2, 13, BuildAction.Place, BuildingKind.Quarry, mine));
        Step(13);
        int quarryId = guest.Map.BuildingAt(mine);
        Check(replies.Last() == CommandResult.Success && quarryId != 0 &&
            peer.Buildings[quarryId].Harvest == new Harvest(Gold: 50), "Guest missed gold mine placement");
        int firstGold = world.Tick - 1 + peer.Buildings[quarryId].Definition.BuildTicks + EconomyRules.HarvestPeriod;
        while (world.Tick < firstGold - 1) Step();
        int beforeMine = peer.Economy(2).Gold;
        Check(peer.Economy(2).MineGoldRate == 50 && peer.Buildings[quarryId].HarvestTicks == EconomyRules.HarvestPeriod - 1 &&
            peer.Buildings[millId].HarvestTicks != peer.Buildings[quarryId].HarvestTicks &&
            firstGold % EconomyRules.Period != 0, "Mine and sawmill timers were not independent");
        Step();
        Check(peer.Economy(2).Gold == beforeMine + 50 && peer.Economy(2) == world.Economy(2) &&
            peer.Buildings[quarryId].HarvestTicks == 0, "Gold batch or next harvest phase diverged");
        guest.Submit(new ReadyCommand(2, 14, 1));
        Step(14);
        Check(peer.Phase == DefensePhase.Fighting && peer.TotalSpawned == 50, "Cooperative start failed");
    }

    private static void SurvivalWaves()
    {
        using var host = LanSession.Host(0, economy: true, difficulty: HordeDifficulty.Standard);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var world = host.World;
        var peer = guest.World;
        Check(peer.Difficulty == HordeDifficulty.Standard && peer.WaveSize == 25, "Guest missed host density");
        var walker = world.SpawnZombie(new(20.5f, 65.5f), type: UnitType.Walker);
        for (int wave = 1; wave <= 10; wave++)
        {
            host.Submit(new ReadyCommand(1, wave, wave));
            guest.Submit(new ReadyCommand(2, wave, wave));
            Until(() => host.RemoteSequence == wave, host.Pump);
            do
            {
                host.StepHost();
                Sync(host, guest);
                Check(peer.Wave == wave && peer.Phase == DefensePhase.Fighting && peer.ReadyMask == 0 &&
                    peer.WaveSize == world.WaveSize, "Guest diverged during the survival wave");
                if (world.Units.ContainsKey(walker.Id))
                {
                    var remote = peer.Units[walker.Id];
                    Check(remote.Assailant == (wave == 10) && (wave != 10 || remote.AssaultBaseId == world.SecondBaseId),
                        "Guest missed the walker switching to the nearer headquarters");
                }
                foreach (var unit in world.Units.Values.Where(u => u.Assailant).ToArray()) world.Destroy(unit.Id);
            } while (world.PendingSpawns > 0);
            host.StepHost();
            Sync(host, guest);
        }
        Check(peer.Phase == DefensePhase.Victory && peer.TotalSpawned == 8525 && peer.MobilizedCount == 1, "Guest missed the final wave");
    }

    private static void WarehouseSnapshots()
    {
        using var host = LanSession.Host(0, EconomyMatch.WideGrid, economy: true, difficulty: HordeDifficulty.Trial);
        var world = host.World;
        // Prepare an established colony before the initial full snapshot.
        while (world.Tick < 25 * EconomyRules.Period)
        {
            if (world.Tick < 16 * EconomyRules.Period) EconomyMatch.Issue(world, 1, world.Submit);
            world.Step();
        }
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var peer = guest.World;
        void NextFrame(int steps)
        {
            for (int i = 1; i < steps; i++) world.Step();
            host.StepHost();
            Sync(host, guest);
        }
        Vector2I site = new(83, 76), lodge = new(83, 69);
        guest.Submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Hunter, lodge));
        Until(() => host.RemoteSequence == 1, host.Pump);
        host.Submit(new BuildCommand(1, 5000, BuildAction.Place, BuildingKind.Warehouse, site));
        NextFrame(1);
        int id = guest.Map.BuildingAt(site);
        Check(id != 0 && guest.Map.BuildingAt(lodge) != 0, $"Warehouse LAN opening failed: {world.Economy(1)}");
        NextFrame(peer.Buildings[id].Definition.BuildTicks - 2);
        int food = peer.Economy(2).Food;
        Check(peer.Economy(1).Capacity == 50 && peer.Economy(1).WoodRate == 10, "Warehouse active before completion");
        NextFrame(1);
        Check(peer.Economy(1).Capacity == 100 && peer.Economy(2).Capacity == 50 &&
            peer.Economy(1).WoodRate == 12 && peer.Economy(2).Food > food &&
            peer.Economy(2) == world.Economy(2), "Host warehouse did not share production with guest");
        NextFrame(9 * EconomyRules.Period);
        var stock = peer.Economy(1);
        Check(stock.Wood > 50 && stock.Gold > 2000 && stock == world.Economy(1), "Expanded stock diverged");
        host.Submit(new BuildCommand(1, 5001, BuildAction.Demolish, BuildingId: id));
        NextFrame(1);
        Check(peer.Economy(1).Wood == stock.Wood && peer.Economy(1).Gold == stock.Gold &&
            peer.Economy(1).Capacity == 50 && peer.Economy(2).Food == food &&
            peer.Economy(1) == world.Economy(1), "Warehouse demolition lost stock or left a stale guest bonus");
    }

    private static void MarketSnapshots()
    {
        using var host = LanSession.Host(0, EconomyMatch.WideGrid, economy: true, difficulty: HordeDifficulty.Trial);
        var world = host.World;
        while (world.Tick < ReplayScenarios.MarketStart)
        {
            ReplayScenarios.MarketOpening(world, world.Submit);
            world.Step();
        }
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var peer = guest.World;
        void StepTo(int tick)
        {
            while (world.Tick < tick - 1) world.Step();
            host.StepHost();
            Sync(host, guest);
            Check(peer.Economy(1) == world.Economy(1) && peer.Economy(2) == world.Economy(2),
                "Market accounts diverged");
        }
        Check(peer.Economy(1).Unlocked(Product.Markets) && !peer.Economy(2).Unlocked(Product.Markets),
            "Market research was not private to the host");
        ReplayScenarios.MarketOpening(world, host.Submit);
        guest.Submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Tent, new(85, 51)));
        Until(() => host.RemoteSequence == 1, host.Pump);
        StepTo(ReplayScenarios.MarketComplete - 1);
        int id = guest.Map.BuildingAt(new(84, 54));
        Check(id != 0 && peer.Economy(1).MarketCount == 1 && peer.Economy(2).MarketFoodSaved == 0,
            $"Market site missing or active early: {world.Economy(1)}");
        StepTo(ReplayScenarios.MarketComplete);
        ReplayScenarios.Observe("market", peer);
        var before = peer.Economy(1);
        var guestBefore = peer.Economy(2);
        Check(guestBefore.MarketFoodSaved == 1 && guestBefore.ActiveMarkets == 0 && before.MarketFoodSaved == 20,
            $"Shared food or local pricing mismatch: {before}, {guestBefore}");
        CommandResult? denied = null;
        guest.Confirmed += (_, _, result) => denied = result;
        guest.Submit(new ProductionCommand(1, 2, id, ProductionAction.Sell, Product.Iron));
        Until(() => host.RemoteSequence == 2, host.Pump);
        host.Submit(new ProductionCommand(1, 5003, id, ProductionAction.Buy, Product.Stone));
        host.Submit(new ProductionCommand(1, 5004, id, ProductionAction.Sell, Product.Wood));
        StepTo(world.Tick + 1);
        ReplayScenarios.Observe("market", peer);
        Check(denied == CommandResult.Forbidden && peer.Economy(2) == guestBefore &&
            peer.Economy(1).Gold == before.Gold - 195, "Guest traded on host market or host paid wrong price");
        var quarry = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Quarry);
        StepTo(world.Tick + EconomyRules.HarvestPeriod - quarry.HarvestTicks);
        Check(peer.Economy(1).Gold == before.Gold - 195 + 20 && peer.Economy(1).Iron == 50,
            "Five surplus iron did not sell at the next quarry delivery");
        host.Submit(new BuildCommand(1, 5005, BuildAction.Demolish, BuildingId: id));
        StepTo(world.Tick + 1);
        Check(peer.Economy(1).ActiveMarkets == 0 && peer.Economy(2).Food == guestBefore.Food - 1,
            "Guest retained a market benefit after demolition");
    }

    private static void BankSnapshots()
    {
        using var host = LanSession.Host(0, EconomyMatch.WideGrid, economy: true, difficulty: HordeDifficulty.Trial);
        var world = host.World;
        // Join during bank research. P2 places its own tent through the live connection.
        while (world.Tick < 58 * EconomyRules.Period + 1)
        {
            ReplayScenarios.BankOpening(world, cmd => { if (cmd.PlayerId == 1) world.Submit(cmd); });
            world.Step();
        }
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var peer = guest.World;
        void StepTo(int tick)
        {
            while (world.Tick < tick - 1) world.Step();
            host.StepHost();
            Sync(host, guest);
            Check(peer.Economy(1) == world.Economy(1) && peer.Economy(2) == world.Economy(2),
                $"Bank accounts diverged at {tick}");
        }
        var workshop = peer.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.StoneWorkshop);
        Check(peer.Economy(1).Unlocked(Product.StoneWorkshops) && !peer.Economy(1).Unlocked(Product.Banks) &&
            workshop.Jobs.Single() == Product.Banks && workshop.WorkTicks == 1, "Missing bank research in progress");
        guest.Submit(new BuildCommand(2, 1, BuildAction.Place, BuildingKind.Tent, new(85, 51)));
        Until(() => host.RemoteSequence == 1, host.Pump);
        StepTo(ReplayScenarios.BankStart);
        Check(peer.Economy(1).Unlocked(Product.Banks) && !peer.Economy(2).Unlocked(Product.Banks) &&
            peer.BankCoverage(2, new(84, 62), true).Tents == 1, "Research or bank preview leaked between accounts");
        ReplayScenarios.BankOpening(world, host.Submit);
        StepTo(ReplayScenarios.BankComplete - 1);
        ReplayScenarios.Observe("bank", peer);
        StepTo(ReplayScenarios.BankComplete);
        ReplayScenarios.Observe("bank", peer);
        int id = guest.Map.BuildingAt(new(84, 62));
        CommandResult? denied = null;
        guest.Confirmed += (_, _, result) => denied = result;
        guest.Submit(new BuildCommand(1, 2, BuildAction.Demolish, BuildingId: id));
        Until(() => host.RemoteSequence == 2, host.Pump);
        StepTo(world.Tick + 1);
        Check(denied == CommandResult.Forbidden && peer.Economy(1).ActiveBanks == 1,
            "Guest could demolish a host bank");

        // Make room under both gold caps so the tax deposit is observable.
        int market = guest.Map.BuildingAt(new(84, 54));
        host.Submit(new ProductionCommand(1, 20001, market, ProductionAction.Buy, Product.Stone));
        host.Submit(new ProductionCommand(1, 20002, market, ProductionAction.Buy, Product.Stone));
        guest.Submit(new BuildCommand(2, 3, BuildAction.Place, BuildingKind.Mill, new(3, 119)));
        Until(() => host.RemoteSequence == 3, host.Pump);
        StepTo(ReplayScenarios.BankStart + 2 * EconomyRules.Period - 1);
        var one = peer.Economy(1);
        var two = peer.Economy(2);
        StepTo(world.Tick + 1);
        Check(one.BankGoldBonus == 40 && two.BankGoldBonus == 2 &&
            peer.Economy(1).Gold == one.Gold + one.GoldRate && peer.Economy(2).Gold == two.Gold + two.GoldRate,
            $"Bank tax mismatch: {one} / {two} -> {peer.Economy(1).Gold}/{peer.Economy(2).Gold}");
        host.Submit(new BuildCommand(1, 20003, BuildAction.Demolish, BuildingId: id));
        StepTo(world.Tick + 1);
        Check(peer.Economy(1).GoldRate == one.GoldRate - 40 && peer.Economy(2).GoldRate == two.GoldRate - 2 &&
            peer.Economy(2).MarketFoodSaved == 1, "Demolishing a bank changed the wrong benefits");
    }

    private static void IndustrySnapshots()
    {
        using var host = LanSession.Host(0, EconomyMatch.WideGrid, economy: true, difficulty: HordeDifficulty.Trial);
        var world = host.World;
        void RequireOpeningSuccess(IWorldCommand cmd, CommandResult result)
        {
            if (cmd.PlayerId == 1 && result != CommandResult.Success)
                throw new Exception($"Industry step {world.Tick}: {cmd} -> {result}, {world.Economy(1)}");
        }
        world.Resolved += RequireOpeningSuccess;
        void Advance(int tick)
        {
            while (world.Tick < tick)
            {
                ReplayScenarios.IndustryOpening(world, world.Submit);
                world.Step();
            }
        }
        Advance(74 * EconomyRules.Period + 100);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var peer = guest.World;
        int id = guest.Map.BuildingAt(new(90, 54));
        Check(peer.Buildings[id].UpgradeTicks == 100 && peer.Buildings[id].Definition.Kind == BuildingKind.Tent &&
            peer.Economy(1) == world.Economy(1), "Late join missed a housing upgrade");
        CommandResult? denied = null;
        guest.Confirmed += (_, _, result) => denied = result;
        guest.Submit(new ProductionCommand(1, 1, id, ProductionAction.CancelUpgrade));
        Until(() => host.RemoteSequence == 1, host.Pump);
        host.StepHost();
        Sync(host, guest);
        Check(denied == CommandResult.Forbidden && peer.Buildings[id].Upgrading, "Guest cancelled host upgrade");
        void StepTo(int tick)
        {
            Advance(tick - 1);
            host.StepHost();
            Sync(host, guest);
            Check(peer.Economy(1) == world.Economy(1), $"Industry stocks or production mismatch at {tick}");
        }
        StepTo(75 * EconomyRules.Period);
        Check(peer.Buildings[id].Definition.Kind == BuildingKind.Cottage && !peer.Buildings[id].Upgrading,
            "The upgraded home lost its identity or stayed a tent");
        StepTo(83 * EconomyRules.Period + 77);
        var oil = peer.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.OilPlatform);
        Check(peer.TerrainAt(oil.Origin) == Terrain.Oil && oil.HarvestTicks == 477 &&
            peer.Economy(1).Oil > 0 && peer.Economy(2).Oil == 0, "Oil field or delivery clock lost");
        StepTo(93 * EconomyRules.Period + 100);
        Check(peer.Economy(1).OilUpkeep == 1 && peer.Buildings.Values.Any(b =>
            b.Definition.Kind == BuildingKind.EngineeringCenter && b.Jobs.Single() == Product.Flamer),
            "Engineering queue or reserved oil was not replicated");
        StepTo(ReplayScenarios.Duration("industry"));
        ReplayScenarios.Check("industry", peer, guest.Map);
        world.Resolved -= RequireOpeningSuccess;
    }

    private static void Defeat()
    {
        using var host = LanSession.Host(0);
        using var guest = LanSession.Join("127.0.0.1", host.Port);
        Sync(host, guest);
        var w = host.World;
        foreach (int id in w.Units.Keys.ToArray()) w.Destroy(id);
        w.Buildings[w.BaseId].Health = 1;
        void Breach(Vector2 position)
        {
            var zombie = w.SpawnZombie(position);
            for (int i = 0; i <= zombie.Definition.Weapon.WindupTicks; i++)
            {
                host.StepHost();
                Sync(host, guest);
            }
        }
        Breach(new Vector2(67.8f, 61));
        Check(!guest.World.MatchFinished && guest.World.BaseHealth == 0, "Lost with a surviving HQ");
        w.Buildings[w.SecondBaseId].Health = 1;
        Breach(new Vector2(64.2f, 61));
        Check(guest.World.Phase == DefensePhase.Defeat, "Both bases down");
    }

    private async Task Menu()
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        AddChild(game);
        var menu = game.GetChildren().OfType<LanMenu>().Single();
        void Press(Key key) => GetViewport().PushInput(new InputEventKey { Keycode = key, Pressed = true }, true);
        Press(Key.F2);
        Check(menu.Opened, "Missing F2 menu");
        bool load = OS.GetCmdlineUserArgs().Contains("load");
        using var host = LanSession.Host(0);
        ((LineEdit)menu.FindChild("LanPort", true, false)).Text = host.Port.ToString();
        menu.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text.Contains("加入")).EmitSignal(Button.SignalName.Pressed);
        Until(() => !menu.Opened, () => { host.Pump(); game._PhysicsProcess(0.05); });
        Check(game.World.SecondBaseId != 0, "Did not join");
        var camera = game.GetNode<MapCamera>("Camera");
        var unit = game.World.Units.Values.First(u => u.CanControl(2));
        var point = camera.GetCanvasTransform() * (UnitView.Feet(unit, camera.Projection) + Vector2.Up * 8);
        game.Orders.Handle(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = true, DoubleClick = true, Position = point });
        Check(game.Orders.Selected.Count == 10 && game.Orders.Selected.All(id =>
            game.World.Units[id].OwnerId == 2 && game.World.Units[id].Definition.Type == UnitType.Ranger),
            "Guest double-click should select only their rangers");
        Press(Key.Enter);
        Until(() => host.RemoteSequence == 1, host.Pump);
        host.StepHost();
        Until(() => game.World.ReadyMask == 2, () => game._PhysicsProcess(0.05));
        Press(Key.F2);
        Press(Key.Escape);
        Check(!menu.Opened && game.World.ReadyMask == 2, "Cancel leave");
        host.Dispose();
        Until(() => menu.Opened, () => game._PhysicsProcess(0.05));
        Check(game.World.SecondBaseId == 0 && menu.FindChildren("*", "Label", true, false).OfType<Label>()
            .Any(l => l.Text.Contains("断开") || l.Text.Contains("中断")), "Missing disconnect reason");
        if (!load)
        {
            var difficulty = (OptionButton)menu.FindChild("HordeDifficulty", true, false);
            Check(!difficulty.Visible, "Showing difficulty for a short game");
            ((CheckBox)menu.FindChild("HostEconomy", true, false)).ButtonPressed = true;
            Check(difficulty.Visible && menu.SelectedDifficulty == HordeDifficulty.Maximum, "Default host difficulty");
            difficulty.Select(1);
        }
        menu.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text.Contains("创建")).EmitSignal(Button.SignalName.Pressed);
        Check(game.Session?.IsHost == true, "Cannot rehost on the same port");
        using var peer = LanSession.Join("127.0.0.1", host.Port);
        Until(() => !menu.Opened, () => { peer.Pump(); game._PhysicsProcess(0.05); });
        Sync(game.Session, peer);
        Check(peer.World.EconomyEnabled == !load && game.World.EconomyEnabled == !load, "Room mode selection");
        if (load) await Load(game, peer);
        else Check(peer.World.Difficulty == HordeDifficulty.Standard, "Lobby ignored host difficulty");
        Press(Key.F2);
        menu.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text.Contains("确认离开")).EmitSignal(Button.SignalName.Pressed);
        Until(() => peer.Error != null, peer.Pump);
        Press(Key.Escape);
        Check(!menu.Opened && game.World.SecondBaseId == 0, "Cannot return to single player");
        game.QueueFree();
    }

    private async Task Load(Main game, LanSession peer)
    {
        game.SetPhysicsProcess(false);
        var host = game.Session;
        var camera = game.GetNode<MapCamera>("Camera");
        camera.SetProcess(false);
        camera.ZoomAt(GetViewport().GetVisibleRect().Size / 2, 0.5f);
        var view = game.GetNode<UnitView>("Units");
        var random = new Random(602);
        for (int i = 0; i < 10000; i++)
        {
            Vector2 p;
            do
            {
                p = new Vector2(random.NextSingle(), random.NextSingle()) * TestMap.Size;
            } while (!host.Map.IsWalkable((Vector2I)p) ||
                p.DistanceSquaredTo(new Vector2(70, 62)) < 19 * 19 ||
                p.DistanceSquaredTo(new Vector2(62, 62)) < 19 * 19 ||
                (p.X >= 92 && p.X < 103 && p.Y >= 90 && p.Y < 101));
            game.World.SpawnZombie(p, true);
        }
        const int ticks = 120;
        var steps = new double[ticks];
        var frames = new double[ticks * 3];
        var draws = new double[frames.Length];
        var receive = new double[ticks];
        long bytes = host.BytesSent;
        int visible = 0;
        for (int i = 0; i < ticks; i++)
        {
            long start = Stopwatch.GetTimestamp();
            game._PhysicsProcess(0.05);
            steps[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long network = Stopwatch.GetTimestamp();
            Until(() => host.AcknowledgedTick == host.World.Tick, () =>
            {
                peer.Pump();
                host.Pump();
                Check(peer.Error == null && host.Error == null, peer.Error ?? host.Error);
            });
            receive[i] = Stopwatch.GetElapsedTime(network).TotalMilliseconds;
            for (int j = 0; j < 3; j++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                frames[i * 3 + j] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                draws[i * 3 + j] = view.DrawMs;
                visible = Math.Max(visible, view.VisibleCount);
                start = Stopwatch.GetTimestamp();
            }
        }
        Sync(host, peer);
        Check(visible > 0 && host.World.Tick > ticks, "Missing rendered frames");
        static string Stats(double[] times)
        {
            Array.Sort(times);
            return $"{times.Average():F2}/{times[(int)Math.Ceiling(0.95 * times.Length) - 1]:F2}/{times[^1]:F2}";
        }
        GD.Print($"ZD_LAN_LOAD ticks={ticks} visible={visible} step={Stats(steps)} guest_ack={Stats(receive)} frame={Stats(frames)} draw={Stats(draws)} bytes={host.BytesSent - bytes}");
    }
}
