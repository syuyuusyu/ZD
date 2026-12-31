using Godot;
using System.Collections.Generic;

public partial class UnitView : Node2D
{
    internal enum DetailMode { Normal, Placeholder, Animated }
    internal DetailMode Detail { get; set; } = DetailMode.Normal;
    internal bool InterpolateMovement { get; set; } = true;
    internal bool ShowAllHealth { get; set; }
    internal TerrainLayer TerrainLayer { get; set; }
    internal int VisibleCount { get; private set; }
    internal double DrawMs { get; private set; }

    private readonly Color _outline = new("112f41");
    private readonly Color _helmet = new("4ca3eb"), _highlight = new("aadfff");
    private readonly Color _selected = new("d2ff66");
    private readonly Color _ambientShadow = new(1, 1, 1, 0.76f), _footShadow = new(0, 0, 0, 0.72f);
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
    private Node2D _orderMarker;
    private bool _accepted;
    private UnitOrderKind _targetKind;
    private readonly List<Effect> _effects = new();
    private readonly Color _zCoat = new("746749"), _zDark = new("454b35");
    private readonly Color _flash = new("ffe7a0"), _hurt = new("ff7054");
    private readonly Color _flame = new("ff8b35"), _rocket = new("d2b36b");
    private readonly Color _burning = new("ff552b"), _veteran = new("f4d46a");
    private readonly Color _acid = new("b6ec55"), _acidDark = new("385d43"), _acidGlow = new("e0ff83");
    private readonly Color _behemothMark = new("ffc385"), _giantMark = new("ff9666");
    private readonly Vector2[] _acidRadiusPolygon = new Vector2[24];
    private readonly Vector2[] _acidRadiusOutline = new Vector2[25];
    private readonly Texture2D _atlas = GD.Load<Texture2D>("res://assets/units/combat-eight.png");
    private readonly Texture2D _motion = GD.Load<Texture2D>("res://assets/units/combat-motion.png");
    private readonly Texture2D _stride = GD.Load<Texture2D>("res://assets/units/combat-stride.png");
    private readonly List<(Unit Unit, Vector2 Feet)> _actors = new();
    private readonly Dictionary<int, Pose> _poses = new();
    internal UnitType KnownType(int id) => _poses.TryGetValue(id, out var pose) ? pose.Type : default;
    internal int KnownOwner(int id) => _poses.TryGetValue(id, out var pose) ? pose.OwnerId : 0;
    private int _lastObservedId;
    private struct Pose
    {
        public UnitType Type;
        public int OwnerId;
        public Vector2 Direction;
        public UnitArt.Facing Facing;
        public UnitArt.Gait Gait;
        public int FireTick, HurtTick;
        public Vector2 Impact;
        public bool Punch, FastFire;
    }

    public int LocalPlayer { get; set; }
    private ulong _snapshotFrame;
    private ulong _guestStepTime;

    private readonly record struct Effect(CombatEvent Data, WeaponDefinition Weapon, float Duration,
        UnitType Shooter, float Height, int TowerSlot, bool Ballista);

