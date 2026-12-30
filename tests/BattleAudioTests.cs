using Godot;
using System;
using System.Linq;

public partial class BattleAudioTests : Node
{
    public override void _Ready() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        try
        {
            VerifyUnitCues();
            VerifyEventFiltering();
            VerifyAudioAssets();
            var audio = new BattleAudio(this);
            if (DisplayServer.GetName() != "headless") await VerifyConstructionStart(audio);
            await VerifyVolley(audio);
            GD.Print("ZD_BATTLE_AUDIO_OK cues=18 unit_types=15 hit_death_assets=30");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_BATTLE_AUDIO_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void VerifyUnitCues()
    {
        var shots = new (UnitType Type, BattleCue Cue)[]
        {
            (UnitType.Ranger, BattleCue.Ranger),
            (UnitType.Soldier, BattleCue.Soldier),
            (UnitType.Sniper, BattleCue.Sniper),
            (UnitType.Flamer, BattleCue.Flamer),
            (UnitType.RocketTrooper, BattleCue.Rocket),
            (UnitType.Mech, BattleCue.Mech),
            (UnitType.Mutant, BattleCue.Mutant)
        };

        foreach (var (type, cue) in shots)
            Check(Select(CombatEventKind.Shot, type) == cue, $"Shot cue for {type}");

        Check(Select(CombatEventKind.Shot, UnitType.RocketTrooper, punch: true) == BattleCue.Punch,
            "Rocket trooper punch cue");
        Check(Select(CombatEventKind.Shot, default) == BattleCue.Tower, "Tower shot cue");
        foreach (var type in new[] { UnitType.Walker, UnitType.Runner, UnitType.Executive, UnitType.Chubby,
                     UnitType.Vaulter, UnitType.Spitter, UnitType.Behemoth, UnitType.Giant })
            Check(Select(CombatEventKind.Shot, type) == BattleCue.None,
                $"Infected attack must not use a defender shot cue for {type}");

        var meleeInfected = new (UnitType Type, BattleCue Cue)[]
        {
            (UnitType.Walker, BattleCue.Walker),
            (UnitType.Runner, BattleCue.Runner),
            (UnitType.Executive, BattleCue.Executive),
            (UnitType.Chubby, BattleCue.Chubby),
            (UnitType.Vaulter, BattleCue.Vaulter)
        };
        foreach (var (type, cue) in meleeInfected)
            Check(Select(CombatEventKind.Damage, type) == cue, $"Melee damage cue for {type}");
        foreach (var type in new[] { UnitType.Ranger, UnitType.Soldier, UnitType.Sniper, UnitType.Flamer,
                     UnitType.RocketTrooper, UnitType.Mech, UnitType.Mutant, UnitType.Spitter,
                     UnitType.Behemoth, UnitType.Giant })
            Check(Select(CombatEventKind.Damage, type) == BattleCue.None,
                $"Non-melee damage should be silent for {type}");

        Check(Select(CombatEventKind.Sweep, default, amount: (int)UnitType.Behemoth) == BattleCue.Behemoth,
            "Sweep cue must use event unit type");
        Check(Select(CombatEventKind.Sweep, UnitType.Giant, amount: (int)UnitType.Behemoth) == BattleCue.Behemoth,
            "Sweep cue ignored event unit type");
        Check(Select(CombatEventKind.Sweep, default, amount: (int)UnitType.Giant) == BattleCue.Giant,
            "Giant sweep cue");
        Check(Select(CombatEventKind.Sweep, default, amount: 0) == BattleCue.None,
            "Invalid sweep unit type should be silent");
    }

    private static void VerifyEventFiltering()
    {
        Check(Select(CombatEventKind.Noise, UnitType.Soldier) == BattleCue.None,
            "Weapon noise retriggered an attack cue");
        Check(Select(CombatEventKind.Death, UnitType.Walker) == BattleCue.None,
            "Death retriggered an impact cue");
        Check(Select(CombatEventKind.Damage, UnitType.Mutant) == BattleCue.None,
            "Defender damage produced a zombie cue");
        Check(Select(CombatEventKind.AcidLaunch, UnitType.Spitter) == BattleCue.Spitter, "Spitter launch");
        Check(Select(CombatEventKind.AcidImpact, default) == BattleCue.AcidImpact,
            "Acid impact lost after spitter death");
    }

    private static void VerifyAudioAssets()
    {
        VerifyClip("res://assets/audio/ConstructionStart.wav");
        var cues = Enum.GetValues<BattleCue>().Where(cue => cue != BattleCue.None).ToArray();
        Check(cues.Length == 18, $"Expected 18 non-empty cues, found {cues.Length}");
        foreach (var cue in cues) VerifyClip($"res://assets/audio/combat/{cue}.wav");
        foreach (var type in Enum.GetValues<UnitType>())
        {
            VerifyClip($"res://assets/audio/hits/{type}.wav");
            VerifyClip($"res://assets/audio/deaths/{type}.wav");
        }
    }

    private async System.Threading.Tasks.Task VerifyConstructionStart(BattleAudio audio)
    {
        var world = new UnitWorld(new TestMap());
        var player = GetNode<AudioStreamPlayer>("ConstructionStart");
        var place = new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new(65, 82));
        audio.Bind(world, 1);
        world.BuildResolved += audio.OnBuild;
        audio.OnBuild(place with { PlayerId = 2 }, CommandResult.Success);
        audio.OnBuild(place, CommandResult.Invalid);
        audio.OnBuild(place with { Action = BuildAction.Cancel }, CommandResult.Success);
        Check(!player.Playing, "Rejected or non-local construction started audio");
        world.Enqueue(place);
        world.ResolvePausedConstruction();
        Check(world.Tick == 0 && player.Playing && player.Stream.ResourcePath == "res://assets/audio/ConstructionStart.wav",
            "Successful paused placement did not play the construction start cue");
        await ToSignal(GetTree().CreateTimer(0.25), SceneTreeTimer.SignalName.Timeout);
        audio.OnBuild(place with { Sequence = 2 }, CommandResult.Success);
        await ToSignal(GetTree().CreateTimer(0.38), SceneTreeTimer.SignalName.Timeout);
        Check(!player.Playing, "Rapid placement restarted the construction cue");
        audio.OnBuild(place, CommandResult.Success);
        audio.Toggle();
        audio.OnBuild(place with { Sequence = 3 }, CommandResult.Success);
        Check(!player.Playing, "Muted construction start cue played");
        audio.Toggle();
        audio.OnBuild(place with { Sequence = 4 }, CommandResult.Success);
        audio.Bind(new UnitWorld(new TestMap()), 1);
        Check(!player.Playing, "Rebinding the world did not stop construction audio");
        GD.Print("ZD_CONSTRUCTION_START_OK");
    }

