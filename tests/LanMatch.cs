using Godot;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

public partial class LanMatch : Node
{
    private const int TimeoutSeconds = 180;

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length == 0) throw new Exception("Expected host or client arguments");
            bool host = args[0] == "host";
            using var session = host
                ? LanSession.Host(0)
                : LanSession.Join("127.0.0.1", int.Parse(args[1]));
            if (host) GD.Print($"ZD_LAN_READY {session.Port}");

            var connectedUntil = DateTime.UtcNow.AddSeconds(TimeoutSeconds);
            while (!session.Connected)
            {
                session.Pump();
                CheckSession(session);
                if (DateTime.UtcNow >= connectedUntil) throw new TimeoutException("Timed out waiting for peer");
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }

            var world = session.World;
            Check(world.BaseId != 0 && world.SecondBaseId != 0, "Expected two command centers");
            Check(world.Points(1) == 800 && world.Points(2) == 800, "Both players must start with 800 points");
            Check(world.Units.Values.Count(u => u.OwnerId == 1 && u.CanControl(1)) == 50, "P1 must start with 50 soldiers");
            Check(world.Units.Values.Count(u => u.OwnerId == 2 && u.CanControl(2)) == 50, "P2 must start with 50 soldiers");

            // Compare every applied step, including economic changes, combat events and queue order.
            using var timeline = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            session.FrameApplied += () => timeline.AppendData(LanTests.State(session));
            SubmitDefense(session, host ? 1 : 2);

            if (host)
            {
                while (session.RemoteSequence < 500)
                {
                    session.Pump();
                    CheckSession(session);
                    if (DateTime.UtcNow >= connectedUntil) throw new TimeoutException("Guest defense orders did not arrive");
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
            }

            var deadline = DateTime.UtcNow.AddSeconds(TimeoutSeconds);
            int wave = 0;
            bool sawDeath = false;
            int lastResponse = 0, sequence = 500;
            bool bothBuilt = false;
            while (!world.MatchFinished)
            {
                session.Pump();
                CheckSession(session);
                if (world.Phase == DefensePhase.Defeat)
                    throw new Exception($"Defeat at wave {world.Wave}, P1={world.BaseHealth}, P2={world.SecondBaseHealth}");

                if (host)
                {
                    if (world.Wave > wave && world.Phase == DefensePhase.Fighting)
                    {
                        wave = world.Wave;
                        GD.Print($"ZD_LAN_WAVE {wave} tick={world.Tick} spawned={world.TotalSpawned} p1hp={world.BaseHealth} p2hp={world.SecondBaseHealth} soldiers={world.Units.Count - world.ZombieCount}");
                    }

                    for (int steps = 0; !world.MatchFinished && steps < 8 && world.Tick - session.AcknowledgedTick <= 8; steps++)
                    {
                        session.Pump();
                        CheckSession(session);
                        session.StepHost();
                        if (world.Phase == DefensePhase.Preparing && world.Wave > 1 && world.SecondsLeft == 15 && world.Tick % 20 == 0)
                            Perimeter(session, 1, ref sequence);
                        sawDeath |= world.Events.Any(e => e.Kind == CombatEventKind.Death);
                        if (world.Tick == 1)
                            bothBuilt = world.Buildings.Values.Where(b => b.Definition.Kind == BuildingKind.Tower)
                                .Select(b => b.OwnerId).Distinct().Count() == 2;
                        if (world.Wave == 5 && world.Tick - lastResponse >= 100 && world.Events.FirstOrDefault(e =>
                            e.Kind == CombatEventKind.Damage && e.TargetId == world.BaseId)
                            is { SourceId: > 0 } hit)
                        {
                            lastResponse = world.Tick;
                            int[] ids = world.Units.Values.Where(u => u.CanControl(1)).Select(u => u.Id).ToArray();
                            session.Submit(new MoveCommand(1, ++sequence, ids, hit.From, Kind: UnitOrderKind.AttackMove));
                        }
                    }
                }

                if (DateTime.UtcNow >= deadline) throw new TimeoutException($"Match did not finish; tick={world.Tick} phase={world.Phase} wave={world.Wave}");
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            }

            if (host)
            {
                while (session.AcknowledgedTick < world.Tick)
                {
                    session.Pump();
                    CheckSession(session);
                    if (DateTime.UtcNow >= deadline) throw new TimeoutException("Client did not acknowledge final snapshot");
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
            }

            Check(world.Phase == DefensePhase.Victory, $"Defeat at wave {world.Wave}, soldiers={world.Units.Count - world.ZombieCount}");
            if (host)
            {
                Check(wave == 5 && world.TotalSpawned == 1850, "Did not complete all five real waves");
                Check(world.AssaultCount == 0, "Assault zombies remain after victory");
                Check(world.BaseHealth > 0 || world.SecondBaseHealth > 0,
                    "Victory requires at least one surviving command center");
                Check(sawDeath, "No zombie death was observed");
                Check(session.RemoteSequence > 0, "Host received no guest command");
                Check(bothBuilt, "Both players must build a tower through their own command stream");
                Check(world.Points(1) < 800 && world.Points(2) < 800, "Both players must pay for their construction");
            }

            string hash = Convert.ToHexString(SHA256.HashData(LanTests.State(session)));
            GD.Print($"ZD_LAN_RESULT role={(host ? "host" : "client")} hash={hash} timeline={Convert.ToHexString(timeline.GetHashAndReset())} tick={world.Tick} wave={world.Wave} p1hp={world.BaseHealth} p2hp={world.SecondBaseHealth} bytes_sent={session.BytesSent} bytes_received={session.BytesReceived}");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_LAN_MATCH_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void CheckSession(LanSession session)
    {
        if (session.Error != null && !session.World.MatchFinished) throw new IOException(session.Error);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void SubmitDefense(LanSession session, int owner)
    {
        int sequence = 0;
        Perimeter(session, owner, ref sequence);
        Deploy(session, owner, sequence);
    }

    private static void Perimeter(LanSession session, int owner, ref int next)
    {
        int sequence = next;
        int budget = session.World.Points(owner);
        void Build(BuildingKind kind, int x, int y)
        {
            var origin = new Vector2I(x, y);
            int cost = BuildingDefinition.For(kind).Cost;
            if (budget >= cost && session.World.CheckPlacement(owner, kind, origin) == CommandResult.Success)
            {
                session.Submit(new BuildCommand(owner, ++sequence, BuildAction.Place, kind, origin));
                budget -= cost;
            }
        }

        // Cover the four approaches. Leave the central firing lanes between the bases clear.
        for (int x = owner == 1 ? 66 : 56; x < (owner == 1 ? 76 : 66); x++)
        {
            for (int y = 55; y <= (x >= 66 ? 58 : 59); y++) Build(BuildingKind.Wall, x, y);
            for (int y = 68; y <= 71; y++) Build(BuildingKind.Wall, x, y);
        }
        for (int y = 60; y <= 67; y++)
            for (int x = owner == 1 ? 74 : 56; x < (owner == 1 ? 76 : 60); x++)
                Build(BuildingKind.Wall, x, y);
        Build(BuildingKind.Tower, owner == 1 ? 74 : 54, 72);
        Build(BuildingKind.Tower, owner == 1 ? 68 : 60, 72);

        next = sequence;
    }

    private static void Deploy(LanSession session, int owner, int sequence)
    {
        var ids = session.World.Units.Values.Where(u => u.CanControl(owner)).Select(u => u.Id).ToArray();
        if (owner == 1)
        {
            for (int i = 0; i < 26; i++)
                session.Submit(new MoveCommand(owner, ++sequence, [ids[i]], new Vector2(72.25f + (i % 4) * 0.4f, 60.4f + (i / 4) * 0.55f)));
            session.Submit(new MoveCommand(owner, 500, ids[26..], new Vector2(70, 65)));
        }
        else
        {
            for (int i = 0; i < 18; i++)
                session.Submit(new MoveCommand(owner, ++sequence, [ids[i]], new Vector2(66.25f + (i % 9) * 0.42f, 59.3f + (i / 9) * 0.4f)));
            session.Submit(new MoveCommand(owner, ++sequence, ids[18..40], new Vector2(66.7f, 62.5f)));
            session.Submit(new MoveCommand(owner, 500, ids[40..], new Vector2(62, 65)));
        }
    }
}
