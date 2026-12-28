using Godot;
using System.Collections.Generic;

public partial class BuildingView
{
    private const int RubbleLimit = 12;
    private const int RubbleLifeTicks = 10;
    private const int RubbleRecentTicks = 4;

    private readonly Dictionary<int, SeenBuilding> _seenBuildings = new();
    private readonly List<int> _expired = new();
    private int _previousDrawTick;
    private readonly List<Rubble> _rubble = new(RubbleLimit);

    private struct SeenBuilding
    {
        public Vector2I Origin;
        public int Size, LastTick, Clock;
        public int Health, HitTick;
        public bool Complete;
        public float Opening;
        public Vector2 Aim;
    }

    private readonly struct Rubble(Vector2I origin, int size, Vector2 center, int tick, int seed)
    {
        public Vector2I Origin { get; } = origin;
        public int Size { get; } = size;
        public Vector2 Center { get; } = center;
        public int Tick { get; } = tick;
        public int Seed { get; } = seed;
    }

    private void ResetSiteEffects()
    {
        _seenBuildings.Clear();
        _rubble.Clear();
    }

    private void DrawSiteEffects(Building building, Vector2[] corners, bool detail)
    {
        int tick = _world.Tick;
        var kind = building.Definition.Kind;
        bool working = !building.Paused && building.Powered && !building.Infected;
        if (building.Definition.IsWall && building.Complete)
        {
            int age = tick - _seenBuildings[building.Id].HitTick;
            if (age is >= 0 and < 6) DrawWallHit(building, corners, age);
        }
        if (!building.Complete && working)
        {
            int pulse = tick % 8;
            if (pulse < 2)
            {
                float progress = (float)building.ProgressTicks / building.Definition.BuildTicks;
                Vector2 anchor = At(corners, 0.22f + 0.6f * progress, 0.28f + 0.45f * progress)
                    + Vector2.Up * Height(10 + pulse * 2);
                Color dust = new("b6afa0");
                dust.A = pulse == 0 ? 0.42f : 0.25f;
                DrawCircle(anchor + new Vector2(-3, 1), 2 + pulse, dust);
                DrawCircle(anchor + new Vector2(2, -1), 1.5f, dust with { A = dust.A * 0.8f });
                if (detail && (tick & 3) == 0)
                {
                    Vector2 spark = anchor + Vector2.Up * 5;
                    DrawLine(spark + new Vector2(-3, 1), spark + new Vector2(1, -2), new Color("f4cd78"), 1.4f, true);
                    DrawCircle(spark + new Vector2(2, -3), 1.2f, new Color("ffe8a4"));
                }
            }
        }

        if (building.Upgrading && working && tick % 7 < 2)
        {
            Vector2 spark = At(corners, 0.5f, 0.48f) + Vector2.Up * Height(18 + tick % 3 * 2);
            DrawCircle(spark, detail ? 3.2f : 2.3f, new Color("f2c77a"));
            if (detail)
            {
                DrawLine(spark + new Vector2(-4, 1), spark + new Vector2(-1, -2), new Color("fff0b3"), 1.3f, true);
                DrawLine(spark + new Vector2(1, -2), spark + new Vector2(4, 1), new Color("d9f1ef"), 1.2f, true);
            }
        }

        if (building.Infected)
        {
            float pulse = 0.2f + 0.13f * (0.5f + 0.5f * Mathf.Sin(tick * 0.42f + building.Id));
            Vector2 center = At(corners, 0.5f, 0.45f) + Vector2.Up * Height(detail ? 24 : 12);
            DrawCircle(center, detail ? 8 : 5, new Color(0.75f, 0.28f, 0.43f, pulse));
        }
        else if (building.Complete && building.Health * 100 <= building.Definition.MaxHealth * 58 &&
                 tick % 10 < 3)
        {
            int phase = tick % 10;
            Vector2 chimney = At(corners, EconomyRules.IsHousing(kind) ? 0.7f : 0.38f,
                0.42f) + Vector2.Up * Height(24 + phase * (detail ? 3 : 2));
            float alpha = 0.3f * (1f - phase / 4f);
            DrawCircle(chimney + new Vector2(phase - 1, -phase * 0.5f), detail ? 2.2f + phase : 2 + phase * 0.6f,
                new Color(0.29f, 0.31f, 0.3f, alpha));
        }
    }

    private int RememberBuilding(Building building)
    {
        SuppressRubbleAt(building.Origin, building.Definition.Size);
        if (!_seenBuildings.TryGetValue(building.Id, out var seen))
        {
            seen.Origin = building.Origin;
            seen.LastTick = _world.Tick;
            seen.HitTick = -6;
            seen.Clock = _world.Tick + (building.Id & 255) * 37;
        }
        int elapsed = _world.Tick - seen.LastTick;
        if (MachineryRunning(building))
        {
            seen.Clock += elapsed;
            if (building.Definition.IsGate)
                seen.Opening = Mathf.MoveToward(seen.Opening, DefenderNearGate(building) ? 1 : 0, elapsed * 0.2f);
        }
        if (building.Definition.IsWall && seen.Health > building.Health && elapsed <= RubbleRecentTicks)
            seen.HitTick = _world.Tick;
        seen.Health = building.Health;
        seen.Size = building.Definition.Size;
        seen.LastTick = _world.Tick;
        seen.Complete = building.Complete;
        _seenBuildings[building.Id] = seen;
        return seen.Clock;
    }