    private static void VerifyClip(string path)
    {
        var wav = GD.Load<AudioStreamWav>(path);
        Check(wav != null, $"Could not load {path}");
        Check(wav.LoopMode == AudioStreamWav.LoopModeEnum.Disabled, $"{path} must not loop");
        Check(wav.GetLength() > 0 && wav.Data.Any(sample => sample != 0), $"{path} is empty or silent");
    }

    private async System.Threading.Tasks.Task VerifyVolley(BattleAudio audio)
    {
        var world = new UnitWorld(new TestMap());
        var center = new Vector2(66.5f, 84.5f);
        var spitter = world.SpawnZombie(center, type: UnitType.Spitter);
        var secondSpitter = world.SpawnZombie(center + Vector2.Down * 0.8f, type: UnitType.Spitter);
        spitter.Health = secondSpitter.Health = 1;
        world.SpawnZombie(center, type: UnitType.Behemoth);
        world.Spawn(1, center - Vector2.Right * 5, UnitType.RocketTrooper);
        foreach (var type in new[] { UnitType.Ranger, UnitType.Sniper, UnitType.Flamer, UnitType.RocketTrooper,
                     UnitType.Mech, UnitType.Mutant })
            world.Spawn(1, center - Vector2.Right, type);
        for (int i = 0; i < 100; i++) world.Spawn(1, center + Vector2.Right * 3);
        var close = world.Spawn(1, center + Vector2.Down);
        var camera = new MapCamera();
        AddChild(camera);
        var view = new UnitView();
        view.Setup(world, camera, new UnitOrders(world, camera, 1));
        var players = GetChildren().OfType<AudioStreamPlayer2D>().ToArray();
        world.Step();
        Check(world.Events.Count(e => e.Kind == CombatEventKind.Shot) == 108 &&
            world.Events.Any(e => e.Kind == CombatEventKind.AcidLaunch), "Mixed volley setup");
        Check(world.Events.Count(e => e.Kind == CombatEventKind.Death &&
                (e.TargetId == spitter.Id || e.TargetId == secondSpitter.Id)) == 2,
            "Volley did not produce the expected same-type deaths");
        camera.CenterOn(camera.Projection.ToWorld(close.Position));
        // The headless dummy driver does not mix frames. Check actual samples
        // during a windowed movie export, in addition to the voice assertions.
        AudioEffectCapture capture = null;
        if (DisplayServer.GetName() != "headless")
        {
            capture = new AudioEffectCapture { BufferLength = 1 };
            AudioServer.AddBusEffect(0, capture);
        }
        audio.Play(world, camera, view);
        var paths = PlayingPaths(players);
        Check(paths.Count(path => path.Contains("/combat/")) == 8,
            "Mixed volley exceeded or missed the attack voice limit");
        var rifle = players.Single(p => p.Playing && p.Stream.ResourcePath.EndsWith("/combat/Soldier.wav"));
        Check(rifle.GlobalPosition.IsEqualApprox(camera.GlobalPosition), "Did not choose the nearest rifle");
        Check(!paths.Any(path => path.EndsWith("/combat/Rocket.wav")), "Distant shot won");
        // The flamer also damages nearby guards, who can be closer than the behemoth.
        var hits = paths.Where(path => path.Contains("/hits/")).ToArray();
        Check(hits.Length == 2 && hits.All(path => world.Events.Any(e =>
            e.Kind == CombatEventKind.Damage && world.Units.TryGetValue(e.TargetId, out var survivor) &&
            path.EndsWith($"/{survivor.Definition.Type}.wav"))), "Hit voices must correspond to survivors");
        Check(paths.Single(path => path.Contains("/deaths/")).EndsWith("/Spitter.wav"),
            "Two spitter deaths should produce a single voice");
        if (capture != null)
        {
            await ToSignal(GetTree().CreateTimer(0.68), SceneTreeTimer.SignalName.Timeout);
            var frames = capture.GetBuffer(capture.GetFramesAvailable());
            AudioServer.RemoveBusEffect(0, AudioServer.GetBusEffectCount(0) - 1);
            Check(frames.Length > 0, "Movie export produced no audio frames");
            float peak = frames.Max(f => Mathf.Max(Mathf.Abs(f.X), Mathf.Abs(f.Y)));
            GD.Print($"ZD_AUDIO_MIX frames={frames.Length} peak={peak:F4}");
            Check(peak is > 0.001f and < 1, "Mixed audio was silent or clipped");
        }
        audio.Toggle();
        audio.Play(world, camera, view);
        Check(players.All(p => !p.Playing), "Mute did not stop or suppress attack, hit, or death audio");
        audio.Toggle();
        camera.CenterOn(camera.Projection.ToWorld(Vector2.One * 10));
        audio.Play(world, camera, view);
        Check(players.All(p => !p.Playing), "Remote volley was audible");

        audio.Stop();
        camera.CenterOn(camera.Projection.ToWorld(center));
        var crowd = new UnitWorld(new TestMap());
        crowd.Spawn(1, center - Vector2.Right * 4, UnitType.RocketTrooper);
        UnitType[] victims = [UnitType.Walker, UnitType.Runner, UnitType.Executive, UnitType.Vaulter];
        for (int i = 0; i < 600; i++) crowd.SpawnZombie(center, type: victims[i % victims.Length]).Health = 1;
        foreach (var type in new[] { UnitType.Chubby, UnitType.Behemoth, UnitType.Spitter })
            crowd.SpawnZombie(center, type: type);
        view.Setup(crowd, camera, new UnitOrders(crowd, camera, 1));
        crowd.Step();
        Check(crowd.Events.Count(e => e.Kind == CombatEventKind.Death) == 600, "Splash damage setup");
        audio.Play(crowd, camera, view);
        paths = PlayingPaths(players);
        Check(paths.Count(p => p.Contains("/hits/")) == 2 && paths.Count(p => p.Contains("/deaths/")) == 3 &&
            paths.Distinct().Count() == paths.Length, "Crowd voice limits or deduplication failed");

        audio.Stop();
        var burnWorld = new UnitWorld(new TestMap());
        var burner = burnWorld.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Flamer);
        burnWorld.SpawnZombie(new Vector2(67.5f, 82.5f), type: UnitType.Chubby);
        view.Setup(burnWorld, camera, new UnitOrders(burnWorld, camera, 1));
        burnWorld.Step();
        burnWorld.Destroy(burner.Id);
        for (int i = 0; i < 5 && !burnWorld.Events.Any(IsBurnTick); i++) burnWorld.Step();
        Check(burnWorld.Events.Any(IsBurnTick), "Burn scenario did not produce a periodic damage event");
        audio.Play(burnWorld, camera, view);
        Check(!PlayingPaths(players).Contains("res://assets/audio/hits/Chubby.wav"),
            "Periodic burn damage retriggered a hit voice");
        view.Free();
        camera.Free();
    }

    private static bool IsBurnTick(CombatEvent e) => e.Kind == CombatEventKind.Damage &&
        e.From == e.To && e.Amount <= 1;

    private static string[] PlayingPaths(AudioStreamPlayer2D[] players) => players
        .Where(player => player.Playing && player.Stream != null)
        .Select(player => player.Stream.ResourcePath)
        .ToArray();

    private static BattleCue Select(CombatEventKind kind, UnitType type, bool punch = false, int amount = 0)
    {
        var entry = new CombatEvent(0, 1, kind, 0, 0, Vector2.Zero, Vector2.Zero, amount);
        return BattleAudio.Select(entry, type, punch);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
