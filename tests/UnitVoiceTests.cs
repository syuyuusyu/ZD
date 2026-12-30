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
            // The headless dummy driver never mixes or finishes AudioStreamPlayer streams.
            if (DisplayServer.GetName() != "headless") await VerifyPlayback();
            GD.Print($"ZD_UNIT_VOICE_OK replies=6 voiced_types={VoicedTypes.Length} clips={VoicedTypes.Length * 15}");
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

    private async System.Threading.Tasks.Task VerifyPlayback()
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