    // Called after each simulation step, including when several steps occur in one frame.
    public void CaptureEvents(BuildingView buildings = null, BattleAudio audio = null)
    {
        _snapshotFrame = Engine.GetPhysicsFrames();
        if (LocalPlayer == 2) _guestStepTime = Time.GetTicksUsec();
        // Accumulate even when fast-forward or catch-up skips a draw. Only
        // track actors in the previous view, using the current snapshot.
        if (audio?.Muted == true) audio = null;
        audio?.BeginSteps(_camera);
        foreach (var (actor, _) in _actors)
        {
            if (!_world.Units.TryGetValue(actor.Id, out var unit) || !_poses.TryGetValue(actor.Id, out var pose)) continue;
            if (unit.IsZombie && _world.Fog?.IsVisible((Vector2I)unit.Position) == false) continue;
            if (audio == null) pose.Gait.Sample(unit, _world.Tick, 1);
            else
            {
                int foot = pose.Gait.Advance(unit, _world.Tick);
                if (foot != 0) audio.OfferStep(pose.Type, _camera.Projection.ToWorld(unit.Position), foot);
            }
            _poses[actor.Id] = pose;
        }
        audio?.PlaySteps(_world.Tick);
        ExpireBodies(_infectedBodies, InfectedBodyTicks);
        ExpireBodies(_guardBodies, GuardBodyTicks);
        int kept = 0;
        for (int i = 0; i < _effects.Count; i++)
        {
            var effect = _effects[i];
            if (_world.Tick - effect.Data.Tick >= effect.Duration * UnitWorld.TicksPerSecond) continue;
            if (kept != i) _effects[kept] = effect;
            kept++;
        }
        _effects.RemoveRange(kept, _effects.Count - kept);
        foreach (var e in _world.Events)
        {
            if (_world.Fog is { } fog && (!fog.IsVisible((Vector2I)e.From) || !fog.IsVisible((Vector2I)e.To)))
            {
                if (e.Kind == CombatEventKind.Death) _poses.Remove(e.TargetId);
                continue;
            }
            if (e.Kind == CombatEventKind.Noise && (e.Sequence & 7) != 0) continue;
            float duration = e.Kind switch
            {
                CombatEventKind.Shot => 0.20f,
                CombatEventKind.Damage => 0.20f,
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
            // Ordinary infected emit only Damage. Splash and burn ticks must not
            // restart a swing or turn the attacker toward a secondary victim.
            int slot = -1;
            if (e.Kind is CombatEventKind.Shot or CombatEventKind.Sweep or CombatEventKind.AcidLaunch or CombatEventKind.Damage &&
                _world.Units.TryGetValue(e.SourceId, out var source) &&
                (e.Kind != CombatEventKind.Damage || source.IsZombie && source.Weapon.Shape == AttackShape.Single))
            {
                weapon = source.Weapon;
                shooter = source.Definition.Type;
                if (source.Garrisoned) slot = _world.GarrisonSlot(source);
                _poses.TryGetValue(e.SourceId, out var pose);
                pose.Type = source.Definition.Type;
                pose.OwnerId = source.OwnerId;
                pose.Direction = e.To - e.From;
                pose.FastFire = weapon.AttackTicks - weapon.WindupTicks < 6 || weapon.AttackTicks < 8;
                pose.FireTick = e.Tick;
                pose.Punch = source.MeleeMode;
                _poses[e.SourceId] = pose;
            }
            else if (e.Kind == CombatEventKind.Shot)
                buildings?.CaptureTowerShot(e);
            else if (e.Kind == CombatEventKind.Sweep)
                weapon = _world.Rules.For((UnitType)e.Amount).Weapon;
            if (e.Kind == CombatEventKind.Damage && _poses.TryGetValue(e.TargetId, out var hurt))
            {
                hurt.HurtTick = e.Tick;
                hurt.Impact = e.To - e.From;
                _poses[e.TargetId] = hurt;
            }
            else if (e.Kind == CombatEventKind.Death && _poses.Remove(e.TargetId, out var fallen))
            {
                Fall(e, fallen);
                continue;
            }
            if (duration > 0 && _effects.Count < 512)
            {
                float height = _poses.TryGetValue(e.TargetId, out var victim) ? 11 * UnitArt.Scale(victim.Type) : 11;
                bool ballista = e.Kind == CombatEventKind.Shot && weapon == null && _world.Buildings.ContainsKey(e.SourceId);
                _effects.Add(new Effect(e, weapon, duration, shooter, height, slot, ballista));
            }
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
        _infectedBodies.Clear();
        _guardBodies.Clear();
        _poses.Clear();
        // Death events carry a position but no unit type. Retain the skin even
        // for actors that die outside the camera or before the first draw.
        _lastObservedId = 0;
        _poses.EnsureCapacity(world.Units.Count);
        foreach (var unit in world.Units.Values)
        {
            _poses[unit.Id] = new Pose { Type = unit.Definition.Type, OwnerId = unit.OwnerId };
            _lastObservedId = Mathf.Max(_lastObservedId, unit.Id);
        }
        _actors.Clear();
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        _pulse = 0;
        _orderMarker?.QueueRedraw();
        _world = world;
        _guestStepTime = 0;
        _camera = camera;
        _orders = orders;
        world.CommandResolved += OnMove;
    }

    public override void _Ready()
    {
        // An order into the unknown still needs feedback above the fog.
        _orderMarker = new Node2D { ZIndex = 21 };
        AddChild(_orderMarker);
        _orderMarker.Draw += DrawOrderMarker;
    }

    private void DrawOrderMarker()
    {
        if (_pulse <= 0) return;
        var pos = _camera.Projection.ToWorld(_target);
        Color color = !_accepted ? new Color("ff784d") : OrderColor(_targetKind);
        _orderMarker.DrawArc(pos, 9 + _pulse * 26, 0, Mathf.Tau, 32, color, 2.5f, true);
        if (_accepted) _orderMarker.DrawCircle(pos, 4, color);
        else
        {
            _orderMarker.DrawLine(pos - Vector2.One * 6, pos + Vector2.One * 6, color, 3);
            _orderMarker.DrawLine(pos - new Vector2(6, -6), pos + new Vector2(6, -6), color, 3);
        }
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

    internal static Vector2 Feet(Unit unit, MapProjection projection, float fraction)
    {
        return projection.ToWorld(unit.PreviousPosition.Lerp(unit.Position, fraction));
    }

    private static Vector2 DeckOffset(int slot, MapProjection projection) =>
        new((slot % 2 == 0 ? -1 : 1) * (projection.Isometric ? 12 : 10),
            (projection.Isometric ? -60 : -5) + (slot / 2) * 16);

    internal static Vector2 DisplayFeet(UnitWorld world, Unit unit, MapProjection projection, float fraction = 1f)
    {
        if (unit.Garrisoned)
            return projection.ToWorld(unit.Position) + DeckOffset(world.GarrisonSlot(unit), projection);
        if (unit.State == ZombieState.Vaulting)
        {
            // Finish the approach during the first tick. The simulation still checks
            // the real landing slot only when the vault completes.
            float progress = VaultProgress(unit, world.Tick, fraction);
            if (progress <= 0) return Feet(unit, projection, fraction);
            var wall = (Vector2I)unit.Position + unit.VaultDirection;
            var end = (Vector2)world.VaultLandingCell(wall, unit.VaultDirection) + Vector2.One * 0.5f;
            return projection.ToWorld(unit.Position.Lerp(end, progress));
        }
        if (unit.VaultDirection != Vector2I.Zero && unit.PreviousPosition.DistanceSquaredTo(unit.Position) > 1f)
            return projection.ToWorld(unit.Position);
        return Feet(unit, projection, fraction);
    }

    public override void _Process(double delta)
    {
        if (_pulse > 0)
        {
            _pulse -= (float)delta;
            _orderMarker?.QueueRedraw();
        }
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
        float fraction = 1;
        if (InterpolateMovement)
        {
            // LAN steps may arrive between local physics ticks. Interpolate for one
            // host step, then hold the last confirmed position until more data arrives.
            if (LocalPlayer == 2 && _guestStepTime != 0)
                fraction = Mathf.Min(1f, (Time.GetTicksUsec() - _guestStepTime) * (UnitWorld.TicksPerSecond / 1_000_000f));
            else if (_snapshotFrame == Engine.GetPhysicsFrames())
                fraction = (float)Engine.GetPhysicsInterpolationFraction();
        }
        _orders.DisplayFraction = fraction;
        var viewport = VisibleArea();
        var visible = viewport.Grow(80);
        bool dense = Detail == DetailMode.Normal && _world.Units.Count > 600 && _camera.Zoom.X < 1.1f;
        int paths = 0;
        int lockedTargetId = 0;
        Unit itinerary = null;
        foreach (int id in _orders.Selected)
        {
            if (!_world.Units.TryGetValue(id, out var unit) || !unit.Orders.TryPeek(out var current)) continue;
            if (unit.Orders.Count > (itinerary?.Orders.Count ?? 1)) itinerary = unit;
            if (current.Kind == UnitOrderKind.AttackUnit)
            {
                if (lockedTargetId == 0) lockedTargetId = current.TargetUnitId;
                if (unit.TargetId != 0) continue;
            }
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

        float substep = InterpolateMovement ? fraction : 0;
        DrawBodies(_infectedBodies, InfectedBodyTicks, InfectedFadeTicks, projection, visible, substep);
        DrawBodies(_guardBodies, GuardBodyTicks, 8, projection, visible, substep);
        _actors.Clear();
        int lastId = _lastObservedId;
        foreach (var unit in _world.Units.Values)
        {
            if (unit.Id > _lastObservedId)
            {
                _poses.TryAdd(unit.Id, new Pose { Type = unit.Definition.Type, OwnerId = unit.OwnerId });
                lastId = Mathf.Max(lastId, unit.Id);
            }
            if (unit.IsZombie && _world.Fog?.IsVisible((Vector2I)unit.Position) == false) continue;
            var feet = DisplayFeet(_world, unit, projection, fraction);
            if (viewport.HasPoint(feet)) VisibleCount++;
            if (!visible.HasPoint(feet)) continue;
            if (Detail == DetailMode.Placeholder)
            {
                DrawCircle(feet, 4, unit.IsZombie ? _zCoat : SoldierColor(unit));
                continue;
            }
            _actors.Add((unit, feet));
            float scale = UnitArt.Scale(unit.Definition.Type);
            // Keep distant shadows in one texture batch, including the dense horde.
            if (unit.IsZombie)
            {
                var size = new Vector2(26, 10) * scale;
                DrawTextureRect(_shadow, new Rect2(feet - size / 2, size), false, _ambientShadow);
                continue;
            }
            DrawSetTransform(feet, 0, new Vector2(1, 0.52f) * scale);
            DrawTextureRect(_shadow, new Rect2(-10, -10, 20, 20), false);
            if (_orders.Selected.Contains(unit.Id))
                DrawArc(Vector2.Zero, 10, 0, Mathf.Tau, 24, _selected, 2.5f, true);
            else
                DrawArc(Vector2.Zero, 9, 0.4f, 2.74f, 12, SoldierColor(unit), 2, true);
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }
        _lastObservedId = lastId;
        var inspected = _orders.InspectedEnemy;
        if (inspected != null)
        {
            var feet = DisplayFeet(_world, inspected, projection, fraction);
            DrawSetTransform(feet, 0, new Vector2(1, 0.52f) * UnitArt.Scale(inspected.Definition.Type));
            DrawArc(Vector2.Zero, 12, 0, Mathf.Tau, 32, _outline, 5, true);
            DrawArc(Vector2.Zero, 12, 0, Mathf.Tau, 32, _hurt, 3, true);
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }
        if (lockedTargetId != 0 && _world.Units.TryGetValue(lockedTargetId, out var target) && target.IsZombie &&
            _world.Fog?.IsVisible((Vector2I)target.Position) != false)
        {
            var feet = DisplayFeet(_world, target, projection, fraction);
            DrawSetTransform(feet, 0, new Vector2(1, 0.52f) * UnitArt.Scale(target.Definition.Type));
            DrawArc(Vector2.Zero, 16, 0, Mathf.Tau, 32, _outline, 5, true);
            var color = OrderColor(UnitOrderKind.AttackUnit);
            DrawArc(Vector2.Zero, 16, 0, Mathf.Tau, 32, color, 2.5f, true);
            DrawLine(new Vector2(-21, 0), new Vector2(-12, 0), color, 2);
            DrawLine(new Vector2(12, 0), new Vector2(21, 0), color, 2);
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }
        // Stable painter order, with only the on-screen population in the scratch list.
        _actors.Sort(static (a, b) =>
        {
            int order = a.Feet.Y.CompareTo(b.Feet.Y);
            return order != 0 ? order : a.Unit.Id.CompareTo(b.Unit.Id);
        });
        var landmarks = TerrainLayer?.Landmarks;
        int next = 0;
        var surroundings = viewport.Grow(320);
        void DrawLandmarksThrough(float y)
        {
            while (next < landmarks.Count && landmarks[next].Feet.Y <= y)
            {
                var item = landmarks[next++];
                if (surroundings.HasPoint(item.Feet)) item.Draw(this);
            }
        }
        bool omitSoles = dense && _actors.Count > 600;
        foreach (var (unit, feet) in _actors)
        {
            if (landmarks != null) DrawLandmarksThrough(feet.Y);
            DrawActor(unit, feet, projection, fraction, omitSoles);
        }
        if (landmarks != null) DrawLandmarksThrough(float.PositiveInfinity);
        // Keep the fill visible even at the battle map's minimum zoom.
        float barPixel = ShowAllHealth ? Mathf.Max(1f, 0.75f / _camera.Zoom.X) : 1f;
        foreach (var (unit, feet) in _actors)
        {
            bool selected = unit.IsZombie ? unit == inspected : _orders.Selected.Contains(unit.Id);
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
            if (ShowAllHealth || selected || (!dense && unit.Health < unit.Definition.MaxHealth))
            {
                float ratio = Mathf.Clamp((float)unit.Health / unit.Definition.MaxHealth, 0, 1);
                float width = Mathf.Max(20 * scale, 8 * barPixel);
                var bar = feet - new Vector2(width / 2, 32 * scale + 4 * (barPixel - 1));
                if (unit.State == ZombieState.Vaulting) bar.Y -= VaultLift(unit, _world.Tick, fraction);
                DrawRect(new Rect2(bar, new Vector2(width, 4 * barPixel)), _outline);
                DrawRect(new Rect2(bar + Vector2.One * barPixel, new Vector2((width - 2 * barPixel) * ratio, 2 * barPixel)),
                    unit.IsZombie ? _hurt : _selected);
            }
        }
        DrawEffects(projection, visible, substep);
        DrawAcidFlights(projection, visible, substep);
        DrawMs = System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds;
    }

    private Color SoldierColor(Unit unit) => LocalPlayer == 0 || unit.OwnerId == LocalPlayer
        ? _helmet : new Color("f0a45e");

    private void DrawActor(Unit unit, Vector2 feet, MapProjection projection, float fraction, bool omitSoles)
    {
        _poses.TryGetValue(unit.Id, out var pose);
        pose.Type = unit.Definition.Type;
        pose.OwnerId = unit.OwnerId;
        int tick = _world.Tick;
        int frame = UnitArt.Frame(unit, tick, pose.Gait.Sample(unit, tick, fraction));
        // A vaulter can already be winding up again one tick after landing a hit.
        // Let the last swing settle during the first part of that windup.
        if (frame == 7 && pose.FireTick != tick && unit.State == ZombieState.Attack &&
            unit.Weapon.AttackTicks - unit.Weapon.WindupTicks < 3)
        {
            pose.FireTick = unit.NextAttackTick - unit.Weapon.AttackTicks + unit.Weapon.WindupTicks;
            pose.FastFire = true;
            pose.Direction = unit.Approach - unit.Position;
        }
        if (unit.State == ZombieState.Vaulting)
        {
            pose.Direction = unit.VaultDirection;
            feet.Y -= VaultLift(unit, tick, fraction);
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
        float substep = InterpolateMovement ? fraction : 0;
        float pitch = unit.State == ZombieState.Vaulting ? 0 :
            UnitArt.AttackPitch(pose.Type, frame, (tick - pose.FireTick + substep) / (pose.FastFire ? 3f : 6f));
        var lean = pitch == 0 ? Vector2.Zero : screenDirection.Normalized() * pitch;
        if (pose.HurtTick > 0 && tick - pose.HurtTick < 5)
        {
            float age = tick - pose.HurtTick + substep;
            float force = 1 - age / 5;
            tint = HitTint(tint, age);
            // Keep the release pose readable even on a simultaneous hit.
            if (locomotion && age < 2) frame = 8;
            var away = projection.ToWorld(pose.Impact).Normalized();
            lean += away * (force * force * (locomotion ? 0.21f : 0.08f) / UnitArt.Scale(pose.Type));
        }
        DrawPose(feet, unit.Id, pose, frame, tint, !omitSoles && unit.IsZombie && unit.State != ZombieState.Vaulting, lean);
    }

    private void DrawPose(Vector2 feet, int id, Pose pose, int frame, Color tint, bool contact = false,
        Vector2 lean = default)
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
        // Pivot the attack around the planted foot, leaving its contact shadow in place.
        if (lean != Vector2.Zero)
        {
            DrawSetTransform(feet, lean.X, new Vector2(1, 1 - lean.Y * 0.45f));
            origin -= feet;
        }
        DrawTextureRectRegion(texture, new Rect2(origin, new Vector2(width, size)), region, tint);
        if (lean != Vector2.Zero) DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    private static float VaultProgress(Unit unit, int tick, float fraction) =>
        Mathf.Clamp(1f - (unit.VaultEndTick - tick - fraction) / (UnitWorld.VaultTicks - 1), 0f, 1f);

    internal static float VaultLift(Unit unit, int tick, float fraction) =>
        Mathf.Sin(VaultProgress(unit, tick, fraction) * Mathf.Pi) * 36f;

    private void DrawEffects(MapProjection projection, Rect2 visible, float fraction)
    {
        foreach (var effect in _effects)
        {
            var e = effect.Data;
            if (_world.Fog is { } fog && (!fog.IsVisible((Vector2I)e.From) || !fog.IsVisible((Vector2I)e.To))) continue;
            Vector2 from = projection.ToWorld(e.From);
            Vector2 to = projection.ToWorld(e.To);
            if (!visible.HasPoint(from) && !visible.HasPoint(to)) continue;
            float life = 1 - (_world.Tick - e.Tick + fraction) / (effect.Duration * UnitWorld.TicksPerSecond);
            if (life <= 0) continue;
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
                    var shotTo = to + Vector2.Up * effect.Height;
                    if (effect.Ballista)
                    {
                        var head = shotFrom.Lerp(shotTo, Mathf.Min(1, 0.25f + (1 - life) * 1.2f));
                        DrawLine(head - shotFrom.DirectionTo(shotTo) * 14, head, _flash with { A = life }, 2, true);
                    }
                    else if (weapon == null)
                    {
                        DrawLine(shotFrom, shotTo, _flash with { A = life }, 1, true);
                        DrawCircle(shotFrom, 1.5f * life, _flash with { A = life });
                    }
                    else if (weapon.Shape == AttackShape.Cone && effect.Shooter != UnitType.Flamer)
                        DrawSweep(projection, e.From, e.To, weapon.Radius, weapon.ArcDegrees, life, _flash);
                    else
                        DrawRangedAttack(effect, shotFrom, shotTo, life);
                    break;
                case CombatEventKind.Damage:
                    var hit = to + Vector2.Up * effect.Height;
                    if (effect.Weapon != null)
                    {
                        // A short claw trail crosses the contact point, then tapers away.
                        var aim = from.DirectionTo(to);
                        float angle = aim.Angle() + (1 - life) * 1.1f;
                        DrawArc(hit - aim * 10, 10, angle - 1.2f * life, angle + 0.3f, 9,
                            _behemothMark with { A = life }, 2.5f * life, true);
                    }
                    Glow(hit, 6 * life, _hurt with { A = life });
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
            if (_world.Fog is { } fog && (!fog.IsVisible((Vector2I)shot.From) || !fog.IsVisible((Vector2I)shot.To))) continue;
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

    private void DrawSweep(MapProjection projection, Vector2 from, Vector2 to,
        float radius, float arcDegrees, float life, Color color)
    {
        // The leading edge crosses the victim at contact. The trail follows
        // the same projected cone as the strike, with a thin, fading tail.
        float angle = (to - from).Angle();
        float arc = Mathf.DegToRad(arcDegrees);
        float head = angle + arc * (0.5f - 0.45f * life * life);
        float start = Mathf.Max(angle - arc * 0.5f, head - arc * 0.65f * life);
        float reach = Mathf.Min(radius, from.DistanceTo(to) + 0.18f);
        Vector2 Point(float a) => projection.ToWorld(from + Vector2.FromAngle(a) * reach) + Vector2.Up * 10;
        var previous = Point(start);
        for (int i = 1; i <= 10; ++i)
        {
            float t = i * 0.1f;
            var point = Point(Mathf.Lerp(start, head, t));
            DrawLine(previous, point, color with { A = life * t }, 1 + t * life * 3, true);
            previous = point;
        }
        Glow(previous, 5 * life, _flash with { A = life });
    }

    // Show one remaining sequence for a selection, separate from the navigable path.
    private Color OrderColor(UnitOrderKind? kind) => kind switch
    {
        UnitOrderKind.ForceMove => _highlight,
        UnitOrderKind.AttackMove or UnitOrderKind.AttackUnit => new Color("ffad55"),
        UnitOrderKind.Patrol => new Color("b49cff"),
        _ => _selected
    };

    private void DrawItinerary(Unit unit, MapProjection projection)
    {
        int number = 0;
        Vector2 previous = default;
        float scale = 1 / _camera.Zoom.X;
        foreach (var order in unit.Orders)
        {
            var destination = order.Target;
            if (order.Kind == UnitOrderKind.AttackUnit)
            {
                if (!_world.Units.TryGetValue(order.TargetUnitId, out var victim) ||
                    _world.Fog?.IsVisible((Vector2I)victim.Position) == false) continue;
                destination = victim.Position;
            }
            var point = projection.ToWorld(destination);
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
