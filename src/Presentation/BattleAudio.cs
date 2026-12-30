using Godot;
using System.Collections.Generic;

internal enum BattleCue
{
    None, Ranger, Soldier, Sniper, Flamer, Rocket, Punch, Mech, Mutant,
    Walker, Runner, Executive, Chubby, Vaulter, Spitter, AcidImpact, Behemoth, Giant, Tower
}

// Local order replies and committed combat events never feed back into the simulation.
public sealed class BattleAudio
{
    private readonly AudioStreamPlayer _hammer;
    private readonly AudioStreamPlayer _voice = new() { Name = "UnitVoice", VolumeDb = -5 };
    private readonly Dictionary<(UnitType, UnitReply), Queue<AudioStream>> _lines = new();
    private bool _selecting;
    private (UnitType Type, UnitReply Reply)? _pendingOrder;
    private ulong _nextReply;
    private readonly Voices _attacks, _hits, _deaths, _steps;
    private int _nextHammer;
    public bool Muted { get; private set; }

    public BattleAudio(Node scene)
    {
        var units = System.Enum.GetValues<UnitType>();
        _attacks = new Voices(scene, "combat", System.Enum.GetValues<BattleCue>(), 8, -9);
        _hits = new Voices(scene, "hits", units, 2, -14);
        _deaths = new Voices(scene, "deaths", units, 3, -11);
        _steps = new Voices(scene, "steps/left", units, 3, -17, "steps/right");
        _hammer = Effect(scene, 560, 0.08f, 0.25f);
        scene.AddChild(_voice);
        // The headless dummy mixer never finishes non-positional voice playback.
        if (DisplayServer.GetName() == "headless") return;
        _voice.Finished += FinishReply;
        foreach (var type in new[] { UnitType.Ranger, UnitType.Soldier, UnitType.Sniper })
        foreach (var reply in System.Enum.GetValues<UnitReply>())
        {
            int count = reply is UnitReply.Select or UnitReply.Move or UnitReply.AttackMove ? 3 : 2;
            var lines = new Queue<AudioStream>(count);
            for (int i = 1; i <= count; i++)
                lines.Enqueue(GD.Load<AudioStream>($"res://assets/audio/voices/en/{type}/{reply}{i}.wav"));
            _lines.Add((type, reply), lines);
        }
    }

    internal void Respond(UnitType type, UnitReply reply)
    {
        _pendingOrder = null;
        if (Muted || !_lines.ContainsKey((type, reply))) return;
        // A quick select-then-order gets one answer after the greeting. Never queue a chain.
        if (_voice.Playing)
        {
            if (_selecting && reply != UnitReply.Select) _pendingOrder = (type, reply);
            return;
        }
        if ((_selecting && reply != UnitReply.Select) || Time.GetTicksMsec() >= _nextReply)
            PlayReply(type, reply);
    }

    private void FinishReply()
    {
        if (_pendingOrder is not { } order) return;
        _pendingOrder = null;
        PlayReply(order.Type, order.Reply);
    }

    private void PlayReply(UnitType type, UnitReply reply)
    {
        var lines = _lines[(type, reply)];
        var line = lines.Dequeue();
        lines.Enqueue(line);
        _voice.Stream = line;
        _selecting = reply == UnitReply.Select;
        _nextReply = Time.GetTicksMsec() + 1350;
        _voice.Play();
    }

    public void Toggle()
    {
        Muted = !Muted;
        if (Muted) Stop();
    }

    public void Stop()
    {
        _pendingOrder = null;
        _nextReply = 0;
        _voice.Stop();
        _nextHammer = 0;
        _attacks.Stop();
        _hits.Stop();
        _deaths.Stop();
        _steps.Stop();
        _hammer.Stop();
    }

    // Footfalls are collected by the visible gait pass, even on quiet ticks
    // without combat events. Zooming out should not amplify a distant horde.
    internal void BeginSteps(MapCamera camera)
    {
        float radius = Mathf.Min(850, camera.GetViewportRect().Size.Length() * 0.62f / camera.Zoom.X);
        _steps.Begin(camera.GetScreenCenterPosition(), radius);
    }

    internal void OfferStep(UnitType type, Vector2 point, int foot) =>
        _steps.Offer((int)type, point, foot == 2);

