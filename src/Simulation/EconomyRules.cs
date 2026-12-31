using Godot;
using System.Collections.Generic;
using System.Linq;

public enum Product : byte
{
    Ranger, Soldier, Sniper, Farms, Snipers, Ballista, Markets, Wood, Stone, Iron, StoneWorkshops, Banks,
    Cottages, StoneHouses, PowerPlants, Foundries, AdvancedMills, AdvancedFarms, AdvancedQuarries,
    OilPlatforms, EngineeringCenters, RocketTroopers, Mechs, Mutants, Flamer, RocketTrooper, Mech, Mutant, Oil, Observer,
    CrystalPalace, ImmortalsAcademy, VictoryMemorial, SolarAirship, AtlasConverter, ObserverResearch,
    LookoutTowers, RadarTowers, WoodenTraps, IronTraps
}
public enum ProductionAction : byte { Queue, CancelLast, Disinfect, Buy, Sell, Upgrade, CancelUpgrade }

public readonly record struct ProductionCommand(int PlayerId, int Sequence, int BuildingId,
    ProductionAction Action, Product Product = default) : IWorldCommand;

public readonly record struct Price(int Gold = 0, int Wood = 0, int Stone = 0, int Iron = 0,
    int Workers = 0, int Food = 0, int Energy = 0, int Oil = 0);

public sealed record EconomyBuilding(BuildingDefinition Definition, Price Cost, int GoldChange,
    int Workers, int Food, int Energy, int Population, int Defense, Product? Requires = null);

public sealed record EconomyProduct(BuildingKind Facility, Price Cost, int Ticks, UnitType? Unit, int Upkeep,
    Product? Requires = null, int OilUpkeep = 0, Product? AlsoRequires = null)
{
    public bool PrerequisitesMet(int mask) =>
        (!Requires.HasValue || EconomyRules.IsResearched(mask, Requires.Value)) &&
        (!AlsoRequires.HasValue || EconomyRules.IsResearched(mask, AlsoRequires.Value));
}

public readonly record struct EconomyStatus(int Gold, int Wood, int Stone, int Iron, int Workers, int Food,
    int Energy, int Population, int GoldRate, int WoodRate, int StoneRate, int IronRate, int TechMask, int MineGoldRate,
    int Capacity, int MarketCount, int ActiveMarkets, int MarketFoodSaved,
    int BankCount, int ActiveBanks, int BankGoldBonus, int Oil, int OilRate, int WoodUpkeep, int OilUpkeep)
{
    // Includes capacity already committed to construction, upgrades and queue entries.
    public int WorkersUsed { get; init; }
    public int FoodUsed { get; init; }
    public int EnergyUsed { get; init; }
    public int VictoryGoldBonus { get; init; }
    public int GoldCap => Capacity * EconomyRules.GoldStorageFactor;
    public int MarketPopulationRequired => MarketCount >= EconomyRules.MarketLimit ? 0 :
        (MarketCount + 1) * EconomyRules.PopulationPerMarket;
    public int BankPopulationRequired => BankCount >= EconomyRules.BankLimit ? 0 :
        (BankCount + 1) * EconomyRules.PopulationPerBank;
    public bool Unlocked(Product tech) => EconomyRules.IsResearched(TechMask, tech);
}

