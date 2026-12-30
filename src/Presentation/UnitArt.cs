using Godot;

// Rows in combat-eight.png. Variants use only the entity ID, never simulation RNG.
internal static class UnitArt
{
    internal const int Cell = 128;
    internal const int Feet = 116;
    internal enum Facing : byte { Right, DownRight, Down, DownLeft, Left, UpLeft, Up, UpRight }

    // The nearest octant changes at tan(22.5 degrees). Keep three degrees of
    // hysteresis when walking, but snap shots to the actual target direction.
    internal static Facing FacingFor(Vector2 screenDirection, Facing previous, bool walking = true)
    {
        if (screenDirection.IsZeroApprox()) return previous;
        float x = Mathf.Abs(screenDirection.X);
        float y = Mathf.Abs(screenDirection.Y);
        bool left = screenDirection.X < 0, up = screenDirection.Y < 0;
        var horizontal = left ? Facing.Left : Facing.Right;
        var vertical = up ? Facing.Up : Facing.Down;
        var diagonal = up ? (left ? Facing.UpLeft : Facing.UpRight) : (left ? Facing.DownLeft : Facing.DownRight);
        float threshold = walking && previous == diagonal ? 0.35412f : 0.41421f;
        if (y < x * (walking && previous == horizontal ? 0.47698f : threshold)) return horizontal;
        if (x < y * (walking && previous == vertical ? 0.47698f : threshold)) return vertical;
        return diagonal;
    }

    internal static bool Mirror(Facing facing) => facing is Facing.Left or Facing.UpLeft or Facing.DownLeft;

    // combat-motion.png has seven extra poses per direction. Its final
    // column holds the rocket trooper's three unarmed poses in each view.
    internal const int MotionStart = 12;
    // Hold full extension over twice the travel of a transition. The original
    // shorter steps now bridge heel contact and knee lift during a run.
    internal const int StrideStart = 22;
    private static readonly int[] Stride = { 22, 22, 2, 12, 3, 13, 23, 23, 4, 14, 5, 15 };
    private static readonly int[] Wander = { 2, 12, 3, 13, 4, 14, 5, 15 };

    // Ground distance in map cells for one complete left/right cycle.
    internal static float CycleLength(UnitType type, bool wandering = false) => wandering ? 0.64f * Scale(type) : type switch
    {
        UnitType.Walker => 0.85f,
        UnitType.Runner or UnitType.Executive or UnitType.Spitter => 1.4f,
        UnitType.Chubby => 1.6f,
        UnitType.Ranger or UnitType.Mech => 2f,
        UnitType.Vaulter => 2.4f,
        UnitType.Giant => 2.5f,
        UnitType.Mutant or UnitType.Behemoth => 2.8f,
        _ => 1.5f
    };

    internal struct Gait
    {
        private bool _started;
        private int _tick;
        private float _phase, _travel;

        // Heel contact is frame 2 or 4. Stride starts two slots before
        // contact, whereas Wander starts with the foot already planted.
        internal int Advance(Unit unit, int tick)
        {
            if (_started && tick == _tick) return 0;
            Sample(unit, tick, 1);
            if (_travel == 0) return 0;
            float left = unit.IsZombie && unit.State == ZombieState.Wander ? 0 : 1f / 6;
            float right = left + 0.5f;
            float end = _phase + _travel;
            if (_phase < left) return end >= left ? 1 : 0;
            if (_phase < right) return end >= right ? 2 : 0;
            return end >= 1 + left ? 1 : 0;
        }

        public float Sample(Unit unit, int tick, float fraction)
        {
            if (!_started || tick != _tick)
            {
                _phase = _started ? Mathf.PosMod(_phase + _travel, 1f) : unit.Id * 7 % 10 * 0.1f;
                _started = true;
                _tick = tick;
                float distance = unit.PreviousPosition.DistanceTo(unit.Position);
                // On landing, the vaulter is already back in its ground state.
                bool landing = unit.VaultDirection != Vector2I.Zero && distance > 1f;
                _travel = unit.State == ZombieState.Vaulting || landing ? 0 :
                    distance / CycleLength(unit.Definition.Type, unit.IsZombie && unit.State == ZombieState.Wander);
            }
            float phase = _phase + _travel * fraction;
            return phase - Mathf.Floor(phase);
        }
    }

    internal static bool IsMoving(int frame) => frame is >= 2 and <= 5 or >= 12 and <= 15 or 22 or 23;

    private static int Group(Facing facing) => facing switch
    {
        Facing.Right or Facing.Left => -1,
        Facing.Down => 0,
        Facing.Up => 1,
        Facing.DownRight or Facing.DownLeft => 2,
        _ => 3
    };

    internal static int Column(int frame, Facing facing)
    {
        if (frame >= StrideStart) return (Group(facing) + 1) * 2 + frame - StrideStart;
        if (frame >= 19) return 35;
        if (frame >= MotionStart) return (Group(facing) + 1) * 7 + frame - MotionStart;
        if (facing is Facing.Left or Facing.Right || frame == 11) return frame;
        int offset = Group(facing) * 5;
        if (frame >= 6) return 32 + offset + frame - 6;
        return 12 + offset + (frame < 2 ? 0 : frame - 1);
    }

    // Only the rocket trooper uses the secondary punch. Store its extra
    // directions in the otherwise unused cells above its original pose.
    internal static int SpriteRow(int skin, int frame, Facing facing) =>
        frame is >= 19 and < StrideStart ? (Group(facing) + 1) * 3 + frame - 19 :
        frame == 11 && facing is not (Facing.Left or Facing.Right) ? Group(facing) : skin;

