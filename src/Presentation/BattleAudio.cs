using Godot;

// Audio is a consumer of committed events. Limit simultaneous sounds during volleys.
public sealed class BattleAudio
{
    private readonly AudioStreamPlayer _shot, _hammer;
    private int _nextShot, _nextHammer;
    public bool Muted { get; private set; }

    public BattleAudio(Node scene)
    {
        _shot = Effect(scene, 105, 0.12f, 0.8f);
        _hammer = Effect(scene, 560, 0.08f, 0.25f);
    }

    public void Toggle()
    {
        Muted = !Muted;
        if (Muted) Stop();
    }

    public void Stop()
    {
        _nextShot = _nextHammer = 0;
        _shot.Stop();
        _hammer.Stop();
    }

    public void Play(UnitWorld world)
    {
        if (Muted || DisplayServer.GetName() == "headless") return;
        foreach (var e in world.Events)
        {
            if (e.Kind == CombatEventKind.Shot && world.Tick >= _nextShot)
            {
                _shot.Play();
                _nextShot = world.Tick + 3;
            }
            if (e.Kind == CombatEventKind.Noise && world.Tick >= _nextHammer &&
                world.Buildings.TryGetValue(e.SourceId, out var site) && !site.Complete)
            {
                _hammer.Play();
                _nextHammer = world.Tick + 5;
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