// M9 uses the supplied numeric roster. Production is in simulation ticks, independent of rendering.
public static class EconomyRules
{
    // Global tax and upkeep clock. Each extractor keeps its own operating time.
    public const int Period = 30 * UnitWorld.TicksPerSecond;
    public const int HarvestPeriod = 30 * UnitWorld.TicksPerSecond;
    public static bool IsTimedCollector(BuildingKind kind) => kind is BuildingKind.Sawmill or BuildingKind.Quarry
        or BuildingKind.AdvancedQuarry or BuildingKind.OilPlatform or BuildingKind.AtlasConverter;
    public static bool IsWonder(BuildingKind kind) =>
        kind is BuildingKind.CrystalPalace or BuildingKind.ImmortalsAcademy or BuildingKind.VictoryMemorial
            or BuildingKind.SolarAirship or BuildingKind.AtlasConverter;
    public static BuildingKind? WonderFor(Product product) => product switch
    {
        Product.CrystalPalace => BuildingKind.CrystalPalace,
        Product.ImmortalsAcademy => BuildingKind.ImmortalsAcademy,
        Product.VictoryMemorial => BuildingKind.VictoryMemorial,
        Product.SolarAirship => BuildingKind.SolarAirship,
        Product.AtlasConverter => BuildingKind.AtlasConverter,
        _ => null
    };
    public static bool IsWonderProduct(Product product) => WonderFor(product).HasValue;
    public const int VictoryRadius = 24;
    public const int VictoryBonusPercent = 20;
    public const int VictoryOilUpkeep = 10;
    public const int AirshipRadius = 40;
    public const int AtlasOil = 40;
    public static readonly Price AtlasFeedstock = new(Wood: 20, Stone: 20, Iron: 10);
    public static bool IsHousing(BuildingKind kind) => kind is BuildingKind.Tent or BuildingKind.Cottage or BuildingKind.StoneHouse;
    public static int VisionRange(BuildingKind kind) => kind switch
    {
        BuildingKind.LookoutTower => 24,
        BuildingKind.RadarTower => 40,
        _ => 0
    };
    public static BuildingKind? UpgradeTarget(BuildingKind kind) => kind switch
    {
        BuildingKind.Wall => BuildingKind.StoneWall,
        BuildingKind.WoodWatchtower => BuildingKind.StoneWatchtower,
        BuildingKind.LookoutTower => BuildingKind.RadarTower,
        BuildingKind.WoodGate => BuildingKind.StoneGate,
        BuildingKind.Tent => BuildingKind.Cottage,
        BuildingKind.Cottage => BuildingKind.StoneHouse,
        BuildingKind.Mill => BuildingKind.AdvancedMill,
        BuildingKind.Farm => BuildingKind.AdvancedFarm,
        BuildingKind.Quarry => BuildingKind.AdvancedQuarry,
        _ => null
    };
    public const int PowerPlantWood = 10;
    public const int Capacity = 50;
    public const int GoldStorageFactor = 40;
    public const int GoldCap = Capacity * GoldStorageFactor;
    public const int WarehouseMargin = 12;
    public const int WarehouseRadius = 12;
    public const int WarehouseStorage = 50;
    public const int WarehouseSize = 4;
    private const int WarehousesAcross = (TestMap.Size + WarehouseMargin) / (WarehouseSize + WarehouseMargin);
    internal const int MaxStorage = Capacity + WarehouseStorage * WarehousesAcross * WarehousesAcross;
    public const int WarehouseBonusPercent = 20;
    public const int MarketSize = 3;
    public const int MarketMargin = 12;
    public const int MarketRadius = 12;
    public const int MarketLimit = 3;
    public const int PopulationPerMarket = 200;
    public const int TradeSize = 5;
    public const int MarketFoodReductionPercent = 20;
    public const int BankSize = 3;
    public const int BankMargin = 12;
    public const int BankRadius = 12;
    public const int BankLimit = 3;
    public const int PopulationPerBank = 400;
    public const int BankBonusPercent = 30;
    public static int BankGoldPerHome(BuildingKind kind) =>
        IsHousing(kind) ? (Building(kind).GoldChange * BankBonusPercent + 50) / 100 : 0;

    // The first operating market enables trade at base rates. Only additional markets
    // improve the price. A quote is the full gold amount for a five-unit trade.
    public static int MarketPrice(int activeMarkets, Product product, ProductionAction action)
    {
        if (activeMarkets is < 1 or > MarketLimit) return 0;
        int factor = product switch { Product.Wood => 1, Product.Stone => 2, Product.Iron => 4, Product.Oil => 8, _ => 0 };
        int percent = action switch
        {
            ProductionAction.Buy => 100 - 5 * (activeMarkets - 1),
            ProductionAction.Sell => 5 + 2 * (activeMarkets - 1),
            _ => 0
        };
        return TradeSize * 20 * factor * percent / 100;
    }