    internal static int Row(UnitType type, int id) => type switch
    {
        UnitType.Ranger => 0,
        UnitType.Soldier => 1,
        UnitType.Sniper => 2,
        UnitType.Flamer => 3,
        UnitType.RocketTrooper => 4,
        UnitType.Mech => 5,
        UnitType.Walker => 6 + id % 3,
        UnitType.Runner => 9 + id % 3,
        UnitType.Executive => 12 + id % 3,
        UnitType.Chubby => 15 + id % 3,
        UnitType.Vaulter => 18,
        UnitType.Spitter => 19,
        UnitType.Mutant => 20,
        UnitType.Behemoth => 21,
        UnitType.Giant => 22,
        _ => throw new System.ArgumentOutOfRangeException(nameof(type))
    };

    internal static float Scale(UnitType type) => type switch
    {
        UnitType.Giant => 2.35f,
        UnitType.Behemoth or UnitType.Mech => 1.5f,
        UnitType.Chubby or UnitType.Mutant => 1.25f,
        UnitType.Flamer or UnitType.Executive => 1.1f,
        UnitType.Vaulter => 0.87f,
        _ => 1
    };

    // Offsets measured in the five firing poses, relative to the ground anchor.
    // Rows match the first six skins. Columns are right, down, up, down-right, up-right.
    private static readonly Vector2[,] Tips =
    {
        { new(10, -15), new(0, -14), new(-3, -16), new(8, -16), new(7, -20) },
        { new(9, -15), new(0, -14), new(0, -24), new(8, -16), new(8, -24) },
        { new(10, -12), new(0, -14), new(0, -24), new(12, -14), new(10, -24) },
        { new(8, -10), new(0, -11), new(0, -26), new(5, -11), new(9, -24) },
        { new(8, -11), new(0, -12), new(3, -23), new(4, -11), new(5, -22) },
        { new(13, -17), new(10, -20), new(2, -36), new(12, -18), new(12, -33) }
    };

    internal static Vector2 Muzzle(UnitType type, Facing facing)
    {
        if (type == 0) return new Vector2(0, -12);
        int row = Row(type, 0);
        if (row >= Tips.GetLength(0)) return new Vector2(0, -12);
        int column = Group(facing) + 1;
        var tip = Tips[row, column];
        if (Mirror(facing)) tip.X = -tip.X;
        return tip;
    }

    // Age zero always coincides with damage or projectile release.
    internal static int ImpactFrame(int age, bool fast, bool punch)
    {
        int stage = fast ? age : age / 2;
        if (stage == 0) return punch ? 11 : 7;
        return (punch ? 19 : 16) + stage;
    }

    // Signed pitch in radians around the foot anchor. The sprite frames
    // supply the limb motion. A strike follows through, a shot kicks back.
    internal static float AttackPitch(UnitType type, int frame, float recovery)
    {
        if (frame is not (6 or 7 or 11 or >= 16 and <= 21)) return 0;
        bool melee = frame is 11 or >= 19 and <= 21 ||
            type is UnitType.Mutant or UnitType.Walker or UnitType.Runner or UnitType.Executive
                or UnitType.Chubby or UnitType.Vaulter or UnitType.Behemoth or UnitType.Giant;
        if (frame is 16 or 19) return melee ? -0.06f : 0.02f;
        if (frame == 6) return melee ? -0.15f : 0.045f;
        float remaining = Mathf.Clamp(1 - recovery, 0, 1);
        if (melee) return 0.22f * remaining * remaining;
        float recoil = type switch
        {
            UnitType.Ranger or UnitType.Flamer => 0.055f,
            UnitType.Sniper or UnitType.RocketTrooper => 0.16f,
            UnitType.Spitter => 0.13f,
            _ => 0.10f
        };
        return -recoil * remaining * remaining * remaining;
    }

    internal static int Frame(Unit unit, int tick, float phase = 0)
    {
        if (unit.State == ZombieState.Vaulting)
            return unit.VaultEndTick - tick >= UnitWorld.VaultTicks - 1 ? 6 : 7;
        int remaining = unit.NextAttackTick - tick;
        if (unit.State is ZombieState.Windup or ZombieState.Attack)
        {
            var weapon = unit.Weapon;
            int elapsed = weapon.AttackTicks - remaining;
            if (unit.State == ZombieState.Windup)
                return elapsed < weapon.WindupTicks / 2 ? 16 : 6;
            int age = elapsed - weapon.WindupTicks;
            bool fast = weapon.AttackTicks - weapon.WindupTicks < 6;
            if (age >= 0 && age < (fast ? 3 : 6)) return ImpactFrame(age, fast, false);
            if (weapon.WindupTicks == 0 && remaining <= 4) return remaining <= 2 ? 6 : 16;
        }
        if (unit.Position != unit.PreviousPosition)
        {
            var poses = unit.IsZombie && unit.State == ZombieState.Wander ? Wander : Stride;
            return poses[(int)(phase * poses.Length)];
        }
        if (!unit.IsZombie && unit.TargetId != 0 && remaining is > 0 and <= 6)
        {
            int aim = unit.Definition.Type is UnitType.Sniper or UnitType.Ranger or UnitType.RocketTrooper ? 6 : 4;
            if (remaining <= aim) return unit.MeleeMode ? 19 : remaining <= aim / 2 ? 6 : 16;
        }
        return (tick + unit.Id * 7) / 14 & 1;
    }
}
