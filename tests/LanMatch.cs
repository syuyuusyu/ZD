using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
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
            bool random = args.Contains("--random");
            bool profile = args.Contains("--profile");
            if (profile && !random) throw new ArgumentException("--profile requires --random");
            int side = ParseSide(args);
            var difficulty = args.Contains("--standard") ? HordeDifficulty.Standard : HordeDifficulty.Maximum;
            CoopLayout layout = args.Contains("--shared") ? CoopLayout.Shared : CoopLayout.Separate;
            bool economy = random || args.Contains("--economy");
            using var session = host
                ? random ? LanSession.HostRandom(0, UnitRules.Default, 731, side, 2, difficulty, layout)
                         : LanSession.Host(0, economy ? EconomyMatch.WideGrid : null, economy, HordeDifficulty.Trial)
                : LanSession.Join("127.0.0.1", int.Parse(args[1]));
            bool fog = random || args.Contains("--fog");
            if (host && fog && !random) session.World.EnableFog();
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
            Check(world.EconomyEnabled == economy && (world.Fog != null) == fog, "Unexpected ruleset");
            int startingSize = economy ? 5 : 50;
            if (!economy) Check(world.Points(1) == 800 && world.Points(2) == 800, "Both players must start with 800 points");
            for (int seat = 1; seat <= 2; seat++)
                Check(world.Units.Values.Count(u => u.OwnerId == seat && u.CanControl(seat)) == startingSize, "Incorrect starting force");

            // Compare every applied step, including economic changes, combat events and queue order.
            using var timeline = profile ? null : IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            if (!profile) session.FrameApplied += () =>
            {
                timeline.AppendData(LanTests.State(session));
                if (fog) timeline.AppendData(world.Fog.Pixels);
            };
            if (random)
            {
                Check(session.Map.RandomEconomy && session.Map.BuildArea.Size.X == side &&
                    session.Map.BattleLayout.Seed == 731 && session.ThemeId == 2 &&
                    world.Difficulty == difficulty && session.Layout == layout &&
                    session.Map.BattleLayout.Layout == layout,
                    "Wrong random map or cooperative layout handshake");
                float baseDistance = world.Buildings[world.BaseId].Center
                    .DistanceTo(world.Buildings[world.SecondBaseId].Center);
                Check(layout == CoopLayout.Separate ? baseDistance > 30 : baseDistance <= 30,
                    "Random room did not use the selected HQ layout");
                session.Submit(new ReadyCommand(host ? 1 : 2, 1, 1));
            }
            else if (!economy) ReplayMatch.IssueOpening(world, host ? 1 : 2, session.Submit);
            else if (host) EconomyMatch.Watch(world);
            else
            {
                EconomyMatch.Issue(world, 2, session.Submit);
                session.FrameApplied += () => EconomyMatch.Issue(world, 2, session.Submit);
            }

            if (host && !economy)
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
            const int randomSteps = 120;
            var hostStepMs = new List<double>(randomSteps);
            var guestPumpMs = new List<double>(randomSteps);
            var hostStepBytes = new List<double>(randomSteps);
            var guestPumpBytes = new List<double>(randomSteps);
            var profileWall = Stopwatch.StartNew();
            while (!world.MatchFinished && (!random || world.Tick < randomSteps))
            {
                int tickBeforePump = world.Tick;
                long allocatedBeforePump = profile && !host ? GC.GetAllocatedBytesForCurrentThread() : 0;
                long pumpStart = profile && !host ? Stopwatch.GetTimestamp() : 0;
                session.Pump();
                if (profile && !host && world.Tick > tickBeforePump)
                {
                    double elapsed = Stopwatch.GetElapsedTime(pumpStart).TotalMilliseconds /
                        (world.Tick - tickBeforePump);
                    double allocated = (GC.GetAllocatedBytesForCurrentThread() - allocatedBeforePump) /
                        (double)(world.Tick - tickBeforePump);
                    for (int step = tickBeforePump; step < world.Tick; step++)
                    {
                        guestPumpMs.Add(elapsed);
                        guestPumpBytes.Add(allocated);
                    }
                }
                if (!random || world.Tick < randomSteps) CheckSession(session);
                if (world.Phase == DefensePhase.Defeat)
                    throw new Exception($"Defeat at wave {world.Wave}, P1={world.BaseHealth}, P2={world.SecondBaseHealth}");

                if (host && random)
                {
                    if (session.RemoteSequence > 0 && world.Tick - session.AcknowledgedTick < 3)
                    {
                        if (profile)
                        {
                            long start = Stopwatch.GetTimestamp();
                            long allocated = GC.GetAllocatedBytesForCurrentThread();
                            session.StepHost();
                            hostStepMs.Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                            hostStepBytes.Add(GC.GetAllocatedBytesForCurrentThread() - allocated);
                        }
                        else session.StepHost();
                    }
                }
                else if (host)
                {
                    if (world.Wave > wave && world.Phase == DefensePhase.Fighting)
                    {
                        wave = world.Wave;
                        GD.Print($"ZD_LAN_WAVE {wave} tick={world.Tick} spawned={world.TotalSpawned} p1hp={world.BaseHealth} p2hp={world.SecondBaseHealth} soldiers={world.Units.Count - world.ZombieCount}");
                    }

                    int burst = economy ? 32 : 8;
                    for (int steps = 0; !world.MatchFinished && steps < burst && world.Tick - session.AcknowledgedTick <= burst; steps++)
                    {
                        session.Pump();
                        CheckSession(session);
                        // Do not advance an opening order until the guest has seen the same snapshot.
                        if (economy && world.Tick % EconomyRules.Period == 0)
                        {
                            int expected = EconomyMatch.Issue(world, 2, _ => { });
                            if (session.RemoteSequence < expected) break;
                            EconomyMatch.Issue(world, 1, session.Submit);
                        }
                        if (economy) EconomyMatch.Reinforce(world, session.Submit);
                        session.StepHost();
                        if (!economy) script.IssueReinforcements(world, session.Submit);
                        sawDeath |= world.Events.Any(e => e.Kind == CombatEventKind.Death);
                        if (!economy && world.Tick == 1)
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
                    if (session.AcknowledgedTick < world.Tick) CheckSession(session);
                    if (DateTime.UtcNow >= deadline) throw new TimeoutException("Client did not acknowledge final snapshot");
                    await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                }
            }

            if (random)
            {
                Check(world.Tick == randomSteps && world.TotalSpawned > 0, "Random match did not advance the first wave");
                Check(session.Corrections == 0, "Random match unexpectedly needed a full correction");
                float baseDistance = world.Buildings[world.BaseId].Center
                    .DistanceTo(world.Buildings[world.SecondBaseId].Center);
                GD.Print($"ZD_LAN_RANDOM tick={world.Tick} units={world.Units.Count} spawned={world.TotalSpawned} theme={session.ThemeId} layout={session.Layout} hq_distance={baseDistance:0.0}");
                if (profile)
                {
                    profileWall.Stop();
                    var elapsed = host ? hostStepMs : guestPumpMs;
                    var allocations = host ? hostStepBytes : guestPumpBytes;
                    Check(elapsed.Count == randomSteps && allocations.Count == randomSteps,
                        $"Profile collected {elapsed.Count}/{randomSteps} effective steps");
                    GD.Print($"ZD_LAN_PROFILE role={(host ? "host" : "guest")} steps={elapsed.Count} " +
                        $"step_ms={Stats(elapsed)} alloc_bytes_per_step={allocations.Average():F1} " +
                        $"alloc_bytes_total={allocations.Sum():F0} elapsed_ms={profileWall.Elapsed.TotalMilliseconds:F1}");
                }
            }
            else if (host)
            {
                if (economy)
                    Check(world.Phase == DefensePhase.Victory && world.TotalSpawned == 1850, "Economy match did not finish all waves");
                else ReplayMatch.Check(world);
                Check(wave == 5, "Did not observe all five real waves");
                Check(sawDeath, "No zombie death was observed");
                Check(session.RemoteSequence > 0, "Host received no guest command");
                if (!economy) Check(bothBuilt, "Both players must build a tower through their own command stream");
            }
            else
                Check(world.Phase == DefensePhase.Victory, $"Defeat at wave {world.Wave}, soldiers={world.Units.Count - world.ZombieCount}");

            string hash = Convert.ToHexString(SHA256.HashData(LanTests.State(session)));
            GD.Print($"ZD_LAN_RESULT role={(host ? "host" : "client")} hash={hash} timeline={(timeline == null ? "skipped" : Convert.ToHexString(timeline.GetHashAndReset()))} tick={world.Tick} wave={world.Wave} p1hp={world.BaseHealth} p2hp={world.SecondBaseHealth} bytes_sent={session.BytesSent} bytes_received={session.BytesReceived}");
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
        if (session.Error != null && session.World?.MatchFinished != true) throw new IOException(session.Error);
    }

    private static int ParseSide(string[] args)
    {
        const string prefix = "--side=";
        var option = args.FirstOrDefault(arg => arg.StartsWith(prefix, StringComparison.Ordinal));
        if (option == null) return 300;
        if (!int.TryParse(option[prefix.Length..], out int side) || side is < 128 or > 300)
            throw new ArgumentOutOfRangeException(nameof(args), "--side must be between 128 and 300");
        return side;
    }

    private static string Stats(List<double> samples)
    {
        var sorted = samples.Order().ToArray();
        return $"{samples.Average():F2}/{sorted[(int)Math.Ceiling(0.95 * sorted.Length) - 1]:F2}/{sorted[^1]:F2}";
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