    public const int QueueLimit = 5;
    internal const int ObserverHealthBonus = 2500;
    internal const int ObserverUnlockFlag = 1 << (int)Product.Observer;
    private static readonly Price ObserverCost = new(7000, 100, 100, 150);
    public static readonly Price Initial = new(100, 20);

    private static EconomyBuilding Site(BuildingKind kind, int size, int health, int seconds, Price price,
        int gold, int defense, int workers = 0, int food = 0, int energy = 0, int people = 0,
        Product? requires = null, WeaponDefinition weapon = null)
    {
        int attraction = kind == BuildingKind.Headquarters ? 20 : kind == BuildingKind.Tower ? 30 : 10;
        return new(new(kind, size, health, price.Gold, seconds * UnitWorld.TicksPerSecond, weapon, attraction),
            price, gold, workers, food, energy, people, defense, requires);
    }

    private static readonly Dictionary<BuildingKind, EconomyBuilding> Sites = new()
    {
        [BuildingKind.Headquarters] = Site(BuildingKind.Headquarters, 4, 5000, 20, new(2000, 50, 50), 200, 0,
            workers: 10, food: 20, energy: 30, people: 10),
        [BuildingKind.Wall] = Site(BuildingKind.Wall, 1, 400, 10, new(10, 3), 0, 0),
        [BuildingKind.StoneWall] = Site(BuildingKind.StoneWall, 1, 800, 15, new(20, Stone: 3), 0, 0),
        [BuildingKind.WoodenTrap] = Site(BuildingKind.WoodenTrap, 1, 120, 5, new(15, 3), 0, 0,
            requires: Product.WoodenTraps),
        [BuildingKind.IronTrap] = Site(BuildingKind.IronTrap, 1, 240, 8, new(30, Iron: 3), 0, 0,
            requires: Product.IronTraps),
        [BuildingKind.WoodWatchtower] = Site(BuildingKind.WoodWatchtower, 1, 600, 15, new(50, 10), 0, 0),
        [BuildingKind.StoneWatchtower] = Site(BuildingKind.StoneWatchtower, 1, 1200, 20, new(100, Stone: 10), 0, 0),
        [BuildingKind.LookoutTower] = Site(BuildingKind.LookoutTower, 1, 300, 30, new(300, 10, Workers: 1), 0, 75,
            requires: Product.LookoutTowers),
        [BuildingKind.RadarTower] = Site(BuildingKind.RadarTower, 1, 500, 50,
            new(800, 10, 10, 10, Workers: 2, Energy: 10), -30, 125, requires: Product.RadarTowers),
        [BuildingKind.WoodGate] = Site(BuildingKind.WoodGate, 1, 600, 15, new(30, 9), 0, 0),
        [BuildingKind.StoneGate] = Site(BuildingKind.StoneGate, 1, 1200, 20, new(60, Stone: 9), 0, 0),
        [BuildingKind.Relay] = Site(BuildingKind.Relay, 1, 140, 20, new(200, 10, Workers: 1), -4, 35),
        [BuildingKind.Tent] = Site(BuildingKind.Tent, 2, 60, 14, new(30, Food: 4, Energy: 1), 8, 15,
            workers: 2, people: 4),
        [BuildingKind.Cottage] = Site(BuildingKind.Cottage, 2, 200, 24,
            new(120, 12, Food: 8, Energy: 3), 18, 50, workers: 4, people: 8, requires: Product.Cottages),
        [BuildingKind.StoneHouse] = Site(BuildingKind.StoneHouse, 2, 500, 32,
            new(300, 5, 10, Food: 16, Energy: 10), 40, 125, workers: 8, people: 16, requires: Product.StoneHouses),
        [BuildingKind.PowerPlant] = Site(BuildingKind.PowerPlant, 3, 800, 40,
            new(800, 50, 30, Workers: 8), -40, 200, energy: 160, requires: Product.PowerPlants),
        [BuildingKind.Foundry] = Site(BuildingKind.Foundry, 4, 1500, 60,
            new(3000, 30, 50, 50, Workers: 40, Energy: 50), -100, 375, requires: Product.Foundries),
        [BuildingKind.AdvancedMill] = Site(BuildingKind.AdvancedMill, 2, 600, 30,
            new(800, Iron: 20, Workers: 6), -30, 150, energy: 60, requires: Product.AdvancedMills),
        [BuildingKind.AdvancedFarm] = Site(BuildingKind.AdvancedFarm, 2, 500, 40,
            new(1200, 30, 20, 20, Energy: 30, Oil: 20), -50, 125, people: 24, requires: Product.AdvancedFarms),
        [BuildingKind.AdvancedQuarry] = Site(BuildingKind.AdvancedQuarry, 2, 600, 30,
            new(1200, 30, Iron: 20, Workers: 6, Energy: 15, Oil: 20), -30, 150, requires: Product.AdvancedQuarries),
        [BuildingKind.OilPlatform] = Site(BuildingKind.OilPlatform, 2, 500, 40,
            new(1200, Stone: 20, Iron: 20, Workers: 10, Energy: 30), -80, 125, requires: Product.OilPlatforms),
        [BuildingKind.EngineeringCenter] = Site(BuildingKind.EngineeringCenter, 3, 1000, 40,
            new(3000, Stone: 40, Iron: 40, Workers: 30, Energy: 50, Oil: 20), -100, 500, requires: Product.EngineeringCenters),
        [BuildingKind.Hunter] = Site(BuildingKind.Hunter, 1, 160, 20, new(80, Energy: 1), -2, 40, people: 2),
        [BuildingKind.Fisher] = Site(BuildingKind.Fisher, 1, 160, 20, new(80, Energy: 1), -2, 40, people: 2),
        [BuildingKind.Sawmill] = Site(BuildingKind.Sawmill, 2, 200, 26, new(300, Workers: 4, Energy: 4), -4, 50),
        [BuildingKind.Quarry] = Site(BuildingKind.Quarry, 2, 200, 26, new(300, 30, Workers: 4, Energy: 4), -6, 50),
        [BuildingKind.Mill] = Site(BuildingKind.Mill, 2, 200, 26, new(300, 20, Workers: 4), -6, 50, energy: 30),
        [BuildingKind.Farm] = Site(BuildingKind.Farm, 2, 300, 30, new(300, 30, Energy: 4), -20, 75, people: 12,
            requires: Product.Farms),
        [BuildingKind.Barracks] = Site(BuildingKind.Barracks, 3, 800, 40, new(450, 20, 20, Workers: 8, Energy: 6), -14, 400),
        [BuildingKind.Workshop] = Site(BuildingKind.Workshop, 3, 800, 60, new(500, 40, Workers: 10, Energy: 10), -16, 200),
        [BuildingKind.StoneWorkshop] = Site(BuildingKind.StoneWorkshop, 4, 1000, 60,
            new(1000, 40, 40, Workers: 20, Energy: 20), -40, 250, requires: Product.StoneWorkshops),
        [BuildingKind.Bank] = Site(BuildingKind.Bank, BankSize, 1000, 40,
            new(1000, 50, 50, Workers: 12, Energy: 20), 0, 250, requires: Product.Banks),
        [BuildingKind.Warehouse] = Site(BuildingKind.Warehouse, WarehouseSize, 1000, 50,
            new(400, 40, 40, Workers: 10, Energy: 8), -30, 250),
        [BuildingKind.Market] = Site(BuildingKind.Market, MarketSize, 500, 40,
            new(400, 30, 40, Workers: 8, Energy: 8), -30, 125, requires: Product.Markets),
        [BuildingKind.Tower] = Site(BuildingKind.Tower, 2, 1000, 30, new(500, 20, Workers: 3, Energy: 3), -15, 500,
            requires: Product.Ballista, weapon: new(9, 150, 20, 16, Shape: AttackShape.Circle, Radius: 0.3f)),
        [BuildingKind.CrystalPalace] = Site(BuildingKind.CrystalPalace, 6, 2000, 90,
            new(6000, 150, 200, 150), -100, 500, food: 800, people: 60, requires: Product.CrystalPalace),
        [BuildingKind.ImmortalsAcademy] = Site(BuildingKind.ImmortalsAcademy, 4, 3000, 90,
            new(7000, 200, 200, 100, Workers: 50, Energy: 50), -120, 1500, requires: Product.ImmortalsAcademy),
        [BuildingKind.VictoryMemorial] = Site(BuildingKind.VictoryMemorial, 4, 10000, 90,
            new(7000, Stone: 100, Iron: 200, Workers: 50, Energy: 50, Oil: 100), 0, 8000, requires: Product.VictoryMemorial),
        [BuildingKind.SolarAirship] = Site(BuildingKind.SolarAirship, 4, 3000, 90,
            new(8000, Stone: 150, Iron: 200, Workers: 60, Oil: 100), -100, 1500, energy: 800, requires: Product.SolarAirship),
        [BuildingKind.AtlasConverter] = Site(BuildingKind.AtlasConverter, 5, 2000, 90,
            new(8000, Stone: 100, Iron: 200, Workers: 50, Energy: 100, Oil: 200), -120, 500, requires: Product.AtlasConverter)
    };

