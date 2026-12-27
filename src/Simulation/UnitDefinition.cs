public enum UnitType : byte
{
    Soldier = 1,
    Runner = 2,
    Ranger = 3,
    Sniper = 4,
    Walker = 5,
    Executive = 6,
    Chubby = 7,
    Flamer = 8,
    RocketTrooper = 9,
    Mech = 10,
    Mutant = 11,
    Vaulter = 12,
    Spitter = 13,
    Behemoth = 14,
    Giant = 15
}

public enum DamageType { Physical, Fire, Poison }
public enum AttackShape { Single, Circle, Cone }

public sealed record WeaponDefinition(float AttackRange, int Damage, int AttackTicks,
    int NoiseRadius = 0, DamageType DamageType = DamageType.Physical, int WindupTicks = 0,
    AttackShape Shape = AttackShape.Single, float Radius = 0, float ArcDegrees = 0, float MinRange = 0,
    bool FriendlyFire = false, bool BlocksOnWalls = false, int DirectDamage = 0, bool Ignites = false);

public readonly record struct DefenseProfile(int Physical = 0, int Fire = 0, int Poison = 0)
{
    public int DamageHundredths(int amount, DamageType type)
    {
        int resistance = type switch
        {
            DamageType.Fire => Fire,
            DamageType.Poison => Poison,
            _ => Physical
        };
        return amount * (100 - resistance);
    }
}

public sealed record UnitDefinition(UnitType Type, bool IsZombie, float MoveSpeed, int MaxHealth,
    float SightRange, WeaponDefinition Weapon, DefenseProfile Defense, int Attraction = 0,
    bool InitialMapOnly = false, WeaponDefinition SecondaryWeapon = null,
    WeaponDefinition VeteranWeapon = null, int VeteranThreshold = 0, int ExperienceReward = 0,
    int Threat = 0, decimal RegenFactor = 0, int HearingMultiplier = 1, float WalkSpeed = 0)
{
    public int Id => (int)Type;
    public bool NeedsWidePath => Type == UnitType.Giant;
    // Standalone scenarios and definition queries use the shipped baseline.
    public static UnitDefinition For(UnitType type) => UnitRules.Default.For(type);
}
