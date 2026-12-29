using Godot;
using System.Collections.Generic;

public partial class UnitView : Node2D
{
    internal enum DetailMode { Normal, Placeholder, Animated }
    internal DetailMode Detail { get; set; } = DetailMode.Normal;
    internal bool InterpolateMovement { get; set; } = true;
    internal int VisibleCount { get; private set; }
    internal double DrawMs { get; private set; }

    private readonly Color _outline = new("112f41");
    private readonly Color _helmet = new("4ca3eb"), _highlight = new("aadfff");
    private readonly Color _selected = new("d2ff66");
    private readonly Color _ambientShadow = new(1, 1, 1, 0.48f), _footShadow = new(0, 0, 0, 0.62f);
    private readonly GradientTexture2D _shadow = new()
    {
        Width = 64, Height = 64, Fill = GradientTexture2D.FillEnum.Radial,
        FillFrom = new Vector2(0.5f, 0.5f), FillTo = new Vector2(1, 0.5f),
        Gradient = new Gradient { Colors = new[] { new Color("101c22b0"), new Color("101c2200") } }
    };
    private UnitWorld _world;
    private MapCamera _camera;
    private UnitOrders _orders;
    private Vector2 _target;
    private float _pulse;
    private bool _accepted;
    private UnitOrderKind _targetKind;
    private readonly List<Effect> _effects = new();
    // A burst of damage rings must not use up all slots for death animations.
    private const int FallTicks = 24;
    private readonly Queue<(int Tick, int Id, Vector2 Position, Pose Pose)> _fallen = new();
    private readonly Color _zCoat = new("746749"), _zDark = new("454b35");
    private readonly Color _flash = new("ffe7a0"), _hurt = new("ff7054");
    private readonly Color _flame = new("ff8b35"), _rocket = new("d2b36b");
    private readonly Color _burning = new("ff552b"), _veteran = new("f4d46a");
    private readonly Color _acid = new("b6ec55"), _acidDark = new("385d43"), _acidGlow = new("e0ff83");
    private readonly Color _behemothMark = new("ffd08a"), _giantMark = new("69e0c4");
    private readonly Vector2[] _acidRadiusPolygon = new Vector2[24];
    private readonly Vector2[] _acidRadiusOutline = new Vector2[25];
    private readonly Vector2[] _sweepPolygon = new Vector2[20];
    private readonly Texture2D _atlas = GD.Load<Texture2D>("res://assets/units/combat-eight.png");
    private readonly Texture2D _motion = GD.Load<Texture2D>("res://assets/units/combat-motion.png");
    private readonly Texture2D _stride = GD.Load<Texture2D>("res://assets/units/combat-stride.png");
    private readonly List<(Unit Unit, Vector2 Feet)> _actors = new();
    private readonly Dictionary<int, Pose> _poses = new();
    private struct Pose
    {
        public UnitType Type;
        public Vector2 Direction;
        public UnitArt.Facing Facing;
        public UnitArt.Gait Gait;
        public int FireTick, HurtUntil;
        public bool Punch, FastFire;
    }

    public int LocalPlayer { get; set; }
    private ulong _snapshotFrame;

    private sealed class Effect(CombatEvent data, WeaponDefinition weapon, float duration)
    {
        public readonly CombatEvent Data = data;
        public readonly WeaponDefinition Weapon = weapon;
        public readonly float Duration = duration;
        public UnitType Shooter;
        public int TowerSlot = -1;
        public bool Ballista;
    }