    private const int Second = UnitWorld.TicksPerSecond;
    internal static readonly BuildingDefinition ObserverHeadquarters = Sites[BuildingKind.Headquarters].Definition with
    {
        MaxHealth = Sites[BuildingKind.Headquarters].Definition.MaxHealth + ObserverHealthBonus
    };

    private static EconomyProduct WonderResearch(BuildingKind kind, BuildingKind facility, Product? requires = null) =>
        new(facility, Sites[kind].Cost with { Workers = 0, Energy = 0, Food = 0 }, 150 * Second, null, 0, requires);

    private static readonly Dictionary<Product, EconomyProduct> Products = new()
    {
        [Product.Ranger] = new(BuildingKind.Barracks, new(120, 2, Workers: 1), 18 * Second, UnitType.Ranger, 1),
        [Product.Soldier] = new(BuildingKind.Barracks, new(240, Iron: 2, Workers: 1, Food: 1), 20 * Second, UnitType.Soldier, 3),
        [Product.Sniper] = new(BuildingKind.Barracks, new(300, 2, Iron: 2, Workers: 1, Food: 1), 22 * Second, UnitType.Sniper, 5, Product.Snipers),
        [Product.Farms] = new(BuildingKind.Workshop, new(400), 50 * Second, null, 0),
        [Product.Snipers] = new(BuildingKind.Workshop, new(700), 50 * Second, null, 0),
        [Product.Ballista] = new(BuildingKind.Workshop, new(700), 50 * Second, null, 0),
        [Product.Markets] = new(BuildingKind.Workshop, new(450), 50 * Second, null, 0),
        [Product.StoneWorkshops] = new(BuildingKind.Workshop, new(500), 50 * Second, null, 0),
        [Product.Banks] = new(BuildingKind.StoneWorkshop, new(800), 50 * Second, null, 0, Product.StoneWorkshops),
        [Product.Cottages] = new(BuildingKind.Workshop, new(350), 50 * Second, null, 0),
        [Product.StoneHouses] = new(BuildingKind.StoneWorkshop, new(600), 50 * Second, null, 0, Product.StoneWorkshops),
        [Product.PowerPlants] = new(BuildingKind.StoneWorkshop, new(800), 50 * Second, null, 0, Product.StoneWorkshops),
        [Product.Foundries] = new(BuildingKind.StoneWorkshop, new(1000), 50 * Second, null, 0, Product.StoneWorkshops),
        [Product.AdvancedMills] = new(BuildingKind.Foundry, new(1400), 50 * Second, null, 0, Product.Foundries),
        [Product.AdvancedFarms] = new(BuildingKind.Foundry, new(1500), 50 * Second, null, 0, Product.Foundries),
        [Product.AdvancedQuarries] = new(BuildingKind.Foundry, new(1500), 50 * Second, null, 0, Product.Foundries),
        [Product.OilPlatforms] = new(BuildingKind.Foundry, new(1200), 50 * Second, null, 0, Product.Foundries),
        [Product.EngineeringCenters] = new(BuildingKind.Foundry, new(2000), 50 * Second, null, 0, Product.Foundries),
        [Product.RocketTroopers] = new(BuildingKind.Foundry, new(2000), 50 * Second, null, 0, Product.EngineeringCenters),
        [Product.Mechs] = new(BuildingKind.Foundry, new(6000), 50 * Second, null, 0, Product.EngineeringCenters),
        [Product.Mutants] = new(BuildingKind.Foundry, new(6000), 100 * Second, null, 0, Product.EngineeringCenters),
        [Product.Flamer] = new(BuildingKind.EngineeringCenter, new(600, Workers: 1, Food: 2, Oil: 15),
            24 * Second, UnitType.Flamer, 12, OilUpkeep: 1),
        [Product.RocketTrooper] = new(BuildingKind.EngineeringCenter, new(600, Iron: 10, Workers: 1, Food: 2, Oil: 20),
            26 * Second, UnitType.RocketTrooper, 16, Product.RocketTroopers, 1),
        [Product.Mech] = new(BuildingKind.EngineeringCenter, new(2000, Iron: 40, Workers: 1, Food: 2, Oil: 40),
            30 * Second, UnitType.Mech, 40, Product.Mechs, 2),
        [Product.Mutant] = new(BuildingKind.EngineeringCenter, new(5000, Iron: 20, Workers: 1, Food: 20, Oil: 60),
            30 * Second, UnitType.Mutant, 80, Product.Mutants, 5),
        [Product.Observer] = new(BuildingKind.Headquarters, ObserverCost, 90 * Second, null, 0),
        [Product.ObserverResearch] = new(BuildingKind.Workshop, ObserverCost, 120 * Second, null, 0),
        [Product.CrystalPalace] = WonderResearch(BuildingKind.CrystalPalace, BuildingKind.Workshop),
        [Product.ImmortalsAcademy] = WonderResearch(BuildingKind.ImmortalsAcademy, BuildingKind.StoneWorkshop, Product.StoneWorkshops),
        [Product.VictoryMemorial] = WonderResearch(BuildingKind.VictoryMemorial, BuildingKind.StoneWorkshop, Product.StoneWorkshops),
        [Product.SolarAirship] = WonderResearch(BuildingKind.SolarAirship, BuildingKind.Foundry, Product.Foundries),
        [Product.AtlasConverter] = WonderResearch(BuildingKind.AtlasConverter, BuildingKind.Foundry, Product.Foundries),
        [Product.LookoutTowers] = new(BuildingKind.Workshop, new(300, 10), 50 * Second, null, 0),
        [Product.RadarTowers] = new(BuildingKind.Foundry, new(800, 10, 10, 10), 50 * Second, null, 0,
            Product.Foundries),
        [Product.WoodenTraps] = new(BuildingKind.Workshop, new(300, 10), 50 * Second, null, 0),
        [Product.IronTraps] = new(BuildingKind.Foundry, new(800, Iron: 10), 50 * Second, null, 0,
            Product.WoodenTraps, AlsoRequires: Product.Foundries)
    };

