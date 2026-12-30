using Godot;
using System;
using System.Linq;

public partial class FootstepTests : Node
{
    public override void _Ready() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        try
        {
            VerifyGaits();
            VerifyAssets();
            await VerifyAudioPool();
            GD.Print("ZD_FOOTSTEPS_OK unit_types=15 assets=30 voices=3");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_FOOTSTEPS_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void VerifyGaits()
    {
        foreach (var type in Enum.GetValues<UnitType>())
        {
            var unit = NewUnit(type, id: 10);
            UnitArt.Gait gait = default;
            Check(gait.Advance(unit, 0) == 0, $"Initial {type} gait stepped");

            float stride = UnitArt.CycleLength(type);
            unit.RestorePosition(Vector2.Right * (stride / 6 + 0.001f), Vector2.Zero);
            Check(gait.Advance(unit, 1) == 1, $"{type} did not land left at 1/6 cycle");
            Check(gait.Advance(unit, 1) == 0, $"Repeated {type} tick emitted another step");

            Vector2 previous = unit.Position;
            unit.RestorePosition(previous + Vector2.Right * (stride / 2 + 0.001f), previous);
            Check(gait.Advance(unit, 2) == 2, $"{type} did not land right at 2/3 cycle");
            previous = unit.Position;
            unit.RestorePosition(previous, previous);
            Check(gait.Advance(unit, 3) == 0, $"Stopped {type} emitted a step");
        }

        foreach (var type in Enum.GetValues<UnitType>().Where(type => UnitDefinition.For(type).IsZombie))
        {
            var unit = NewUnit(type, id: 5);
            unit.State = ZombieState.Wander;
            UnitArt.Gait gait = default;
            Check(gait.Advance(unit, 0) == 0, $"Initial wandering {type} gait stepped");
            float stride = UnitArt.CycleLength(type, wandering: true);

            unit.RestorePosition(Vector2.Right * (stride / 2 + 0.001f), Vector2.Zero);
            Check(gait.Advance(unit, 1) == 1, $"Wandering {type} did not land left at phase 0");
            Vector2 previous = unit.Position;
            unit.RestorePosition(previous + Vector2.Right * (stride / 2 + 0.001f), previous);
            Check(gait.Advance(unit, 2) == 2, $"Wandering {type} did not land right at phase 1/2");
        }

        var vaulter = NewUnit(UnitType.Vaulter, id: 10);
        vaulter.State = ZombieState.Vaulting;
        UnitArt.Gait vaultGait = default;
        Check(vaultGait.Advance(vaulter, 0) == 0, "Vaulting gait initialized with a step");
        vaulter.RestorePosition(Vector2.Right * UnitArt.CycleLength(UnitType.Vaulter), Vector2.Zero);
        Check(vaultGait.Advance(vaulter, 1) == 0, "Vault movement emitted a footstep");
        vaulter.State = ZombieState.Assault;
        vaulter.VaultDirection = Vector2I.Right;
        vaulter.RestorePosition(vaulter.Position + Vector2.Right * 2, vaulter.Position);
        Check(vaultGait.Advance(vaulter, 2) == 0, "Vault landing emitted a footstep");
    }

    private static void VerifyAssets()
    {
        foreach (var type in Enum.GetValues<UnitType>())
        {
            VerifyClip($"res://assets/audio/steps/left/{type}.wav");
            VerifyClip($"res://assets/audio/steps/right/{type}.wav");
        }
    }

    private async System.Threading.Tasks.Task VerifyAudioPool()
    {
        var camera = new MapCamera();
        AddChild(camera);
        var audio = new BattleAudio(this);
        var players = GetChildren().OfType<AudioStreamPlayer2D>().ToArray();
        var center = camera.GetScreenCenterPosition();

        audio.BeginSteps(camera);
        audio.OfferStep(UnitType.Walker, center + Vector2.Right * 80, 1);
        audio.OfferStep(UnitType.Walker, center + Vector2.Right * 3, 2);
        audio.OfferStep(UnitType.Soldier, center + Vector2.Right * 6, 1);
        audio.OfferStep(UnitType.Ranger, center + Vector2.Right * 9, 2);
        audio.OfferStep(UnitType.Sniper, center + Vector2.Right * 12, 1);
        var types = Enum.GetValues<UnitType>();
        for (int i = 0; i < 80; i++)
        {
            var type = types[i % types.Length];
            audio.OfferStep(type, center + new Vector2(30 + i % 17, 30 + i % 11), (i & 1) + 1);
        }
        audio.PlaySteps(10);

        var paths = PlayingStepPaths(players);
        Check(paths.Length == 3, "Dense footsteps exceeded or missed the three voice limit");
        Check(paths.Contains("res://assets/audio/steps/right/Walker.wav"),
            "Same-type footsteps did not keep the nearest right step");
        Check(paths.Contains("res://assets/audio/steps/left/Soldier.wav") &&
            paths.Contains("res://assets/audio/steps/right/Ranger.wav"),
            "Nearest distinct footsteps were not selected");

        audio.Toggle();
        audio.BeginSteps(camera);
        audio.OfferStep(UnitType.Giant, center, 1);
        audio.PlaySteps(11);
        Check(PlayingStepPaths(players).Length == 0, "Mute did not suppress footsteps");
        audio.Toggle();

        audio.BeginSteps(camera);
        audio.OfferStep(UnitType.Giant, center + Vector2.Right * 2000, 1);
        audio.PlaySteps(12);
        Check(PlayingStepPaths(players).Length == 0, "Distant march was audible");

        audio.BeginSteps(camera);
        audio.OfferStep(UnitType.Giant, center, 1);
        audio.Stop();
        audio.PlaySteps(13);
        Check(PlayingStepPaths(players).Length == 0, "Stop did not clear queued footsteps");
        if (DisplayServer.GetName() != "headless") await VerifyMarch(camera, audio, players);
        camera.Free();
    }

    // Exercise the actual visibility list and audio mixer on a quiet battlefield.
    private async System.Threading.Tasks.Task VerifyMarch(MapCamera camera, BattleAudio audio, AudioStreamPlayer2D[] players)
    {
        var world = new UnitWorld(new TestMap());
        var start = new Vector2(66.5f, 84.5f);
        var soldier = world.Spawn(1, start);
        var view = new UnitView();
        AddChild(view);
        view.Setup(world, camera, new UnitOrders(world, camera, 1));
        camera.CenterOn(camera.Projection.ToWorld(start));
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var capture = new AudioEffectCapture { BufferLength = 3 };
        AudioServer.AddBusEffect(0, capture);
        world.Enqueue(new MoveCommand(1, 1, [soldier.Id], start + Vector2.Right * 4));
        bool left = false, right = false;
        for (int i = 0; i < 28; i++)
        {
            world.Step();
            Check(world.Events.Count == 0, "Movement generated combat noise");
            view.CaptureEvents(audio: audio);
            var path = PlayingStepPaths(players).SingleOrDefault();
            left |= path?.EndsWith("/left/Soldier.wav") == true;
            right |= path?.EndsWith("/right/Soldier.wav") == true;
            await ToSignal(GetTree().CreateTimer(0.049), SceneTreeTimer.SignalName.Timeout);
        }
        var frames = capture.GetBuffer(capture.GetFramesAvailable());
        AudioServer.RemoveBusEffect(0, AudioServer.GetBusEffectCount(0) - 1);
        Check(left && right && frames.Length > 0, "Visible march did not play both steps");
        float peak = frames.Max(f => Mathf.Max(Mathf.Abs(f.X), Mathf.Abs(f.Y)));
        Check(peak is > 0.001f and < 1, "Footsteps silent or clipped");
        GD.Print($"ZD_FOOTSTEP_MIX frames={frames.Length} peak={peak:F4}");
        audio.Stop();

        // Lose sight between drawing a walker and its next footfall.
        var hidden = new UnitWorld(new TestMap());
        var walker = hidden.SpawnZombie(start, type: UnitType.Walker);
        view.Setup(hidden, camera, new UnitOrders(hidden, camera, 1));
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        hidden.EnableFog();
        hidden.Step();
        walker.RestorePosition(start + Vector2.Right * 0.45f, start);
        view.CaptureEvents(audio: audio);
        Check(PlayingStepPaths(players).Length == 0, "A hidden walker revealed its position");
        view.Free();
    }

    private static Unit NewUnit(UnitType type, int id)
    {
        var definition = UnitDefinition.For(type);
        return new Unit(id, definition.IsZombie ? 0 : 1, Vector2.Zero, definition, false);
    }

    private static void VerifyClip(string path)
    {
        var wav = GD.Load<AudioStreamWav>(path);
        Check(wav != null, $"Could not load {path}");
        Check(wav.LoopMode == AudioStreamWav.LoopModeEnum.Disabled, $"{path} must not loop");
        Check(wav.GetLength() > 0 && wav.Data.Any(sample => sample != 0), $"{path} is empty or silent");
    }

    private static string[] PlayingStepPaths(AudioStreamPlayer2D[] players) => players
        .Where(player => player.Playing && player.Stream != null &&
            player.Stream.ResourcePath.Contains("/audio/steps/", StringComparison.Ordinal))
        .Select(player => player.Stream.ResourcePath)
        .ToArray();

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