    // Called after each simulation step, including when several steps occur in one frame.
    public void CaptureEvents(BuildingView buildings = null)
    {
        _snapshotFrame = Engine.GetPhysicsFrames();
        // Accumulate even when fast-forward or catch-up skips a draw. Only
        // track actors in the previous view, using the current snapshot.
        foreach (var (actor, _) in _actors)
        {
            if (!_world.Units.TryGetValue(actor.Id, out var unit) || !_poses.TryGetValue(actor.Id, out var pose)) continue;
            pose.Gait.Sample(unit, _world.Tick, 1);
            _poses[actor.Id] = pose;
        }
        while (_fallen.TryPeek(out var body) && _world.Tick - body.Tick >= FallTicks)
            _fallen.Dequeue();
        for (int i = _effects.Count - 1; i >= 0; i--)
            if (_world.Tick - _effects[i].Data.Tick >= _effects[i].Duration * UnitWorld.TicksPerSecond)
                _effects.RemoveAt(i);
        foreach (var e in _world.Events)
        {
            if (e.Kind == CombatEventKind.Noise && (e.Sequence & 7) != 0) continue;
            float duration = e.Kind switch
            {
                CombatEventKind.Shot => 0.25f,
                CombatEventKind.Damage => 0.28f,
                CombatEventKind.Death => 0.75f,
                CombatEventKind.Noise => 0.45f,
                CombatEventKind.AcidLaunch => 0.22f,
                CombatEventKind.AcidImpact => 0.62f,
                CombatEventKind.Sweep => 0.34f,
                _ => 0
            };
            // Bound presentation work during simultaneous combat.
            WeaponDefinition weapon = null;
            UnitType shooter = default;
            int slot = -1;
            // A killing shot can clear TargetId before the frame is drawn.
            if (e.Kind == CombatEventKind.Shot && _world.Units.TryGetValue(e.SourceId, out var source))
            {
                weapon = source.Weapon;
                shooter = source.Definition.Type;
                if (source.Garrisoned) slot = _world.GarrisonSlot(source);
                _poses.TryGetValue(e.SourceId, out var pose);
                pose.Type = source.Definition.Type;
                pose.Direction = e.To - e.From;
                pose.FastFire = weapon.AttackTicks < 8;
                pose.FireTick = e.Tick;
                pose.Punch = source.MeleeMode;
                _poses[e.SourceId] = pose;
            }
            else if (e.Kind == CombatEventKind.Shot)
                buildings?.CaptureTowerShot(e);
            else if (e.Kind == CombatEventKind.Sweep)
                weapon = _world.Rules.For((UnitType)e.Amount).Weapon;
            else if (e.Kind == CombatEventKind.Damage && _poses.TryGetValue(e.TargetId, out var hurt))
            {
                hurt.HurtUntil = e.Tick + 2;
                _poses[e.TargetId] = hurt;
            }
            else if (e.Kind == CombatEventKind.Death && _poses.Remove(e.TargetId, out var fallen))
            {
                if (_fallen.Count == 512) _fallen.Dequeue();
                _fallen.Enqueue((e.Tick, e.TargetId, e.From, fallen));
                continue;
            }
            if (duration > 0 && _effects.Count < 512)
                _effects.Add(new Effect(e, weapon, duration)
                {
                    Shooter = shooter, TowerSlot = slot,
                    Ballista = e.Kind == CombatEventKind.Shot && shooter == 0 &&
                        _world.Buildings.ContainsKey(e.SourceId)
                });
        }
        // Developer removals can bypass combat events.
        if (_poses.Count > _world.Units.Count + 64)
            foreach (int id in _poses.Keys)
                if (!_world.Units.ContainsKey(id)) _poses.Remove(id);
    }
    public bool ShowPaths { get; set; }

    public void Setup(UnitWorld world, MapCamera camera, UnitOrders orders)
    {
        if (_world != null) _world.CommandResolved -= OnMove;
        _effects.Clear();
        _fallen.Clear();
        _poses.Clear();
        _actors.Clear();
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        _pulse = 0;
        _world = world;
        _camera = camera;
        _orders = orders;
        world.CommandResolved += OnMove;
    }

    private void OnMove(MoveCommand command, bool accepted)
    {
        if (LocalPlayer != 0 && command.PlayerId != LocalPlayer) return;
        _target = command.Target;
        _targetKind = command.Kind;
        _accepted = accepted;
        _pulse = 0.65f;
    }

    public static Vector2 Feet(Unit unit, MapProjection projection)
    {
        float fraction = (float)Engine.GetPhysicsInterpolationFraction();
        return Feet(unit, projection, fraction);
    }

