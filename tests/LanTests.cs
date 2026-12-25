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
            AbilitySnapshots();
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
        menu.FindChildren("*", "LineEdit", true, false).OfType<LineEdit>().Last().Text = host.Port.ToString();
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
        menu.FindChildren("*", "Button", true, false).OfType<Button>().Single(b => b.Text.Contains("创建")).EmitSignal(Button.SignalName.Pressed);
        Check(game.Session?.IsHost == true, "Cannot rehost on the same port");
        using var peer = LanSession.Join("127.0.0.1", host.Port);
        Until(() => !menu.Opened, () => { peer.Pump(); game._PhysicsProcess(0.05); });
        Sync(game.Session, peer);
        if (load) await Load(game, peer);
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