    private static readonly Dictionary<BuildingKind, Product[]> FacilityMenus = Products
        .GroupBy(pair => pair.Value.Facility)
        .ToDictionary(group => group.Key, group => group.Select(pair => pair.Key).ToArray());

    public static System.ReadOnlySpan<Product> ProductsFor(BuildingKind kind) => FacilityMenus.GetValueOrDefault(kind);

    // Use formerly unused training and trade bits while preserving the quicksave format.
    internal static int ResearchFlag(Product product) => product switch
    {
        Product.CrystalPalace => 1 << 0,
        Product.ImmortalsAcademy => 1 << 1,
        Product.VictoryMemorial => 1 << 2,
        Product.SolarAirship => 1 << 7,
        Product.AtlasConverter => 1 << 8,
        Product.ObserverResearch => ObserverUnlockFlag,
        Product.LookoutTowers => 1 << 9,
        Product.RadarTowers => 1 << 28,
        Product.WoodenTraps => 1 << 24,
        Product.IronTraps => 1 << 25,
        _ => product < Product.Observer && Item(product) is { Unit: null } ? 1 << (int)product : 0
    };

    internal static bool IsResearched(int mask, Product product) =>
        (mask & ResearchFlag(product == Product.Observer ? Product.ObserverResearch : product)) != 0;