    private static Vector2 Feet(Unit unit, MapProjection projection, float fraction)
    {
        return projection.ToWorld(unit.PreviousPosition.Lerp(unit.Position, fraction));
    }

    private static Vector2 DeckOffset(int slot, MapProjection projection) =>
        new((slot % 2 == 0 ? -1 : 1) * (projection.Isometric ? 12 : 10),
            (projection.Isometric ? -60 : -5) + (slot / 2) * 16);

    internal static Vector2 DisplayFeet(UnitWorld world, Unit unit, MapProjection projection) =>
        unit.Garrisoned ? projection.ToWorld(unit.Position) + DeckOffset(world.GarrisonSlot(unit), projection)
            : Feet(unit, projection);

    public override void _Process(double delta)
    {
        _pulse -= (float)delta;
        QueueRedraw();
    }

    private Rect2 VisibleArea()
    {
        var inverse = GetCanvasTransform().AffineInverse();
        var view = GetViewportRect();
        var a = inverse * view.Position;
        var b = inverse * view.End;
        return new Rect2(a, b - a).Abs();
    }

    public override void _Draw()
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        VisibleCount = 0;
        DrawMs = 0;
        if (_camera == null || _world == null) return;
        var projection = _camera.Projection;
        // Hold both the feet and the gait while paused or waiting for a snapshot.
        float fraction = !InterpolateMovement || _snapshotFrame != Engine.GetPhysicsFrames()
            ? 1 : (float)Engine.GetPhysicsInterpolationFraction();
        var viewport = VisibleArea();
        var visible = viewport.Grow(80);
        bool dense = Detail == DetailMode.Normal && _world.Units.Count > 600 && _camera.Zoom.X < 1.1f;
        if (_pulse > 0)
        {
            var pos = projection.ToWorld(_target);
            Color color = !_accepted ? new Color("ff784d") : OrderColor(_targetKind);
            DrawArc(pos, 9 + _pulse * 26, 0, Mathf.Tau, 32, color, 2.5f, true);
            if (_accepted) DrawCircle(pos, 4, color);
            else
            {
                DrawLine(pos - Vector2.One * 6, pos + Vector2.One * 6, color, 3);
                DrawLine(pos - new Vector2(6, -6), pos + new Vector2(6, -6), color, 3);
            }
        }

        int paths = 0;
        Unit itinerary = null;
        foreach (int id in _orders.Selected)
        {
            if (!_world.Units.TryGetValue(id, out var unit) || !unit.Destination.HasValue) continue;
            if (unit.Orders.Count > (itinerary?.Orders.Count ?? 1)) itinerary = unit;
            if (unit.RouteVersion < 0) continue;
            DrawCircle(projection.ToWorld(unit.Slot), 2, unit.HasTemporarySlot ? new Color("ffb86b") : OrderColor(unit.CurrentOrder));
            if (!ShowPaths || unit.Waiting || paths >= 3) continue;
            paths++;
            var start = Feet(unit, projection, fraction);
            foreach (var waypoint in unit.Route)
            {
                var end = projection.ToWorld(waypoint);
                DrawLine(start, end, _outline, 4, true);
                DrawLine(start, end, new Color("72f5ec"), 2, true);
                DrawCircle(end, 3, _highlight);
                start = end;
            }
        }

        if (itinerary != null) DrawItinerary(itinerary, projection);