    internal void PlaySteps(int tick)
    {
        if (!Muted) _steps.Play(tick);
    }

    // Only ordinary infected attack through Damage. Splash, burning and weapon
    // noise are consequences of an attack and must not start another voice.
    internal static BattleCue Select(CombatEvent e, UnitType type, bool punch) => (e.Kind, type) switch
    {
        (CombatEventKind.Shot, UnitType.Ranger) => BattleCue.Ranger,
        (CombatEventKind.Shot, UnitType.Soldier) => BattleCue.Soldier,
        (CombatEventKind.Shot, UnitType.Sniper) => BattleCue.Sniper,
        (CombatEventKind.Shot, UnitType.Flamer) => BattleCue.Flamer,
        (CombatEventKind.Shot, UnitType.RocketTrooper) => punch ? BattleCue.Punch : BattleCue.Rocket,
        (CombatEventKind.Shot, UnitType.Mech) => BattleCue.Mech,
        (CombatEventKind.Shot, UnitType.Mutant) => BattleCue.Mutant,
        (CombatEventKind.Shot, 0) => BattleCue.Tower,
        (CombatEventKind.Damage, UnitType.Walker) => BattleCue.Walker,
        (CombatEventKind.Damage, UnitType.Runner) => BattleCue.Runner,
        (CombatEventKind.Damage, UnitType.Executive) => BattleCue.Executive,
        (CombatEventKind.Damage, UnitType.Chubby) => BattleCue.Chubby,
        (CombatEventKind.Damage, UnitType.Vaulter) => BattleCue.Vaulter,
        (CombatEventKind.AcidLaunch, _) => BattleCue.Spitter,
        (CombatEventKind.AcidImpact, _) => BattleCue.AcidImpact,
        (CombatEventKind.Sweep, _) when e.Amount == (int)UnitType.Behemoth => BattleCue.Behemoth,
        (CombatEventKind.Sweep, _) when e.Amount == (int)UnitType.Giant => BattleCue.Giant,
        _ => BattleCue.None
    };

    public void Play(UnitWorld world, MapCamera camera, UnitView view)
    {
        if (Muted || world.Events.Count == 0) return;
        var center = camera.GetScreenCenterPosition();
        float radius = camera.GetViewportRect().Size.Length() * 0.85f / camera.Zoom.X;
        var projection = camera.Projection;
        _attacks.Begin(center, radius);
        _hits.Begin(center, radius);
        _deaths.Begin(center, radius);

        for (int i = 0; i < world.Events.Count; i++)
        {
            var e = world.Events[i];
            if (world.Fog is { } fog && (!fog.IsVisible((Vector2I)e.From) || !fog.IsVisible((Vector2I)e.To))) continue;
            if (e.Kind == CombatEventKind.Noise && world.Tick >= _nextHammer &&
                world.Buildings.TryGetValue(e.SourceId, out var site) && !site.Complete)
            {
                _hammer.Play();
                _nextHammer = world.Tick + 5;
            }
            if (e.Kind == CombatEventKind.Death)
            {
                // The victim is already gone. UnitView still knows its type
                // until CaptureEvents processes this death. Buildings have none.
                var fallen = view.KnownType(e.TargetId);
                if (fallen != default) _deaths.Offer((int)fallen, projection.ToWorld(e.To));
                continue;
            }
            // A survivor can take multiple hits in one step. The final unit
            // table excludes lethal hits, and in-place burn ticks need no flinch.
            if (e.Kind == CombatEventKind.Damage && !(e.From == e.To && e.Amount <= 1) &&
                world.Units.TryGetValue(e.TargetId, out var target))
                _hits.Offer((int)target.Definition.Type, projection.ToWorld(e.To));

            if (e.Kind == CombatEventKind.Noise) continue;

            UnitType type = default;
            bool punch = false;
            if (e.Kind is CombatEventKind.Shot or CombatEventKind.Damage)
            {
                if (world.Units.TryGetValue(e.SourceId, out var source))
                {
                    type = source.Definition.Type;
                    punch = source.MeleeMode;
                }
                else
                {
                    // A later hit can kill the attacker in this very step.
                    type = view.KnownType(e.SourceId);
                    if (type == UnitType.RocketTrooper)
                        punch = e.From.DistanceTo(e.To) <= world.Rules.For(type).SecondaryWeapon.AttackRange;
                }
            }
            int cue = (int)Select(e, type, punch);
            if (cue != 0)
                _attacks.Offer(cue, projection.ToWorld(e.Kind == CombatEventKind.AcidImpact ? e.To : e.From));
        }
        _attacks.Play(world.Tick);
        _hits.Play(world.Tick);
        _deaths.Play(world.Tick);
    }

