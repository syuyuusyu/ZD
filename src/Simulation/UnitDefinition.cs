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
    Chubby = 7
}

public enum DamageType { Physical, Fire, Poison }

public sealed record WeaponDefinition(float AttackRange, int Damage, int AttackTicks,
    int NoiseRadius = 0, DamageType DamageType = DamageType.Physical);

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
    bool InitialMapOnly = false)
{
    // Base combat attributes from the project's reference table. Shot noise is
    // expressed in tiles and tuned for ZD's map. Cooldowns are fixed simulation ticks.
    private static readonly Dictionary<UnitType, UnitDefinition> Definitions = new UnitDefinition[]
    {
        new(UnitType.Soldier, false, 2.4f, 120, 6, new(5, 16, 10, 16), new(40, 50, 50), Attraction: 40),
        new(UnitType.Runner, true, 1.75f, 45, 6, new(0.6f, 10, 20), new(5, Poison: 100)),
        new(UnitType.Ranger, false, 4, 60, 8, new(6, 10, 20, 6), new(5), Attraction: 40),
        new(UnitType.Sniper, false, 1.8f, 150, 9, new(8, 100, 44, 24), new(5), Attraction: 40),
        new(UnitType.Walker, true, 0.4f, 35, 5, new(0.5f, 6, 20), new(Poison: 100), InitialMapOnly: true),
        new(UnitType.Executive, true, 1.75f, 80, 6, new(0.6f, 12, 16), new(10, Poison: 100)),
        new(UnitType.Chubby, true, 1.75f, 500, 5, new(0.7f, 40, 20), new(15, Poison: 100))
    }.ToDictionary(definition => definition.Type);

    internal static float MaxZombieSightRange { get; } =
        Definitions.Values.Where(definition => definition.IsZombie).Max(definition => definition.SightRange);

    public int Id => (int)Type;
    public static UnitDefinition For(UnitType type) => Definitions.GetValueOrDefault(type);
}