        _actors.Clear();
        foreach (var unit in _world.Units.Values)
        {
            var feet = unit.Garrisoned ? DisplayFeet(_world, unit, projection) : Feet(unit, projection, fraction);
            if (viewport.HasPoint(feet)) VisibleCount++;
            if (!visible.HasPoint(feet)) continue;
            if (Detail == DetailMode.Placeholder)
            {
                DrawCircle(feet, 4, unit.IsZombie ? _zCoat : SoldierColor(unit));
                continue;
            }
            _actors.Add((unit, feet));
            if (dense && unit.IsZombie) continue;
            float scale = UnitArt.Scale(unit.Definition.Type);
            DrawSetTransform(feet, 0, new Vector2(1, 0.52f) * scale);
            if (unit.IsZombie && unit.State != ZombieState.Vaulting)
                DrawTextureRect(_shadow, new Rect2(-13, -9, 26, 13), false, _ambientShadow);
            else
                DrawTextureRect(_shadow, new Rect2(-10, -10, 20, 20), false);
            if (_orders.Selected.Contains(unit.Id))
                DrawArc(Vector2.Zero, 10, 0, Mathf.Tau, 24, _selected, 2.5f, true);
            else if (!unit.IsZombie)
                DrawArc(Vector2.Zero, 9, 0.4f, 2.74f, 12, SoldierColor(unit), 2, true);
        }
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        DrawFallen(projection, visible);
        // Stable painter order, with only the on-screen population in the scratch list.
        _actors.Sort(static (a, b) =>
        {
            int order = a.Feet.Y.CompareTo(b.Feet.Y);
            return order != 0 ? order : a.Unit.Id.CompareTo(b.Unit.Id);
        });
        foreach (var (unit, feet) in _actors)
            DrawActor(unit, feet, projection, fraction, dense);
        foreach (var (unit, feet) in _actors)
        {
            bool selected = _orders.Selected.Contains(unit.Id);
            float scale = UnitArt.Scale(unit.Definition.Type);
            if (unit.Burning)
            {
                DrawLine(feet + new Vector2(-5, -13) * scale, feet + new Vector2(-7, -20) * scale, _burning, 2);
                DrawLine(feet + new Vector2(2, -16) * scale, feet + new Vector2(4, -23) * scale, _flame, 2);
                DrawCircle(feet + new Vector2(5, -17) * scale, 1.5f, _veteran);
            }
            if (!unit.IsZombie && unit.Veteran)
            {
                var star = feet + new Vector2(-8, -25) * scale;
                DrawCircle(star, 2.2f, _veteran);
                DrawLine(star, star + Vector2.Right * 3, _outline, 1);
            }
            if ((!dense && unit.Health < unit.Definition.MaxHealth) || selected)
            {
                float ratio = Mathf.Clamp((float)unit.Health / unit.Definition.MaxHealth, 0, 1);
                var bar = feet - new Vector2(10, 32) * scale;
                DrawRect(new Rect2(bar, new Vector2(20 * scale, 4)), _outline);
                DrawRect(new Rect2(bar + Vector2.One, new Vector2((20 * scale - 2) * ratio, 2)),
                    unit.IsZombie ? _hurt : _selected);
            }
        }
        DrawEffects(projection, visible);
        DrawAcidFlights(projection, visible, InterpolateMovement ? fraction : 0);
        DrawMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    private Color SoldierColor(Unit unit) => LocalPlayer == 0 || unit.OwnerId == LocalPlayer
        ? _helmet : new Color("f0a45e");

