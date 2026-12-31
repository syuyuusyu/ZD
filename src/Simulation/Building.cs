using Godot;

public enum BuildingKind
{
    Headquarters, Wall, Tower, Tent, Hunter, Sawmill, Quarry, Farm, Mill, Barracks, Workshop, Relay, Fisher,
    Warehouse, Market, StoneWorkshop, Bank, Cottage, StoneHouse, PowerPlant, Foundry, AdvancedMill,
    AdvancedFarm, AdvancedQuarry, OilPlatform, EngineeringCenter,
    WoodWatchtower, StoneWatchtower, WoodGate, StoneGate, StoneWall,
    CrystalPalace, ImmortalsAcademy, VictoryMemorial, SolarAirship, AtlasConverter,
    LookoutTower, RadarTower, WoodenTrap, IronTrap
}

public enum GateDirection : byte { AlongX, DiagonalDown, AlongY, DiagonalUp }

public sealed record BuildingDefinition(BuildingKind Kind, int Size, int MaxHealth, int Cost, int BuildTicks,
    WeaponDefinition Weapon = null, int Attraction = 0)
{
    public GateDirection Direction { get; init; }
    public bool IsWall => Kind is BuildingKind.Wall or BuildingKind.StoneWall;
    public bool IsGate => Kind is BuildingKind.WoodGate or BuildingKind.StoneGate;
    public bool IsWatchtower => Kind is BuildingKind.WoodWatchtower or BuildingKind.StoneWatchtower;
    public bool SupportsRally => Kind is BuildingKind.Barracks or BuildingKind.EngineeringCenter;
    public bool IsTrap => Kind is BuildingKind.WoodenTrap or BuildingKind.IronTrap;
    public const int TrapInterval = UnitWorld.TicksPerSecond / 2;
    public int TrapDamage => Kind switch { BuildingKind.WoodenTrap => 8, BuildingKind.IronTrap => 16, _ => 0 };
    public int TrapSlowPercent => Kind switch { BuildingKind.WoodenTrap => 30, BuildingKind.IronTrap => 50, _ => 0 };
    public bool AllowsFriendlyPassage => IsTrap || IsGate || IsWatchtower || Kind is BuildingKind.Relay or BuildingKind.Tower;
    public Vector2I GateAxis => Direction switch
    {
        GateDirection.AlongX => Vector2I.Right,
        GateDirection.DiagonalDown => Vector2I.One,
        GateDirection.AlongY => Vector2I.Down,
        GateDirection.DiagonalUp => new Vector2I(1, -1),
        _ => throw new System.ArgumentOutOfRangeException(nameof(Direction))
    };

    // Gates are anchored at the center. Only the three cells on the axis are occupied.
    public int CellCount => IsGate ? 3 : Size * Size;
    public Vector2I CellAt(Vector2I origin, int index) => IsGate
        ? origin + GateAxis * (index - 1)
        : origin + new Vector2I(index % Size, index / Size);

    public static readonly BuildingDefinition Headquarters = new(BuildingKind.Headquarters, 4, 2000, 120, 160, Attraction: 20);
    public static readonly BuildingDefinition Wall = new(BuildingKind.Wall, 1, 300, 5, 40, Attraction: 10);
    public static readonly BuildingDefinition Tower = new(BuildingKind.Tower, 2, 700, 40, 100, new(8, 36, 12, 16), Attraction: 30);

    public static BuildingDefinition For(BuildingKind kind) => kind switch
    {
        BuildingKind.Headquarters => Headquarters,
        BuildingKind.Wall => Wall,
        BuildingKind.Tower => Tower,
        _ => null
    };
}

public sealed class Building(int id, int ownerId, BuildingDefinition definition, Vector2I origin)
{
    public int Id { get; } = id;
    public int OwnerId { get; } = ownerId;
    public BuildingDefinition Definition { get; internal set; } = definition;
    public Vector2I Origin { get; } = origin;
    public int Health { get; internal set; } = definition.MaxHealth;
    public int RepairAllowedTick { get; internal set; }
    public int ProgressTicks { get; internal set; }
    public bool Clearing { get; internal set; }
    public bool Paused { get; internal set; }
    public bool Complete => ProgressTicks == Definition.BuildTicks;
    public bool HasObserver => Definition.Kind == BuildingKind.Headquarters &&
        ReferenceEquals(Definition, EconomyRules.ObserverHeadquarters);
    public bool Infected { get; internal set; }
    public bool Powered { get; internal set; } = true;
    public Harvest Harvest { get; internal set; }
    public int HarvestTicks { get; internal set; }
    public int UpgradeTicks { get; internal set; } = -1;
    public bool Upgrading => UpgradeTicks >= 0;
    // Trial-only payment history. Changing the toggle must not create refunds.
    internal bool FreeConstruction, FreeUpgrade;
    internal int FreeJobs;
    public int WorkTicks { get; internal set; }
    public Vector2? RallyPoint { get; internal set; }
    internal readonly System.Collections.Generic.List<Product> Jobs = new();
    public Vector2 Center => (Vector2)Origin + Vector2.One * (Definition.Size / 2f);
    internal int NextAttackTick;
    internal bool NoiseOnResume;
}

public enum BuildAction { Place, Pause, Resume, Cancel, Demolish, Repair, RepairAll }
public enum CommandResult
{
    Success, Duplicate, Forbidden, Invalid, Outside, BadTerrain, Occupied, InsufficientPoints, NoExit, WallTooThick,
    InsufficientResources, NoWorkers, NoFood, NoEnergy, Locked, QueueFull, Limit, Infected,
    BuildingMargin, CollectionOverlap, NoYield, NotEnoughAccess, TooManyNeighbors, NoCoverage, NeedsWater, TentTooDeep,
    NeedsWood, NeedsMineral, NeedsGrass, MarketLimit, NeedPopulation, NeedWorkshop, StorageFull,
    BankLimit, NeedBankPopulation, NeedStoneWorkshop, NeedsOil, NeedFoundry, NeedEngineeringCenter, OilShortage, Upgrading, WoodShortage,
    OilMargin, NotVisible, RepairCooldown, Undamaged
}

public readonly record struct BuildCommand(int PlayerId, int Sequence, BuildAction Action,
    BuildingKind Kind = default, Vector2I Origin = default, int BuildingId = 0,
    GateDirection Direction = GateDirection.AlongX) : IWorldCommand;

public readonly record struct RallyCommand(int PlayerId, int Sequence, int BuildingId, Vector2? Target) : IWorldCommand;
