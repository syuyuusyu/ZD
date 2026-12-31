using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class UnitVoiceTests : Node
{
    private static readonly UnitType[] VoicedTypes =
    [
        UnitType.Ranger, UnitType.Soldier, UnitType.Sniper, UnitType.Flamer,
        UnitType.RocketTrooper, UnitType.Mech, UnitType.Mutant
    ];

    public override void _Ready() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        try
        {
            VerifyVoiceAssets();
            VerifyReplies();
            var view = new UnitView();
            try
            {
                VerifyAnnouncements(view);
                // The headless dummy driver never mixes or finishes AudioStreamPlayer streams.
                if (DisplayServer.GetName() != "headless") await VerifyPlayback(view);
            }
            finally { view.Free(); }
            GD.Print($"ZD_UNIT_VOICE_OK replies=6 voiced_types={VoicedTypes.Length} clips={VoicedTypes.Length * 15} announcements={Enum.GetValues<Announcement>().Length}");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_UNIT_VOICE_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void VerifyVoiceAssets()
    {
        var variants = new Dictionary<UnitReply, int[]>
        {
            [UnitReply.Select] = [1, 2, 3],
            [UnitReply.Move] = [1, 2, 3],
            [UnitReply.ForceMove] = [1, 2],
            [UnitReply.AttackMove] = [1, 2, 3],
            [UnitReply.Stop] = [1, 2],
            [UnitReply.Hold] = [1, 2]
        };

        Check(variants.Sum(pair => pair.Value.Length) == 15, "Unexpected voice count per unit type");
        foreach (var type in VoicedTypes)
            foreach (var (reply, numbers) in variants)
                foreach (int number in numbers)
                    VerifyClip($"res://assets/audio/voices/en/{type}/{reply}{number}.wav");

        foreach (var announcement in Enum.GetValues<Announcement>())
            VerifyClip($"res://assets/audio/voices/en/Announcer/{announcement}.wav");
    }

    private void VerifyReplies()
    {
        var world = new UnitWorld(new TestMap());
        var camera = new MapCamera();
        AddChild(camera);
        var guards = VoicedTypes.Select((type, i) => world.Spawn(1, new Vector2(64.5f + i, 82.5f), type)).ToArray();
        var ranger = guards[0];
        var walker = world.SpawnZombie(new Vector2(71.5f, 82.5f), type: UnitType.Walker);
        var sent = new List<IWorldCommand>();
        var orders = new UnitOrders(world, camera, 1, sent.Add);
        var replies = new List<(UnitType Type, UnitReply Reply)>();
        orders.Reply += (type, reply) => replies.Add((type, reply));

        var members = new List<int>();
        foreach (var guard in guards)
        {
            members.Add(guard.Id);
            orders.SelectMembers(members);
            Check(replies.SequenceEqual([(guard.Definition.Type, UnitReply.Select)]),
                $"Expected one reply from {guard.Definition.Type} for a selection of {members.Count}");
            replies.Clear();
        }
        orders.SelectMembers([walker.Id]);
        Check(replies.Count == 0, "Infected unit produced a guard voice reply");

        replies.Clear();
        orders.SelectMembers([ranger.Id]);
        Check(replies.SequenceEqual([(UnitType.Ranger, UnitReply.Select)]), "Ranger selection did not reply once");
        replies.Clear();
        var group = Enumerable.Range(0, 100).Select(_ =>
            world.Spawn(1, ranger.Position, UnitType.Ranger).Id).Append(ranger.Id).ToArray();
        orders.SelectMembers(group);
        Check(replies.SequenceEqual([(UnitType.Ranger, UnitReply.Select)]),
            "Selecting multiple same-type units should reply once");

        void OneReply(Action action, UnitReply expected)
        {
            replies.Clear();
            sent.Clear();
            action();
            Check(sent.Count == 2, "101 Rangers should require two commands");
            Check(replies.SequenceEqual([(UnitType.Ranger, expected)]),
                $"{expected} should emit one Ranger reply for the whole command batch");
        }

        OneReply(() => orders.MoveTo(new Vector2(70, 82), false, UnitOrderKind.Move), UnitReply.Move);
        OneReply(() => orders.MoveTo(new Vector2(70, 82), false, UnitOrderKind.ForceMove), UnitReply.ForceMove);
        OneReply(() => orders.MoveTo(new Vector2(70, 82), false, UnitOrderKind.AttackMove), UnitReply.AttackMove);
        OneReply(orders.Stop, UnitReply.Stop);
        OneReply(orders.Hold, UnitReply.Hold);

        orders.SelectMembers(members);
        orders.StoreGroup(1);
        orders.ClearSelection();
        replies.Clear();
        orders.RecallGroup(1);
        Check(replies.SequenceEqual([(UnitType.Mutant, UnitReply.Select)]),
            "RecallGroup did not emit one mixed reply using the highest priority type");

        camera.Free();
    }

    private static void VerifyAnnouncements(UnitView view)
    {
        VerifyHordeAnnouncements(view);
        var world = new UnitWorld(new TestMap());
        world.StartDeveloperTrial();
        world.SetFreeBuild(true);
        var reports = new MatchAnnouncements();
        reports.Bind(world, 1);
        int sequence = 0;
        void Place(int x) => world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, BuildingKind.Tent, new(x, 61)));
        void Step(ulong now)
        {
            world.Step();
            reports.Capture(world, null, now);
        }

        Place(61);
        Step(0);
        var site = world.Buildings.Values.Single(b => !b.Complete);
        world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Cancel, BuildingId: site.Id));
        Step(100);
        Check(!world.Buildings.ContainsKey(site.Id) && reports.Take() == null, "Reported HQ or cancelled site");

        world.SetInstantProduction(true);
        Place(61);
        Place(63);
        Step(1000);
        Check(world.Buildings.Count == 3 && reports.Take() == Announcement.Construction && reports.Take() == null,
            "Simultaneous completions must produce one report");
        Place(65);
        Step(3999);
        world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, BuildingKind.Relay, new(70, 73)));
        Step(5000);
        Check(world.Buildings.Count == 5 && reports.Take() == null, "Chained completions escaped grouping");
        var tent = world.Buildings.Values.First(b => b.Definition.Kind == BuildingKind.Tent);
        world.Enqueue(new ProductionCommand(1, ++sequence, tent.Id, ProductionAction.Upgrade));
        world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, BuildingKind.Barracks, new(69, 76)));
        Step(8000);
        Check(tent.Definition.Kind == BuildingKind.Cottage && reports.Take() == Announcement.Upgrade &&
            reports.Take() == Announcement.Construction && reports.Take() == null, "Upgrade priority or group expiry");

        world.FillDeveloperStock();
        var workshop = (from y in Enumerable.Range(50, 24)
                        from x in Enumerable.Range(58, 24)
                        let cell = new Vector2I(x, y)
                        where world.CheckPlacement(1, BuildingKind.Workshop, cell) == CommandResult.Success
                        select cell).First();
        world.Enqueue(new BuildCommand(1, ++sequence, BuildAction.Place, BuildingKind.Workshop, workshop));
        Step(8100);
        var lab = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Workshop);
        world.Enqueue(new ProductionCommand(1, ++sequence, lab.Id, ProductionAction.Queue, Product.Markets));
        Step(11000);
        Check(world.Economy(1).Unlocked(Product.Markets) && reports.Take() == Announcement.Upgrade &&
            reports.Take() == null, "Research completion");
        reports.Bind(world, 1);
        Step(15000);
        Check(reports.Take() == null, "Rebinding replayed existing technology or buildings");

        // P2 consumes snapshots and must hear only hits to their own guards, including lethal hits.
        var host = new UnitWorld(new TestMap());
        var guest = new UnitWorld(new TestMap());
        var guard = host.Spawn(2, new Vector2(65, 82.5f));
        var zombie = host.SpawnZombie(new Vector2(64.5f, 82.5f));
        guard.NextAttackTick = 1000;
        var camera = new MapCamera();
        void Sync()
        {
            using var data = new System.IO.MemoryStream();
            using var writer = new System.IO.BinaryWriter(data);
            host.WriteSnapshot(writer);
            data.Position = 0;
            using var reader = new System.IO.BinaryReader(data);
            guest.ReadSnapshot(reader);
        }
        Sync();
        view.Setup(guest, camera, new UnitOrders(guest, camera, 2));
        reports.Bind(guest, 2);
        var other = new MatchAnnouncements();
        other.Bind(host, 1);
        void Hit(ulong now)
        {
            int health = guard.Health;
            for (int i = 0; i < 80 && guard.Health == health; i++) host.Step();
            Check(guard.Health < health, "Expected a melee hit");
            Sync();
            reports.Capture(guest, view, now);
            other.Capture(host, view, now);
            Check(other.Take() == null, "Teammate hit triggered a warning");
            view.CaptureEvents();
        }
        Hit(0);
        Check(reports.Take() == Announcement.UnderAttack, "No attack warning for P2");
        Hit(9999);
        Check(reports.Take() == null, "Attack cooldown ignored");
        guard.Health = 1;
        Hit(10000);
        Check(!guest.Units.ContainsKey(guard.Id) && reports.Take() == Announcement.UnderAttack,
            "Lethal hit missed or repeated hits extended the cooldown");
        host.Spawn(1, new Vector2(68.5f, 82.5f));
        host.Step();
        other.Capture(host, view, 20000);
        Check(zombie.Health < zombie.Definition.MaxHealth && other.Take() == null, "Shooting a zombie triggered a warning");
        camera.Free();
    }

    private static void VerifyHordeAnnouncements(UnitView view)
    {
        const int day = UnitWorld.SecondsPerDay * UnitWorld.TicksPerSecond;
        var world = new UnitWorld(new TestMap());
        world.StartEconomy();
        var reports = new MatchAnnouncements();
        var muted = new MatchAnnouncements();
        var late = new MatchAnnouncements();
        reports.Bind(world, 1);
        muted.Bind(world, 1);

        world.SetHordeTick(12 * day - day / 3 - 2);
        world.Step();
        reports.Capture(world, view, 0);
        Check(reports.Take() == null, "Horde announced before the warning");
        world.Step();
        reports.Capture(world, view, 50);
        muted.Capture(world, view, 50);
        muted.Clear();
        late.Bind(world, 1);
        Check(world.WaveWarning && reports.Take() == Announcement.HordeNorth && reports.Take() == null,
            "Expected one horde announcement at the start of the warning");
        world.RequestWave();
        world.Step();
        foreach (var listener in new[] { reports, muted, late })
        {
            listener.Capture(world, view, 100);
            Check(listener.Take() == null, "Previously heard, muted or loaded warning repeated on Enter");
        }

        late.Bind(world, 1);
        world.Step();
        late.Capture(world, view, 150);
        Check(late.Take() == null, "Loading during combat replayed the horde announcement");
        // Skip the next countdown as a guest receiving a later snapshot might.
        world.SetHordeTick(22 * day - 1);
        world.Step();
        reports.Capture(world, view, 200);
        Check(world.Wave == 2 && reports.Take() == Announcement.HordeEast && reports.Take() == null,
            "New wave without a countdown did not announce exactly once");

        var trial = new UnitWorld(new TestMap());
        trial.StartDeveloperTrial();
        trial.SetFreeBuild(true);
        trial.SetInstantProduction(true);
        reports.Bind(trial, 1);
        trial.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tent, new(61, 61)));
        trial.RequestWave();
        trial.Step();
        reports.Capture(trial, view, 250);
        Check(reports.Take() == Announcement.HordeNorth && reports.Take() == Announcement.Construction &&
            reports.Take() == null, "Short match horde should be announced before construction");

        Check(MatchAnnouncements.HordeFor(2) == Announcement.HordeSouth &&
            MatchAnnouncements.HordeFor(3) == Announcement.HordeWest &&
            MatchAnnouncements.HordeFor(4) == Announcement.HordeNorthSouth &&
            MatchAnnouncements.HordeFor(6) == Announcement.HordeEastWest,
            "South, west or double-front wave mapped to the wrong voice");

        var final = new UnitWorld(new TestMap());
        final.StartEconomy();
        final.PrepareFinalForTest();
        final.SetHordeTick(89 * day - 1);
        var finalReports = new MatchAnnouncements();
        finalReports.Bind(final, 1);
        final.Step();
        finalReports.Capture(final, view, 500);
        Check(final.Wave == final.WaveCount && final.WaveWarning &&
            finalReports.Take() == Announcement.HordeAllSides && finalReports.Take() == null,
            "Terminal warning did not announce all four sides exactly once");
        final.RequestWave();
        final.Step();
        finalReports.Capture(final, view, 550);
        Check(final.Phase == DefensePhase.Fighting && finalReports.Take() == null,
            "The final assault repeated its four-sided warning");
    }

    private async System.Threading.Tasks.Task VerifyPlayback(UnitView view)
    {
        var audio = new BattleAudio(this);
        var voice = GetNode<AudioStreamPlayer>("UnitVoice");
        var camera = new MapCamera();
        AddChild(camera);
        var world = new UnitWorld(new TestMap());
        var guards = VoicedTypes.Select((type, i) => world.Spawn(1, new Vector2(64.5f + i, 82.5f), type)).ToArray();
        var ranger = guards[0];
        var walker = world.SpawnZombie(new Vector2(71.5f, 82.5f), type: UnitType.Walker);
        var orders = new UnitOrders(world, camera, 1);
        orders.Reply += audio.Respond;

        var sniper = guards.Single(unit => unit.Definition.Type == UnitType.Sniper);
        orders.SelectMembers(guards.Select(unit => unit.Id));
        Check(voice.Playing && IsVoice(voice.Stream, UnitType.Mutant, UnitReply.Select, 1),
            "Mixed selection did not use the highest-priority Mutant voice");
        audio.Stop();
        orders.SelectMembers([walker.Id]);
        Check(!voice.Playing, "Walker borrowed a guard voice line");

        var capture = new AudioEffectCapture { BufferLength = 12 };
        AudioServer.AddBusEffect(0, capture);
        audio.Stop();
        orders.SelectMembers([ranger.Id]);
        var selectedClip = voice.Stream;
        Check(voice.Playing && IsRangerVoice(selectedClip, UnitReply.Select), "Missing Ranger greeting");
        orders.SelectMembers([ranger.Id]);
        orders.MoveTo(new Vector2(70, 82), false, UnitOrderKind.Move);
        orders.Hold();
        orders.SelectMembers([sniper.Id]);
        orders.MoveTo(new Vector2(70, 82), false, UnitOrderKind.Move);
        Check(voice.Stream == selectedClip, "A repeated selection or order interrupted the greeting");
        await ToSignal(voice, AudioStreamPlayer.SignalName.Finished);
        Check(voice.Playing && IsVoice(voice.Stream, UnitType.Sniper, UnitReply.Move, 1),
            "Latest Sniper order did not follow the Ranger greeting");
        await ToSignal(voice, AudioStreamPlayer.SignalName.Finished);

        foreach (var type in VoicedTypes.Skip(3))
        {
            audio.Stop();
            capture.ClearBuffer();
            audio.Respond(type, UnitReply.Select);
            int expectedSelect = type == UnitType.Mutant ? 2 : 1;
            Check(voice.Playing && IsVoice(voice.Stream, type, UnitReply.Select, expectedSelect),
                $"Missing {type} voice playback");
            await ToSignal(voice, AudioStreamPlayer.SignalName.Finished);
            var frames = capture.GetBuffer(capture.GetFramesAvailable());
            float peak = frames.Max(f => Mathf.Max(Mathf.Abs(f.X), Mathf.Abs(f.Y)));
            Check(peak is > 0.001f and < 1, $"{type} voice was silent or clipped");
            GD.Print($"ZD_VOICE_MIX type={type} frames={frames.Length} peak={peak:F4}");
        }
        await VerifyReportPlayback(audio, voice, camera, capture, view);
        AudioServer.RemoveBusEffect(0, AudioServer.GetBusEffectCount(0) - 1);

        audio.Stop();
        orders.Hold();
        Check(voice.Playing && IsVoice(voice.Stream, UnitType.Sniper, UnitReply.Hold), "Missing Sniper hold reply");
        audio.Toggle();
        Check(!voice.Playing, "Mute did not stop the voice");
        audio.Respond(UnitType.Ranger, UnitReply.Move);
        Check(!voice.Playing, "Mute did not suppress a Ranger reply");
        audio.Toggle();
        audio.Respond(UnitType.Ranger, UnitReply.Select);
        Check(voice.Playing && IsRangerVoice(voice.Stream, UnitReply.Select) && voice.Stream != selectedClip,
            "Ranger selection variant did not advance");
        audio.Stop();
        Check(!voice.Playing, "Stop did not stop the Ranger voice");
        audio.Respond(UnitType.Sniper, UnitReply.Select);
        Check(voice.Playing && IsVoice(voice.Stream, UnitType.Sniper, UnitReply.Select, 1),
            "Sniper selection rotation should be independent from the mixed Mutant greeting");
        audio.Stop();
        audio.Respond(UnitType.Sniper, UnitReply.Select);
        Check(voice.Playing && IsVoice(voice.Stream, UnitType.Sniper, UnitReply.Select, 2),
            "Sniper selection rotation did not advance");
        audio.Stop();
        audio.Respond(UnitType.Ranger, UnitReply.Select);
        Check(voice.Playing && IsVoice(voice.Stream, UnitType.Ranger, UnitReply.Select, 3),
            "Ranger rotation was not independent from Sniper");
        audio.Stop();
        audio.Respond(UnitType.Sniper, UnitReply.Move);
        Check(voice.Playing && IsVoice(voice.Stream, UnitType.Sniper, UnitReply.Move, 2),
            "Sniper move rotation did not advance independently");
        audio.Stop();
        audio.Respond(UnitType.Ranger, UnitReply.Move);
        Check(voice.Playing && IsVoice(voice.Stream, UnitType.Ranger, UnitReply.Move, 1),
            "Ranger move rotation shared the Sniper counter");
        audio.Stop();
        audio.Respond(UnitType.Soldier, UnitReply.Select);
        Check(voice.Playing && IsVoice(voice.Stream, UnitType.Soldier, UnitReply.Select, 1),
            "Soldier selection voice was not kept alongside the other guard voices");
        audio.Stop();
        audio.Respond(UnitType.Walker, UnitReply.Move);
        Check(!voice.Playing, "An unvoiced type borrowed a voice line");
        foreach (var type in VoicedTypes)
        foreach (var reply in Enum.GetValues<UnitReply>())
        {
            audio.Respond(type, reply);
            Check(voice.Playing && IsVoice(voice.Stream, type, reply), $"Missing {type} {reply} voice after reset");
            audio.Stop();
        }
        camera.Free();
        await ToSignal(GetTree().CreateTimer(0.15), SceneTreeTimer.SignalName.Timeout);
    }

    private async System.Threading.Tasks.Task VerifyReportPlayback(BattleAudio audio, AudioStreamPlayer voice,
        MapCamera camera, AudioEffectCapture capture, UnitView view)
    {
        var world = new UnitWorld(new TestMap());
        world.StartDeveloperTrial();
        world.SetFreeBuild(true);
        world.SetInstantProduction(true);
        view.Setup(world, camera, new UnitOrders(world, camera, 1));
        camera.CenterOn(camera.Projection.ToWorld(Vector2.One * 10));
        audio.Bind(world, 1);
        void Step()
        {
            world.Step();
            audio.Play(world, camera, view);
        }
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Tent, new(61, 61)));
        Step();
        var tent = world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Tent);
        world.Enqueue(new ProductionCommand(1, 2, tent.Id, ProductionAction.Upgrade));
        Step();
        foreach (var unit in world.Units.Values) unit.NextAttackTick = 1000;
        var guard = world.Spawn(1, new Vector2(65, 82.5f));
        guard.NextAttackTick = 1000;
        world.SpawnZombie(new Vector2(64.5f, 82.5f));
        for (int i = 0; i < 20 && guard.Health == guard.Definition.MaxHealth; i++) Step();
        Check(guard.Health < guard.Definition.MaxHealth, "No off-screen hit in playback fixture");
        world.RequestWave();
        Step();
        async System.Threading.Tasks.Task CheckReport(string cue)
        {
            Check(voice.Playing && voice.Stream.ResourcePath.EndsWith($"/Announcer/{cue}.wav"), $"Expected {cue}");
            capture.ClearBuffer();
            await ToSignal(voice, AudioStreamPlayer.SignalName.Finished);
            var frames = capture.GetBuffer(capture.GetFramesAvailable());
            float peak = frames.Max(f => Mathf.Max(Mathf.Abs(f.X), Mathf.Abs(f.Y)));
            Check(peak is > 0.001f and < 1, $"{cue} silent or clipped");
            GD.Print($"ZD_REPORT_MIX cue={cue} frames={frames.Length} peak={peak:F4}");
        }
        foreach (var cue in new[] { "Construction", "HordeNorth", "UnderAttack", "Upgrade" })
            await CheckReport(cue);
        audio.Toggle();
        world.Enqueue(new BuildCommand(1, 3, BuildAction.Place, BuildingKind.Tent, new(63, 61)));
        Step();
        audio.Toggle();
        Step();
        Check(!voice.Playing, "Muted construction replayed after unmuting");

        var coop = new UnitWorld(new TestMap());
        coop.StartEconomy(cooperative: true);
        view.Setup(coop, camera, new UnitOrders(coop, camera, 2));
        audio.Bind(coop, 2);
        foreach (var (day, cue) in new[] { (13, "HordeNorthSouth"), (23, "HordeEastWest") })
        {
            coop.SetHordeTick((day - 1) * UnitWorld.SecondsPerDay * UnitWorld.TicksPerSecond - 1);
            coop.Step();
            audio.Play(coop, camera, view);
            await CheckReport(cue);
        }

        var final = new UnitWorld(new TestMap());
        final.StartEconomy();
        final.PrepareFinalForTest();
        final.SetHordeTick(89 * UnitWorld.SecondsPerDay * UnitWorld.TicksPerSecond - 1);
        view.Setup(final, camera, new UnitOrders(final, camera, 1));
        audio.Bind(final, 1);
        final.Step();
        audio.Play(final, camera, view);
        await CheckReport("HordeAllSides");
        audio.Stop();
    }

    private static bool IsRangerVoice(AudioStream stream, UnitReply reply) => IsVoice(stream, UnitType.Ranger, reply);

    private static bool IsVoice(AudioStream stream, UnitType type, UnitReply reply, int? variant = null) =>
        stream != null && stream.ResourcePath.StartsWith(
            $"res://assets/audio/voices/en/{type}/{reply}", StringComparison.Ordinal) &&
        (!variant.HasValue || stream.ResourcePath.EndsWith($"/{reply}{variant}.wav", StringComparison.Ordinal));

    private static void VerifyClip(string path)
    {
        var wav = GD.Load<AudioStreamWav>(path);
        Check(wav != null, $"Could not load {path}");
        Check(wav.LoopMode == AudioStreamWav.LoopModeEnum.Disabled, $"{path} must not loop");
        Check(wav.GetLength() > 0 && wav.Data.Any(sample => sample != 0), $"{path} is empty or silent");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