    private void DrawActor(Unit unit, Vector2 feet, MapProjection projection, float fraction, bool dense)
    {
        _poses.TryGetValue(unit.Id, out var pose);
        pose.Type = unit.Definition.Type;
        int tick = _world.Tick;
        int frame = UnitArt.Frame(unit, tick, pose.Gait.Sample(unit, tick, fraction));
        // A vaulter can already be winding up again one tick after landing a hit.
        // Let the last swing settle during the first part of that windup.
        if (frame == 7 && unit.State == ZombieState.Attack && unit.Weapon.AttackTicks - unit.Weapon.WindupTicks < 3)
        {
            pose.FireTick = unit.NextAttackTick - unit.Weapon.AttackTicks + unit.Weapon.WindupTicks;
            pose.FastFire = true;
            pose.Direction = unit.Approach - unit.Position;
        }
        if (unit.State == ZombieState.Vaulting)
        {
            pose.Direction = unit.VaultDirection;
            feet.Y -= VaultLift(unit, tick);
        }
        else if (pose.FireTick > 0 && tick - pose.FireTick < (pose.FastFire ? 3 : 6) &&
                 (tick == pose.FireTick || !UnitArt.IsMoving(frame)))
            frame = UnitArt.ImpactFrame(tick - pose.FireTick, pose.FastFire, pose.Punch);
        else if (UnitArt.IsMoving(frame))
        {
            pose.FireTick = 0;
            pose.Direction = unit.Position - unit.PreviousPosition;
        }
        else if (unit.State is ZombieState.Attack or ZombieState.Windup)
            pose.Direction = unit.Approach - unit.Position;
        else if (!unit.IsZombie && _world.Units.TryGetValue(unit.TargetId, out var target))
            pose.Direction = target.Position - unit.Position;
        var screenDirection = projection.ToWorld(pose.Direction);
        bool locomotion = frame < 2 || UnitArt.IsMoving(frame);
        pose.Facing = UnitArt.FacingFor(screenDirection, pose.Facing, locomotion && unit.State != ZombieState.Attack);
        _poses[unit.Id] = pose;
        // Recoil and the short forward melee lunge follow the same tick as
        // the impact pose. Leave the feet used by selection and movement alone.
        if (frame is 7 or 11 or 17 or 20)
        {
            float push = unit.IsZombie || pose.Punch || unit.Definition.Type == UnitType.Mutant ? 4f : -3f;
            feet += screenDirection.Normalized() * (frame is 17 or 20 ? push * 0.4f : push);
        }
        Color tint = unit.IsZombie && !unit.Assailant ? new Color(1, 0.93f, 0.96f) : Colors.White;
        if (tick < pose.HurtUntil && locomotion) frame = 8;
        DrawPose(feet, unit.Id, pose, frame, tint, !dense && unit.IsZombie && unit.State != ZombieState.Vaulting);
    }

    private void DrawPose(Vector2 feet, int id, Pose pose, int frame, Color tint, bool contact = false)
    {
        float size = 34 * UnitArt.Scale(pose.Type);
        bool left = UnitArt.Mirror(pose.Facing);
        int column = UnitArt.Column(frame, pose.Facing);
        int row = UnitArt.SpriteRow(UnitArt.Row(pose.Type, id), frame, pose.Facing);
        var origin = feet - new Vector2(size / 2, size * UnitArt.Feet / UnitArt.Cell);
        var region = new Rect2(column * UnitArt.Cell, row * UnitArt.Cell, UnitArt.Cell, UnitArt.Cell);
        var texture = frame >= UnitArt.StrideStart ? _stride : frame >= UnitArt.MotionStart ? _motion : _atlas;
        float width = left ? -size : size;
        if (contact)
        {
            // Project only the lowest opaque strip onto the ground. Its alpha
            // follows the planted shoe even in mirrored, wide-stride poses.
            var soles = new Rect2(region.Position.X, region.Position.Y + UnitArt.Feet - 8, UnitArt.Cell, 8);
            float depth = size * 6 / UnitArt.Cell;
            var shadow = new Rect2(origin.X, feet.Y - depth / 2, width, depth);
            DrawTextureRectRegion(texture, shadow, soles, _footShadow);
        }
        DrawTextureRectRegion(texture, new Rect2(origin, new Vector2(width, size)), region, tint);
    }

    private void DrawFallen(MapProjection projection, Rect2 visible)
    {
        foreach (var body in _fallen)
        {
            var feet = projection.ToWorld(body.Position);
            if (!visible.HasPoint(feet)) continue;
            int age = _world.Tick - body.Tick;
            var pose = body.Pose;
            var direction = projection.ToWorld(pose.Direction);
            pose.Facing = UnitArt.FacingFor(direction, pose.Facing);
            int frame = age < 2 ? 8 : age < 5 ? 9 : 10;
            feet -= direction.Normalized() * (Mathf.Min(age, 5) * UnitArt.Scale(pose.Type));
            DrawPose(feet, body.Id, pose, frame, Colors.White with { A = Mathf.Min(1, (FallTicks - age) / 8f) });
        }
    }

    private static float VaultLift(Unit unit, int tick)
    {
        float progress = Mathf.Clamp(1f - (unit.VaultEndTick - tick) / (float)UnitWorld.VaultTicks,
            0f, 1f);
        return Mathf.Sin(progress * Mathf.Pi) * 17f;
    }