    // Called during the existing combat event pass, including steps between rendered frames.
    internal void CaptureTowerShot(CombatEvent shot)
    {
        if (!_seenBuildings.TryGetValue(shot.SourceId, out var seen)) return;
        seen.Aim = shot.To - shot.From;
        _seenBuildings[shot.SourceId] = seen;
    }

    private bool DefenderNearGate(Building gate)
    {
        for (int i = 0; i < gate.Definition.CellCount; i++)
        {
            var p = gate.Definition.CellAt(gate.Origin, i);
            if (_world.HasDefenderAt(p) || _world.HasDefenderAt(p + Vector2I.Left) ||
                _world.HasDefenderAt(p + Vector2I.Right) || _world.HasDefenderAt(p + Vector2I.Up) ||
                _world.HasDefenderAt(p + Vector2I.Down)) return true;
        }
        return false;
    }

    private void AimTower(Building building, Vector2 center, Vector2 barrel)
    {
        float angle = 0;
        if (AnimationsEnabled && MachineryRunning(building))
        {
            var heading = _seenBuildings[building.Id].Aim;
            var direction = _camera.Projection.ToWorld(heading);
            if (!direction.IsZeroApprox()) angle = barrel.AngleTo(direction);
            int age = _world.Tick + building.Definition.Weapon.AttackTicks - building.NextAttackTick;
            if (building.NextAttackTick > 0 && age is >= 0 and < 4)
                center -= barrel.Rotated(angle).Normalized() * (4 - age);
        }
        DrawSetTransform(center, angle);
    }

    private void SuppressRubbleAt(Vector2I origin, int size)
    {
        for (int i = _rubble.Count - 1; i >= 0; i--)
        {
            var rubble = _rubble[i];
            if (origin.X < rubble.Origin.X + rubble.Size && rubble.Origin.X < origin.X + size &&
                origin.Y < rubble.Origin.Y + rubble.Size && rubble.Origin.Y < origin.Y + size)
                _rubble.RemoveAt(i);
        }
    }

    private void UpdateSiteEffects()
    {
        // Expire off-screen history. Process removals before drawing replacements on the same site.
        _expired.Clear();
        foreach (var (id, seen) in _seenBuildings)
        {
            int age = _world.Tick - seen.LastTick;
            if (age >= 0 && (seen.LastTick == _previousDrawTick || age <= RubbleRecentTicks) &&
                _world.Buildings.ContainsKey(id)) continue;
            if (seen.Complete && age is >= 0 and <= RubbleRecentTicks)
                AddRubble(new Rubble(seen.Origin, seen.Size,
                    (Vector2)seen.Origin + Vector2.One * seen.Size / 2, _world.Tick, id));
            _expired.Add(id);
        }
        foreach (int id in _expired) _seenBuildings.Remove(id);
        _previousDrawTick = _world.Tick;
    }

    private void DrawRubble(Rect2 visible)
    {
        for (int i = _rubble.Count - 1; i >= 0; i--)
        {
            var rubble = _rubble[i];
            int age = _world.Tick - rubble.Tick;
            if (age < 0 || age >= RubbleLifeTicks)
            {
                _rubble.RemoveAt(i);
                continue;
            }
            var anchor = _camera.Projection.ToWorld(rubble.Center);
            if (!visible.HasPoint(anchor)) continue;
            float fade = 1f - age / (float)RubbleLifeTicks;
            Color dust = new(0.56f, 0.52f, 0.45f, fade * 0.42f);
            float spread = 3 + age * 1.15f;
            DrawCircle(anchor + new Vector2(-spread, -age * 0.7f), 2 + age * 0.24f, dust);
            DrawCircle(anchor + new Vector2(spread * 0.55f, -age * 0.95f), 2.8f + age * 0.25f,
                dust with { A = dust.A * 0.7f });
            if (age < 5)
            {
                float side = (rubble.Seed & 1) == 0 ? -1 : 1;
                Vector2 chip = anchor + new Vector2(side * (3 + age * 1.7f), -2 - age * 1.2f);
                DrawLine(chip, chip + new Vector2(side * 2, 2), new Color(0.56f, 0.45f, 0.33f, fade), 1.7f, true);
            }
        }
    }

    private void AddRubble(Rubble rubble)
    {
        if (_rubble.Count == RubbleLimit) _rubble.RemoveAt(0);
        _rubble.Add(rubble);
    }
}
