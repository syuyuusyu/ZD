using System.Collections.Generic;
using System.Linq;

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
    Mutant = 11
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
    int Threat = 0, int RegenPerSecond = 0)
{
    // Base combat attributes from the project's reference table. Shot noise is
    // expressed in tiles and tuned for ZD's map. Cooldowns are fixed simulation ticks.
    private static readonly Dictionary<UnitType, UnitDefinition> Definitions = new UnitDefinition[]
    {
        new(UnitType.Soldier, false, 2.4f, 120, 6, new(5, 16, 10, 16), new(40, 50, 50), Attraction: 40,
            VeteranWeapon: new(5.5f, 26, 8, 16), VeteranThreshold: 80, RegenPerSecond: 5),
        new(UnitType.Ranger, false, 4, 60, 8, new(6, 10, 20, 6), new(5), Attraction: 40,
            VeteranWeapon: new(6.5f, 12, 10, 6), VeteranThreshold: 60),
        new(UnitType.Sniper, false, 1.8f, 150, 9, new(8, 100, 44, 24), new(5), Attraction: 40,
            VeteranWeapon: new(8, 110, 22, 24), VeteranThreshold: 140),
        new(UnitType.Flamer, false, 1.8f, 500, 6,
            new(3.5f, 24, 10, 24, DamageType.Fire, Shape: AttackShape.Cone, Radius: 3.5f, ArcDegrees: 60,
                FriendlyFire: true, BlocksOnWalls: true, Ignites: true),
            new(25, 100, 65), Attraction: 40, RegenPerSecond: 40),
        new(UnitType.RocketTrooper, false, 1.8f, 250, 12,
            new(10, 70, 60, 48, Shape: AttackShape.Circle, Radius: 1.8f, MinRange: 3, DirectDamage: 93),
            new(25), Attraction: 40, SecondaryWeapon: new(1.5f, 20, 20, 16, Shape: AttackShape.Cone,
                Radius: 1, ArcDegrees: 120, BlocksOnWalls: true)),
        new(UnitType.Mech, false, 3, 800, 10, new(9, 36, 4, 32, Shape: AttackShape.Circle, Radius: 1),
            new(40), Attraction: 40),
        new(UnitType.Mutant, false, 6, 2000, 12, new(2, 30, 10, 32, Shape: AttackShape.Cone,
            Radius: 2, ArcDegrees: 120, BlocksOnWalls: true), new(25, 50, 50), Attraction: 40, RegenPerSecond: 10),
        new(UnitType.Walker, true, 0.4f, 35, 5, new(0.5f, 6, 20, WindupTicks: 5), new(Poison: 100),
            InitialMapOnly: true, ExperienceReward: 1, Threat: 1),
        new(UnitType.Runner, true, 1.75f, 45, 6, new(0.6f, 10, 20, WindupTicks: 5), new(5, Poison: 100),
            ExperienceReward: 2, Threat: 2),
        new(UnitType.Executive, true, 1.75f, 80, 6, new(0.6f, 12, 16, WindupTicks: 5), new(10, Poison: 100),
            ExperienceReward: 5, Threat: 3),
        new(UnitType.Chubby, true, 1.75f, 500, 5, new(0.7f, 40, 20, WindupTicks: 5), new(15, Poison: 100),
            ExperienceReward: 10, Threat: 4)
    }.ToDictionary(definition => definition.Type);

    internal static float MaxZombieSightRange { get; } =
        Definitions.Values.Where(definition => definition.IsZombie).Max(definition => definition.SightRange);

    public int Id => (int)Type;
    public static UnitDefinition For(UnitType type) => Definitions.GetValueOrDefault(type);
}
