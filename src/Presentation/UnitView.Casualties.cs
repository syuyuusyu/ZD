using Godot;
using System.Collections.Generic;

public partial class UnitView
{
    internal const int InfectedBodyTicks = 10 * UnitWorld.TicksPerSecond;
    internal const int InfectedFadeTicks = 2 * UnitWorld.TicksPerSecond;
    private const int GuardBodyTicks = 24;
    private readonly record struct Body(int Tick, int Id, UnitType Type, Vector2 Position, Vector2 Impact);
    // Separate lifetimes keep both expiry queues chronological, even in a mixed volley.
    private readonly Queue<Body> _infectedBodies = new();
    private readonly Queue<Body> _guardBodies = new();
    internal int InfectedBodyCount => _infectedBodies.Count;

    private static Color HitTint(Color baseColor, float age) =>
        baseColor.Lerp(new Color(1.6f, 0.57f, 0.45f), Mathf.Max(0, 1 - age / 2.5f));

    private void Fall(CombatEvent death, Pose pose)
    {
        bool infected = _world.Rules.For(pose.Type).IsZombie;
        var bodies = infected ? _infectedBodies : _guardBodies;
        if (bodies.Count >= (infected ? 10_000 : 1024)) bodies.Dequeue();
        // Burning in place has no incoming vector. Fall away from the last facing.
        var impact = pose.Impact.IsZeroApprox() ? -pose.Direction : pose.Impact;
        bodies.Enqueue(new Body(death.Tick, death.TargetId, pose.Type, death.From, impact));
    }

    private void ExpireBodies(Queue<Body> bodies, int lifetime)
    {
        while (bodies.TryPeek(out var body) && _world.Tick - body.Tick >= lifetime)
            bodies.Dequeue();
    }

    private void DrawBodies(Queue<Body> bodies, int lifetime, int fade, MapProjection projection,
        Rect2 visible, float substep)
    {
        foreach (var body in bodies)
        {
            if (_world.Fog?.IsVisible((Vector2I)body.Position) == false) continue;
            var feet = projection.ToWorld(body.Position);
            if (!visible.HasPoint(feet)) continue;
            float age = _world.Tick - body.Tick + substep;
            float alpha = Mathf.Clamp((lifetime - age) / fade, 0, 1);
            float scale = UnitArt.Scale(body.Type);
            var away = projection.ToWorld(body.Impact).Normalized();
            var pose = new Pose { Type = body.Type, Facing = UnitArt.FacingFor(-away, UnitArt.Facing.Right, false) };

            // The feet slide to a stop as the upper body pitches back. The
            // prone sprite settles once on impact and stays fixed until fading.
            float slide = Mathf.Max(0, 1 - age / 7);
            feet += away * (5 * scale * (1 - slide * slide));
            float fall = Mathf.Clamp((age - 2) / 4, 0, 1);
            float settle = Mathf.Clamp((age - 6) / 3, 0, 1);
            var shadow = new Vector2(22 + 12 * fall, 9 + 5 * fall) * scale;
            var center = feet + Vector2.Up * (4 * scale * fall);
            DrawTextureRect(_shadow, new Rect2(center - shadow / 2, shadow), false, Colors.White with { A = alpha });

            int frame = age < 2 ? 8 : age < 6 ? 9 : 10;
            var lean = frame == 10 ? Vector2.Zero : away * (0.11f + 0.36f * fall * fall);
            if (frame == 10 && settle < 1)
                feet.Y -= 1.6f * scale * Mathf.Sin(settle * Mathf.Pi);
            var tint = HitTint(Colors.White, age).Lerp(new Color("b8ada5"), settle);
            DrawPose(feet, body.Id, pose, frame, tint with { A = alpha }, lean: lean);
        }
    }
}