    private void DrawEffects(MapProjection projection, Rect2 visible)
    {
        foreach (var effect in _effects)
        {
            var e = effect.Data;
            Vector2 from = projection.ToWorld(e.From);
            Vector2 to = projection.ToWorld(e.To);
            if (!visible.HasPoint(from) && !visible.HasPoint(to)) continue;
            float life = 1 - (_world.Tick - e.Tick) / (effect.Duration * UnitWorld.TicksPerSecond);
            switch (e.Kind)
            {
                case CombatEventKind.Shot:
                    var weapon = effect.Weapon;
                    var facing = UnitArt.FacingFor(to - from, UnitArt.Facing.Right, false);
                    var offset = UnitArt.Muzzle(effect.Shooter, facing);
                    if (effect.TowerSlot >= 0) from += DeckOffset(effect.TowerSlot, projection);
                    var shotFrom = effect.Ballista
                        ? from + Vector2.Up * (projection.Isometric ? 63 : 2) + (to - from).Normalized() * 21
                        : from + offset;
                    var shotTo = to + Vector2.Up * 9;
                    var axis = (shotTo - shotFrom).Normalized();
                    float age = 1 - life;
                    if (weapon?.Shape == AttackShape.Cone)
                    {
                        DrawAttackArc(projection, e.From, e.To, weapon.Radius, weapon.ArcDegrees, life, _flame,
                            effect.Shooter == UnitType.Flamer ? shotFrom : from + Vector2.Up * 12);
                        if (effect.Shooter == UnitType.Flamer)
                        {
                            for (int n = -1; n <= 1; n++)
                            {
                                var jet = (shotTo - shotFrom).Rotated(n * 0.18f);
                                DrawLine(shotFrom, shotFrom + jet * (0.55f + age * 0.6f),
                                    _flame with { A = life * 0.65f }, 7, true);
                                DrawCircle(shotFrom + jet * (0.4f + age * 0.6f), 4 * life, _flash with { A = life });
                            }
                        }
                    }
                    else if (weapon?.Shape == AttackShape.Circle)
                    {
                        DrawAttackCircle(projection, e.To, weapon.Radius, life, _rocket);
                        DrawLine(shotFrom, shotTo, _flash with { A = life * 0.55f }, 1, true);
                        DrawCircle(shotTo, 6 + 15 * age, _flame with { A = life * 0.55f });
                        DrawCircle(shotTo, 7 * life, _flash with { A = life });
                    }
                    else if (weapon?.BlocksOnWalls == true)
                        DrawArc(shotTo, 5 + 8 * age, axis.Angle() - 1, axis.Angle() + 1, 8,
                            _flash with { A = life }, 3, true);
                    else
                    {
                        bool bolt = effect.Ballista || effect.Shooter == UnitType.Ranger;
                        Color color = bolt ? new Color("fff0bb") : _flash;
                        var head = shotFrom.Lerp(shotTo, Mathf.Min(1, 0.25f + age * 1.2f));
                        DrawLine(shotFrom, shotTo, color with { A = life * 0.4f }, 1, true);
                        DrawLine(head - axis * (bolt ? 14 : 9), head, color with { A = life }, bolt ? 2 : 2.5f, true);
                        if (!bolt && life > 0.5f)
                        {
                            var flare = axis * (life * 10);
                            var side = flare.Orthogonal() * 0.36f;
                            DrawLine(shotFrom, shotFrom + flare * 0.6f + side, _flame, 1.6f, true);
                            DrawLine(shotFrom, shotFrom + flare * 0.6f - side, _flame, 1.6f, true);
                            DrawLine(shotFrom, shotFrom + flare, color, 2.6f * life, true);
                            DrawCircle(shotFrom, 2 * life, Colors.White);
                        }
                    }
                    break;
                case CombatEventKind.Damage:
                    DrawArc(to + Vector2.Up * 9, 3 + (1 - life) * 6, 0, Mathf.Tau, 16,
                        _hurt with { A = life * 0.85f }, 1, true);
                    break;
                case CombatEventKind.Death:
                    DrawCircle(from, 3 + (1 - life) * 5, _zDark with { A = life * 0.8f });
                    break;
                case CombatEventKind.Noise:
                    // Small local ripple only. Sound radius belongs to simulation.
                    DrawArc(from, 5 + (1 - life) * 10, 0, Mathf.Tau, 20,
                        _flash with { A = life * 0.55f }, 1.5f, true);
                    break;
                case CombatEventKind.AcidLaunch:
                    DrawCircle(from + Vector2.Up * 13, 4 * life, _acidGlow with { A = life });
                    break;
                case CombatEventKind.AcidImpact:
                    DrawAcidImpact(to, life);
                    break;
                case CombatEventKind.Sweep:
                    if (effect.Weapon is { } sweep)
                        DrawSweep(projection, e.From, e.To, sweep.Radius, sweep.ArcDegrees, life,
                            (UnitType)e.Amount == UnitType.Giant ? _giantMark : _behemothMark);
                    break;
            }
        }
    }