    internal static bool ValidResearch(int mask)
    {
        int remaining = mask;
        foreach (var (product, item) in Products)
        {
            int bit = ResearchFlag(product);
            if ((mask & bit) == 0) continue;
            if (!item.PrerequisitesMet(mask)) return false;
            remaining &= ~bit;
        }
        return remaining == 0;
    }

    public static EconomyBuilding Building(BuildingKind kind) => Sites.GetValueOrDefault(kind);
    public static int DisinfectionFee(BuildingKind kind) => (Sites[kind].Cost.Gold * 3 + 9) / 10;
    public static EconomyProduct Item(Product product) => Products.GetValueOrDefault(product);
}

public sealed partial class UnitWorld
{
    private readonly Price[] _stock = new Price[3];
    private readonly int[] _tech = new int[3];
    internal int ResearchMask(int playerId) => _tech[playerId];
    public bool EconomyEnabled { get; private set; }

    public BuildingDefinition DefinitionFor(BuildingKind kind, GateDirection direction = default)
    {
        var definition = EconomyEnabled ? EconomyRules.Building(kind)?.Definition : BuildingDefinition.For(kind);
        if (direction == default) return definition;
        return definition?.IsGate == true && direction <= GateDirection.DiagonalUp
            ? definition with { Direction = direction } : null;
    }

