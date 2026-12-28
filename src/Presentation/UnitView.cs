using Godot;
using System.Collections.Generic;

public partial class UnitView : Node2D
{
    internal enum DetailMode { Normal, Placeholder, Animated }
    internal DetailMode Detail { get; set; } = DetailMode.Normal;
    internal bool InterpolateMovement { get; set; } = true;
    internal int VisibleCount { get; private set; }
    internal double DrawMs { get; private set; }

    private readonly Color _outline = new("112f41"), _jacket = new("276398");
    private readonly Color _helmet = new("4ca3eb"), _highlight = new("aadfff");
    private readonly Color _selected = new("d2ff66"), _shadow = new("152c37a0");
    private UnitWorld _world;
    private MapCamera _camera;
    private UnitOrders _orders;
    private Vector2 _target;
    private float _pulse;
    private bool _accepted;
    private UnitOrderKind _targetKind;
    private readonly List<Effect> _effects = new();
    private readonly Color _zSkin = new("a4af70"), _zCoat = new("746749"), _zDark = new("454b35");
    private readonly Color _roamerCoat = new("883e60");
    private readonly Color _flash = new("ffe7a0"), _hurt = new("ff7054");
    private readonly Color _flame = new("ff8b35"), _rocket = new("d2b36b"), _mech = new("85bac1");
    private readonly Color _mutant = new("9ac76a"), _burning = new("ff552b"), _veteran = new("f4d46a");
    private readonly Color _vaultSkin = new("c8c957"), _vaultMark = new("f7e96b");
    private readonly Color _acid = new("b6ec55"), _acidDark = new("385d43"), _acidGlow = new("e0ff83");
    private readonly Color _behemothMark = new("ffd08a"), _giantMark = new("69e0c4");
    private readonly Vector2[] _acidRadiusPolygon = new Vector2[24];
    private readonly Vector2[] _acidRadiusOutline = new Vector2[25];
    private readonly Vector2[] _sweepPolygon = new Vector2[20];
    private DenseZombies _denseZombies;
    public int LocalPlayer { get; set; }
    private ulong _snapshotFrame;

    private sealed class Effect(CombatEvent data, WeaponDefinition weapon, float duration)
    {
        public readonly CombatEvent Data = data;
        public readonly WeaponDefinition Weapon = weapon;
        public readonly float Duration = duration;
        public float Remaining = duration;
    }

    // Called after each simulation step, including when several steps occur in one frame.
    public void CaptureEvents(BuildingView buildings = null)
    {
        _snapshotFrame = Engine.GetPhysicsFrames();
        foreach (var e in _world.Events)
        {
            if (e.Kind == CombatEventKind.Noise && (e.Sequence & 7) != 0) continue;
            float duration = e.Kind switch
            {
                CombatEventKind.Shot => 0.18f,
                CombatEventKind.Damage => 0.28f,
                CombatEventKind.Death => 0.55f,
                CombatEventKind.Noise => 0.45f,
                CombatEventKind.AcidLaunch => 0.22f,
                CombatEventKind.AcidImpact => 0.62f,
                CombatEventKind.Sweep => 0.34f,
                _ => 0
            };
            // Bound presentation work during simultaneous combat.
            WeaponDefinition weapon = e.Kind == CombatEventKind.Shot && _world.Units.TryGetValue(e.SourceId, out var shooter)
                ? shooter.Weapon : null;
            if (e.Kind == CombatEventKind.Shot && weapon == null) buildings?.CaptureTowerShot(e);
            if (e.Kind == CombatEventKind.Sweep)
                weapon = _world.Rules.For((UnitType)e.Amount).Weapon;
            if (duration > 0 && _effects.Count < 512) _effects.Add(new Effect(e, weapon, duration));
        }
    }
    public bool ShowPaths { get; set; }