    private void DrawAcidFlights(MapProjection projection, Rect2 visible, float fraction)
    {
        var shots = _world.AcidShots;
        if (shots.Count == 0) return;
        float radius = _world.Rules.For(UnitType.Spitter).Weapon.Radius;
        for (int i = 0; i < shots.Count; i++)
        {
            var shot = shots[i];
            float progress = 1 - (shot.ImpactTick - _world.Tick - fraction) / UnitWorld.AcidFlightTicks;
            var origin = projection.ToWorld(shot.From) + Vector2.Up * 13;
            var landing = projection.ToWorld(shot.To);
            if (visible.HasPoint(landing))
                DrawProjectedRadius(projection, shot.To, radius, _acid with { A = 0.13f }, _acid);
            Vector2 Arc(float t) => origin.Lerp(landing, t) + Vector2.Up * (152 * t * (1 - t));
            var point = Arc(progress);
            if (!visible.HasPoint(point)) continue;
            var previous = point;
            for (int j = 1; j <= 5; j++)
            {
                float t = Mathf.Max(0, progress - j * 0.055f);
                var tail = Arc(t);
                DrawLine(previous, tail, _acid with { A = 1 - j * 0.17f }, 5 - 0.7f * j, true);
                if (t == 0) break;
                previous = tail;
            }
            DrawCircle(point, 5, _acidDark);
            DrawCircle(point, 3.3f, _acidGlow);
        }
    }

    private void DrawProjectedRadius(MapProjection projection, Vector2 center, float radius, Color fill, Color edge)
    {
        const int segments = 24;
        for (int i = 0; i < segments; i++)
        {
            float angle = Mathf.Tau * i / segments;
            Vector2 point = projection.ToWorld(center + Vector2.FromAngle(angle) * radius);
            _acidRadiusPolygon[i] = point;
            _acidRadiusOutline[i] = point;
        }
        _acidRadiusOutline[segments] = _acidRadiusOutline[0];
        DrawColoredPolygon(_acidRadiusPolygon, fill);
        DrawPolyline(_acidRadiusOutline, edge, 1.5f, true);
    }

    private void DrawAcidImpact(Vector2 center, float life)
    {
        float radius = 20 + (1 - life) * 24;
        DrawCircle(center, radius, new Color(_acid.R, _acid.G, _acid.B, life * 0.22f));
        DrawArc(center, radius, 0, Mathf.Tau, 24, _acidGlow with { A = life }, 3 * life, true);
        for (int i = 0; i < 6; i++)
        {
            Vector2 direction = Vector2.Right.Rotated(i * Mathf.Tau / 6);
            DrawCircle(center + direction * radius * 0.72f, 3 * life, _acid with { A = life });
        }
    }