    // Each group has its own budget so a volley cannot drown out a casualty.
    private sealed class Voices
    {
        private readonly AudioStreamPlayer2D[] _players;
        private readonly int[] _playing;
        private readonly AudioStreamWav[] _clips, _alternate;
        private readonly (Vector2 Position, float DistanceSquared, bool Alternate)[] _nearest;
        private Vector2 _center;
        private float _radius;

        public Voices(Node scene, string folder, System.Array cues, int count, float volume, string alternate = null)
        {
            _clips = new AudioStreamWav[cues.Length + 1];
            if (alternate != null) _alternate = new AudioStreamWav[_clips.Length];
            _nearest = new (Vector2, float, bool)[_clips.Length];
            foreach (var cue in cues)
            {
                int id = System.Convert.ToInt32(cue);
                if (id == 0) continue;
                _clips[id] = GD.Load<AudioStreamWav>($"res://assets/audio/{folder}/{cue}.wav");
                if (alternate != null) _alternate[id] = GD.Load<AudioStreamWav>($"res://assets/audio/{alternate}/{cue}.wav");
            }
            _players = new AudioStreamPlayer2D[count];
            _playing = new int[count];
            for (int i = 0; i < count; i++)
            {
                _players[i] = new AudioStreamPlayer2D { VolumeDb = volume, PanningStrength = 0.75f };
                scene.AddChild(_players[i]);
            }
        }

        public void Stop()
        {
            _radius = 0;
            foreach (var player in _players) player.Stop();
        }

        public void Begin(Vector2 center, float radius)
        {
            _center = center;
            _radius = radius;
            for (int i = 1; i < _nearest.Length; i++) _nearest[i].DistanceSquared = radius * radius;
            for (int i = 0; i < _players.Length; i++)
            {
                if (_players[i].Playing) _nearest[_playing[i]].DistanceSquared = -1;
                else _playing[i] = 0;
            }
        }

        public void Offer(int cue, Vector2 point, bool alternate = false)
        {
            float distance = _center.DistanceSquaredTo(point);
            if (distance < _nearest[cue].DistanceSquared) _nearest[cue] = (point, distance, alternate);
        }

        public void Play(int tick)
        {
            for (int slot = 0; slot < _players.Length; slot++)
            {
                if (_playing[slot] != 0) continue;
                int best = 0;
                float closest = _radius * _radius;
                for (int i = 1; i < _nearest.Length; i++)
                {
                    float distance = _nearest[i].DistanceSquared;
                    if (distance < 0 || distance >= closest) continue;
                    closest = distance;
                    best = i;
                }
                if (best == 0) break;
                var player = _players[slot];
                player.Stream = _nearest[best].Alternate ? _alternate[best] : _clips[best];
                player.GlobalPosition = _nearest[best].Position;
                player.MaxDistance = _radius;
                player.PitchScale = 1 + ((tick + best) % 7 - 3) * 0.012f;
                player.Play();
                _playing[slot] = best;
                _nearest[best].DistanceSquared = -1;
            }
        }
    }

    private static AudioStreamPlayer Effect(Node scene, int pitch, float seconds, float noise)
    {
        const int rate = 22050;
        var pcm = new byte[(int)(rate * seconds) * 2];
        var random = new System.Random(pitch);
        for (int i = 0; i < pcm.Length / 2; i++)
        {
            float t = (float)i / rate;
            float pulse = Mathf.Sin(Mathf.Tau * pitch * t);
            float sample = Mathf.Lerp(pulse, random.NextSingle() * 2 - 1, noise) * Mathf.Exp(-5 * t / seconds);
            var value = (short)(sample * 10000);
            pcm[2 * i] = (byte)value;
            pcm[2 * i + 1] = (byte)(value >> 8);
        }
        var player = new AudioStreamPlayer
        {
            Stream = new AudioStreamWav { Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = rate, Data = pcm }
        };
        scene.AddChild(player);
        return player;
    }
}
