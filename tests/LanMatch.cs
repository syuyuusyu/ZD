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
            ReplayMatch.IssueOpening(world, host ? 1 : 2, session.Submit);

            if (host)
            {
                while (session.RemoteSequence < ReplayMatch.OpeningSequence)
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
            bool bothBuilt = false;
            var script = new ReplayMatch();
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
                        script.IssueReinforcements(world, session.Submit);
                        sawDeath |= world.Events.Any(e => e.Kind == CombatEventKind.Death);
                        if (world.Tick == 1)
                            bothBuilt = ReplayMatch.HasBothTowers(world);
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

            if (host)
            {
                ReplayMatch.Check(world);
                Check(wave == 5, "Did not observe all five real waves");
                Check(sawDeath, "No zombie death was observed");
                Check(session.RemoteSequence > 0, "Host received no guest command");
                Check(bothBuilt, "Both players must build a tower through their own command stream");
            }
            else
                Check(world.Phase == DefensePhase.Victory, $"Defeat at wave {world.Wave}, soldiers={world.Units.Count - world.ZombieCount}");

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
}