    private void DrawAttackArc(MapProjection projection, Vector2 from, Vector2 to,
        float radius, float arcDegrees, float life, Color color, Vector2 origin)
    {
        Vector2 direction = to - from;
        float angle = direction.Angle();
        float halfArc = Mathf.DegToRad(arcDegrees * 0.5f);
        var left = projection.ToWorld(from + Vector2.FromAngle(angle - halfArc) * radius) + Vector2.Up * 12;
        var right = projection.ToWorld(from + Vector2.FromAngle(angle + halfArc) * radius) + Vector2.Up * 12;
        DrawLine(origin, left, color with { A = life * 0.75f }, 2, true);
        DrawLine(origin, right, color with { A = life * 0.75f }, 2, true);
        const int segments = 16;
        Vector2 previous = left;
        for (int i = 1; i <= segments; i++)
        {
            float currentAngle = angle - halfArc + 2 * halfArc * i / segments;
            Vector2 current = projection.ToWorld(from + Vector2.FromAngle(currentAngle) * radius) + Vector2.Up * 12;
            DrawLine(previous, current, color with { A = life * 0.6f }, 2, true);
            previous = current;
        }
        DrawLine(origin, projection.ToWorld(to) + Vector2.Up * 9, color with { A = life * 0.35f }, 3, true);
    }

    private void DrawAttackCircle(MapProjection projection, Vector2 center, float radius, float life, Color color)
    {
        const int segments = 24;
        Vector2 previous = projection.ToWorld(center + Vector2.Right * radius) + Vector2.Up * 9;
        for (int i = 1; i <= segments; i++)
        {
            float angle = Mathf.Tau * i / segments;
            Vector2 current = projection.ToWorld(center + Vector2.FromAngle(angle) * radius) + Vector2.Up * 9;
            DrawLine(previous, current, color with { A = life }, 2, true);
            previous = current;
        }
    }

    private void DrawSweep(MapProjection projection, Vector2 from, Vector2 to,
        float radius, float arcDegrees, float life, Color color)
    {
        Vector2 origin = projection.ToWorld(from) + Vector2.Up * 10;
        Vector2 direction = to - from;
        float angle = direction.Angle();
        float halfArc = Mathf.DegToRad(arcDegrees * 0.5f);
        const int segments = 18;
        _sweepPolygon[0] = origin;
        for (int i = 0; i <= segments; i++)
        {
            float edgeAngle = angle - halfArc + 2 * halfArc * i / segments;
            _sweepPolygon[i + 1] = projection.ToWorld(from + Vector2.FromAngle(edgeAngle) * radius) + Vector2.Up * 10;
        }
        var fill = new Color(color.R, color.G, color.B, life * 0.2f);
        DrawColoredPolygon(_sweepPolygon, fill);
        DrawAttackArc(projection, from, to, radius, arcDegrees, life, color, origin);
        Vector2 impact = projection.ToWorld(to) + Vector2.Up * 8;
        DrawArc(impact, 7 + (1 - life) * 11, -Mathf.Pi * 0.7f, Mathf.Pi * 0.7f,
            16, color with { A = life }, 3 * life, true);
        DrawCircle(impact, 2.5f * life, _flash with { A = life });
    }

    // Show one remaining sequence for a selection, separate from the navigable path.
    private Color OrderColor(UnitOrderKind? kind) => kind switch
    {
        UnitOrderKind.ForceMove => _highlight,
        UnitOrderKind.AttackMove => new Color("ffad55"),
        _ => _selected
    };

    private void DrawItinerary(Unit unit, MapProjection projection)
    {
        int number = 0;
        Vector2 previous = default;
        float scale = 1 / _camera.Zoom.X;
        foreach (var order in unit.Orders)
        {
            var point = projection.ToWorld(order.Target);
            var color = OrderColor(order.Kind);
            if (number > 0 && point.DistanceTo(previous) > 24 * scale)
            {
                var inset = previous.DirectionTo(point) * 12 * scale;
                DrawDashedLine(previous + inset, point - inset, color, 1.5f * scale, 6 * scale);
            }
            previous = point;
            number++;
            DrawSetTransform(point, 0, Vector2.One * scale);
            DrawCircle(Vector2.Zero, 11, _outline);
            DrawArc(Vector2.Zero, 10, 0, Mathf.Tau, 24, color, 1.5f, true);
            DrawString(ThemeDB.FallbackFont, new Vector2(-12, 5), number.ToString(),
                HorizontalAlignment.Center, 24, 13, color);
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }
    }
}