    public void Setup(UnitWorld world, MapCamera camera, UnitOrders orders)
    {
        _effects.Clear();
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

    public override void _Process(double delta)
    {
        _pulse -= (float)delta;
        for (int i = _effects.Count - 1; i >= 0; i--)
        {
            _effects[i].Remaining -= (float)delta;
            if (_effects[i].Remaining <= 0) _effects.RemoveAt(i);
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
        // Hold the last received position while a network update is late.
        float fraction = !InterpolateMovement || (LocalPlayer == 2 && _snapshotFrame != Engine.GetPhysicsFrames())
            ? 1 : (float)Engine.GetPhysicsInterpolationFraction();
        var viewport = VisibleArea();
        var visible = viewport.Grow(48);
        bool dense = Detail == DetailMode.Normal && _world.Units.Count > 600 && _camera.Zoom.X < 1.1f;
        // Mesh-only frames have no other primitives to give the canvas its world-space bounds.
        RenderingServer.CanvasItemSetCustomRect(GetCanvasItem(), dense, visible);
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

        foreach (var unit in _world.Units.Values)
        {
            bool selected = _orders.Selected.Contains(unit.Id);
            var feet = Feet(unit, projection, fraction);
            if (viewport.HasPoint(feet)) VisibleCount++;
            if (!visible.HasPoint(feet)) continue;
            if (Detail == DetailMode.Placeholder)
            {
                DrawCircle(feet, 4, unit.IsZombie ? _zCoat : SoldierColor(unit));
                continue;
            }
            var velocity = projection.ToWorld(unit.Position - unit.PreviousPosition);
            float facingX = unit.State is ZombieState.Windup or ZombieState.Attack
                ? projection.ToWorld(unit.Approach - unit.Position).X : velocity.X;
            bool vaulting = unit.State == ZombieState.Vaulting;
            if (vaulting)
            {
                Vector2 vaultScreen = projection.ToWorld(unit.VaultDirection).Normalized();
                if (vaultScreen.X != 0) facingX = vaultScreen.X;
            }
            float facing = facingX < 0 ? -1 : 1;
            float scale = unit.Definition.Type switch
            {
                UnitType.Giant => 2.35f,
                UnitType.Behemoth => 1.5f,
                _ => 1
            };
            float stride = velocity.IsZeroApprox() ? 0 : Mathf.Sin((_world.Tick + unit.Id) * 0.9f) * 2;
            if (dense && unit.IsZombie)
            {
                _denseZombies ??= new DenseZombies(_shadow, _zCoat, _roamerCoat, _zSkin, _zDark);
                DrawMesh(_denseZombies.Get(unit.Definition.Type, unit.Assailant, Mathf.RoundToInt(stride) + 2, facing < 0,
                    unit.State == ZombieState.Windup, vaulting), null,
                    new Transform2D(new Vector2(facing * scale, 0), Vector2.Down * scale, feet));
                if (unit.Burning) DrawCircle(feet + Vector2.Up * (16 * scale), 3 * scale, _flame);
                continue;
            }
            DrawSetTransform(feet, 0, new Vector2(1, 0.52f) * scale);
            DrawCircle(new Vector2(1, 0), unit.IsZombie ? 8 : 9, _shadow);
            if (selected)
                DrawArc(Vector2.Zero, 10, 0, Mathf.Tau, 24, _selected, 2.5f, true);

            if (vaulting) feet.Y -= VaultLift(unit, _world.Tick);
            DrawSetTransform(feet, 0, new Vector2(facing, vaulting ? 1.12f : 1) * scale);
            if (unit.IsZombie) DrawZombie(unit, stride);
            else DrawSoldier(stride, unit.Holding, unit);
            if (unit.Burning)
            {
                DrawLine(new Vector2(-5, -13), new Vector2(-7, -19), _burning, 2);
                DrawLine(new Vector2(2, -16), new Vector2(4, -22), _flame, 2);
                DrawCircle(new Vector2(5, -17), 1.5f, _veteran);
            }
            if (!unit.IsZombie && unit.Veteran)
            {
                DrawCircle(new Vector2(-7, -21), 2.2f, _veteran);
                DrawLine(new Vector2(-7, -21), new Vector2(-4, -21), _outline, 1);
            }
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
            if ((!dense && unit.Health < unit.Definition.MaxHealth) || selected)
            {
                float ratio = Mathf.Clamp((float)unit.Health / unit.Definition.MaxHealth, 0, 1);
                var bar = feet - new Vector2(10, 25) * scale;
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

    private Color JacketColor(Unit unit) => LocalPlayer == 0 || unit.OwnerId == LocalPlayer
        ? _jacket : new Color("a5523c");

    private void DrawSoldier(float stride, bool holding, Unit unit)
    {
        var jacket = JacketColor(unit);
        var helmet = SoldierColor(unit);
        bool ranger = unit.Definition.Type == UnitType.Ranger;
        bool sniper = unit.Definition.Type == UnitType.Sniper;
        bool flamer = unit.Definition.Type == UnitType.Flamer;
        bool rocket = unit.Definition.Type == UnitType.RocketTrooper;
        bool mech = unit.Definition.Type == UnitType.Mech;
        bool mutant = unit.Definition.Type == UnitType.Mutant;
        Color accent = sniper ? new Color("b9d481") : ranger ? new Color("d2b36b") : _highlight;
        if (flamer) accent = _flame;
        else if (rocket) accent = _rocket;
        else if (mech) accent = _mech;
        else if (mutant) accent = _mutant;
        if (mutant)
        {
            DrawLine(new Vector2(-3, -8), new Vector2(-5 + stride, 0), _outline, 5);
            DrawLine(new Vector2(3, -8), new Vector2(4 - stride, 0), _outline, 5);
            DrawCircle(new Vector2(0, -8), 8, _outline);
            DrawCircle(new Vector2(0, -8), 6.5f, jacket);
            DrawLine(new Vector2(-3, -10), new Vector2(-8, -14), _mutant, 3);
            DrawLine(new Vector2(3, -10), new Vector2(8, -15), _mutant, 3);
            DrawLine(new Vector2(-8, -14), new Vector2(-10, -17), _outline, 2);
            DrawLine(new Vector2(8, -15), new Vector2(10, -18), _outline, 2);
            DrawCircle(new Vector2(1, -14), 6, _outline);
            DrawCircle(new Vector2(1, -14), 4.5f, _mutant);
            DrawLine(new Vector2(3, -15), new Vector2(6, -14), _burning, 2);
            return;
        }
        DrawLine(new Vector2(-2, -6), new Vector2(-3 + stride, 0), _outline, 4);
        DrawLine(new Vector2(2, -6), new Vector2(3 - stride, 0), _outline, 4);
        DrawCircle(new Vector2(0, -7), mech ? 8 : 6, _outline);
        DrawCircle(new Vector2(0, -7), mech ? 6.5f : 4.5f, mech ? _mech : jacket);
        DrawRect(new Rect2(-5, -10, 3, 6), _outline);
        DrawRect(new Rect2(-4, -9, 2, 4), accent);
        if (flamer)
        {
            // A square fuel pack and forward nozzle distinguish the short-range specialist.
            DrawRect(new Rect2(-10, -17, 7, 11), _outline);
            DrawRect(new Rect2(-9, -16, 5, 8), _flame);
            DrawLine(new Vector2(1, -8), new Vector2(11, -10), _outline, 4);
            DrawLine(new Vector2(8, -10), new Vector2(14, -10), _flame, 3);
        }
        else if (rocket)
        {
            DrawLine(new Vector2(-2, -9), new Vector2(12, -16), _outline, 6);
            DrawLine(new Vector2(-1, -9), new Vector2(11, -15), _rocket, 3);
            DrawLine(new Vector2(8, -17), new Vector2(13, -14), _outline, 2);
        }
        else if (mech)
        {
            DrawRect(new Rect2(-8, -14, 16, 11), _outline);
            DrawRect(new Rect2(-6, -13, 12, 8), jacket);
            DrawRect(new Rect2(-10, -16, 5, 6), _outline);
            DrawRect(new Rect2(5, -16, 5, 6), _outline);
            DrawRect(new Rect2(7, -12, 5, 3), _flash);
        }
        else if (ranger)
        {
            // The gold bow stays readable beside the team's blue or orange jacket.
            DrawArc(new Vector2(4, -8), 8, -1.1f, 1.1f, 8, accent, 2);
            DrawLine(new Vector2(8, -15), new Vector2(8, -1), _outline, 1);
        }
        else
        {
            float length = sniper ? 18 : 13;
            DrawLine(new Vector2(0, -6), new Vector2(length, holding ? -12 : -10), _outline, sniper ? 4 : 3);
            if (sniper) DrawRect(new Rect2(9, -13, 6, 2), accent);
        }
        DrawCircle(new Vector2(0, -13), mech ? 7.5f : 7, _outline);
        DrawCircle(new Vector2(0, -14), mech ? 6.2f : 5.5f, mech ? _mech : helmet);
        if (ranger) DrawArc(new Vector2(0, -14), 5, 2.6f, 5.6f, 10, accent, 3);
        else if (sniper) DrawLine(new Vector2(-6, -15), new Vector2(7, -15), accent, 3);
        else DrawLine(new Vector2(-3, -16), new Vector2(1, -17), _highlight, 2);
        DrawRect(new Rect2(1, -12, 5, 3), _outline);
    }

    private void DrawZombie(Unit unit, float stride)
    {
        var type = unit.Definition.Type;
        bool chubby = type == UnitType.Chubby;
        bool executive = type == UnitType.Executive;
        bool vaulter = type == UnitType.Vaulter;
        bool spitter = type == UnitType.Spitter;
        bool behemoth = type == UnitType.Behemoth;
        bool giant = type == UnitType.Giant;
        bool vaulting = vaulter && unit.State == ZombieState.Vaulting;
        bool windup = unit.State == ZombieState.Windup;
        float lean = (unit.Id % 3 - 1) * 1.5f;
        float bodyY = giant ? -10 : behemoth ? -7 : -8;
        float legWidth = behemoth ? 6 : giant ? 4.5f : chubby ? 5 : 4;
        float legY = chubby ? -7 : bodyY + 2;
        DrawLine(new Vector2(-2, legY), new Vector2(-4 + stride, 0), _zDark, legWidth);
        DrawLine(new Vector2(2, legY), new Vector2(4 - stride, 0), _zDark, legWidth);
        DrawCircle(new Vector2(lean, bodyY), behemoth ? 8 : giant ? 6.8f : 6, _outline);
        var zombieCoat = DenseZombies.Coat(type, unit.Assailant ? _zCoat : _roamerCoat);
        DrawCircle(new Vector2(lean, bodyY), behemoth ? 7.2f : giant ? 6 : chubby ? 6.5f : 4.8f, zombieCoat);
        if (executive)
        {
            DrawLine(new Vector2(lean - 2, -11), new Vector2(lean + 1, -5), new Color("e4d29a"), 1.4f);
            DrawCircle(new Vector2(lean + 2, -8), 1.2f, new Color("303b36"));
        }
        var armEnd = vaulting ? new Vector2(12, -19) : windup ? new Vector2(8, -18) : new Vector2(10, -7 + stride * 0.4f);
        DrawLine(new Vector2(1, -9), armEnd, _zDark, 4);
        DrawCircle(armEnd, 2.5f, _zSkin);
        float headY = giant ? -19 : -14;
        DrawCircle(new Vector2(2 + lean, headY), behemoth ? 6.8f : giant ? 6.2f : chubby ? 7 : 6, _outline);
        DrawCircle(new Vector2(2 + lean, headY), behemoth ? 5.6f : giant ? 5 : chubby ? 5.8f : 4.8f, _zSkin);
        if (behemoth)
        {
            DrawLine(new Vector2(-6, -13), new Vector2(6, -13), _behemothMark, 2.5f);
            DrawLine(new Vector2(5, -9), new Vector2(11, -12), _outline, 3);
        }
        if (giant)
        {
            DrawLine(new Vector2(-3, -13), new Vector2(4, -17), _giantMark, 2.5f);
            DrawCircle(new Vector2(5 + lean, -20), 1.6f, _giantMark);
        }
        if (vaulter)
        {
            DrawLine(new Vector2(-4, -10), new Vector2(3, -16), _vaultMark, 2.5f);
            DrawLine(new Vector2(3, -16), new Vector2(6, -12), _outline, 1.5f);
            DrawCircle(new Vector2(5, -14), 1.2f, _vaultSkin);
        }
        if (spitter)
        {
            DrawCircle(new Vector2(-5, -10), 3.5f, _acidDark);
            DrawCircle(new Vector2(-5, -10), 2.2f, _acid);
            DrawCircle(new Vector2(4, -16), 1.4f, _acidGlow);
            DrawLine(new Vector2(3, -12), new Vector2(7, -11), _acid, 2);
        }
        DrawLine(new Vector2(3 + lean, headY - 1), new Vector2(6 + lean, headY), _zDark, 2);
        DrawLine(new Vector2(-2, -10), new Vector2(1, -6), _hurt, 1.5f);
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
            float life = Mathf.Clamp(effect.Remaining / effect.Duration, 0, 1);
            switch (e.Kind)
            {
                case CombatEventKind.Shot:
                    var weapon = effect.Weapon;
                    var shotFrom = from + Vector2.Up * 12;
                    var shotTo = to + Vector2.Up * 9;
                    if (weapon?.Shape == AttackShape.Cone)
                    {
                        DrawAttackArc(projection, e.From, e.To, weapon.Radius, weapon.ArcDegrees, life, _flame);
                    }
                    else if (weapon?.Shape == AttackShape.Circle)
                    {
                        DrawAttackCircle(projection, e.To, weapon.Radius, life, _rocket);
                        DrawCircle(shotTo, 3 * life, _flash with { A = life });
                    }
                    else
                    {
                        var color = weapon?.DamageType == DamageType.Fire ? _flame : _flash;
                        DrawLine(shotFrom, shotTo, color with { A = life }, weapon?.DamageType == DamageType.Fire ? 3 : 2, true);
                        DrawCircle(shotFrom, 3 * life, color with { A = life });
                    }
                    break;
                case CombatEventKind.Damage:
                    DrawArc(to + Vector2.Up * 9, 5 + (1 - life) * 8, 0, Mathf.Tau, 16,
                        _hurt with { A = life }, 2, true);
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
        float radius, float arcDegrees, float life, Color color)
    {
        Vector2 origin = projection.ToWorld(from) + Vector2.Up * 12;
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
        DrawAttackArc(projection, from, to, radius, arcDegrees, life, color);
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
