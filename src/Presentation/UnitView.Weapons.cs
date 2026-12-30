using Godot;

public partial class UnitView : Node2D
{
    private readonly GradientTexture2D _glow = new()
    {
        Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1, 0.5f),
        Gradient = new Gradient { Colors = [Colors.White, new Color(1, 1, 1, 0)] }
    };

    private void Glow(Vector2 center, float radius, Color color) =>
        DrawTextureRect(_glow, new Rect2(center - Vector2.One * radius, Vector2.One * (2 * radius)), false, color);

    private void DrawRangedAttack(Effect effect, Vector2 muzzle, Vector2 target, float life)
    {
        var forward = muzzle.DirectionTo(target);
        var side = new Vector2(-forward.Y, forward.X);
        float age = 1 - life;
        if (effect.Shooter == UnitType.Flamer)
        {
            DrawFlameBurst(muzzle, target - muzzle, life);
            return;
        }

        if (effect.Shooter == UnitType.Ranger)
        {
            var tail = target - forward * Mathf.Min(16, muzzle.DistanceTo(target) * 0.6f);
            DrawLine(tail, target, _outline with { A = life }, 1.6f, true);
            DrawLine(tail, target, _flash with { A = life }, 0.75f, true);
            for (int i = -1; i <= 1; i += 2)
                DrawLine(tail + side * (2 * i), tail + forward * 4, _flash with { A = life }, 1, true);
            return;
        }

        // Instant hit. A fading streak marks the path of the round, while
        // the hottest part of the muzzle flash lasts only the first tick.
        bool sniper = effect.Shooter == UnitType.Sniper;
        var tracer = sniper ? _highlight : _flash;
        float flash = life * life;
        DrawLine(muzzle.Lerp(target, age), target, tracer with { A = flash * 0.77f }, sniper ? 1.4f : 1, true);
        Glow(muzzle, 9 * life, _flame with { A = flash * 0.85f });
        DrawLine(muzzle, muzzle + forward * (9 * flash), _flash with { A = flash }, 2 * life, true);
        if (effect.Weapon.Shape == AttackShape.Circle)
            DrawBlast(target, life, effect.Shooter == UnitType.RocketTrooper);
    }

    private void DrawFlameBurst(Vector2 muzzle, Vector2 plume, float life)
    {
        var side = plume.Normalized().Orthogonal();
        float age = 1 - life;
        float length = Mathf.Min(120, plume.Length());
        var previous = muzzle;
        for (int i = 0; i < 8; i++)
        {
            float t = (i + 0.5f) / 8;
            float swirl = Mathf.Sin(i * 2.6f + age * 6);
            var center = muzzle + plume * t + Vector2.Up * (age * 10 * t);
            center += side * (swirl * (1 + 4 * t));
            float size = length * 0.065f + t * (10 + age * 9);
            DrawLine(previous, center, _flame with { A = life * (1 - 0.6f * t) }, size * 0.7f, true);
            Glow(center, size, _burning with { A = life * 0.94f });
            Glow(center - plume * 0.025f, size * 0.8f, _flash with { A = life });
            var spark = center + side * (swirl * size * 0.8f);
            DrawLine(spark, spark + plume * 0.027f + side * swirl * 2, _flash with { A = life }, 1, true);
            previous = center;
        }
    }

    private void DrawBlast(Vector2 impact, float life, bool heavy)
    {
        float age = 1 - life;
        float scale = heavy ? 1.35f : 1;
        float spread = (4 + age * (heavy ? 15 : 11)) * scale;
        float puff = (6 + age * (heavy ? 8 : 6)) * scale;
        Glow(impact + new Vector2(-spread * 0.45f, spread * 0.18f), puff,
            _zDark with { A = life * 0.42f });
        Glow(impact + new Vector2(spread * 0.4f, -spread * 0.22f), puff * 0.82f,
            _rocket with { A = life * 0.48f });
        Glow(impact + new Vector2(-spread * 0.12f, -spread * 0.38f), puff * 0.68f,
            _zCoat with { A = life * 0.38f });
        Glow(impact, (heavy ? 18 : 12) * life, _flame with { A = life });
        Glow(impact, 8 * scale * life, _flash with { A = life });

        float wave = (3 + age * (heavy ? 17 : 13)) * scale;
        DrawArc(impact, wave, 0, Mathf.Tau, 20,
            _rocket with { A = life * 0.48f }, 1.5f * life, true);
        for (int i = 0; i < 4; i++)
        {
            float angle = i * (Mathf.Tau / 4) + 0.35f;
            Vector2 radial = Vector2.FromAngle(angle);
            Vector2 start = impact + radial * (2 + age * 3);
            Vector2 end = impact + radial * (7 + age * (heavy ? 13 : 10));
            DrawLine(start, end, _flash with { A = life * 0.75f }, heavy ? 1.8f : 1.4f, true);
        }
    }
}