    public Terrain TerrainAt(Vector2I cell) => _map[cell];

    public void StartEconomy(bool cooperative = false, HordeDifficulty difficulty = HordeDifficulty.Maximum)
    {
        if (Tick != 0 || BaseId != 0 || _units.Count != 0 || _buildings.Count != 0)
            throw new System.InvalidOperationException("Economy requires a fresh world.");
        if (difficulty is < HordeDifficulty.Trial or > HordeDifficulty.Maximum)
            throw new System.ArgumentOutOfRangeException(nameof(difficulty));
        Difficulty = difficulty;
        _map.AddResourcePatches();
        EconomyEnabled = true;
        _stock[1] = EconomyRules.Initial;
        if (cooperative) _stock[2] = EconomyRules.Initial;
        StartDefense(cooperative);
        RebuildPowerGrid();
        for (int player = 1; player <= (cooperative ? 2 : 1); player++)
        {
            var origin = (Vector2)_buildings[player == 1 ? BaseId : SecondBaseId].Origin;
            for (int i = 0; i < 4; i++) Spawn(player, origin + new Vector2(i + 0.5f, 5.5f), UnitType.Ranger);
            Spawn(player, origin + new Vector2(2f, 4.5f));
        }
        if (_map.BattleLayout?.DoomTown is { } town) StartDoomTown(town);
        if (_map.RandomEconomy)
            foreach (var spawn in _map.BattleLayout.WildZombies)
                if (difficulty == HordeDifficulty.Maximum || spawn.InStandard)
                    SpawnZombie((Vector2)spawn.Cell + Vector2.One * 0.5f, type: spawn.Type);
    }

    public void Enqueue(ProductionCommand command) => _commands.Enqueue(command);
}
