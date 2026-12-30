using Godot;
using System;
using System.Collections.Generic;

public sealed partial class UnitWorld
{
    // Sites reserve a slot immediately. Only operating markets affect prices and food.
    private readonly List<Building> _markets = new();
    private readonly int[] _saleRemainder = new int[3];

    internal static bool Operating(Building building) =>
        building.Complete && building.Powered && !building.Infected;

    public static Rect2I MarketBounds(Vector2I origin, int extent = TestMap.Size) =>
        ServiceBounds(origin, EconomyRules.MarketSize, EconomyRules.MarketRadius, extent);

    private static Rect2I ServiceBounds(Vector2I origin, int size, int radius, int extent)
    {
        int width = size + 2 * radius;
        return new Rect2I(origin - Vector2I.One * radius, Vector2I.One * width)
            .Intersection(new Rect2I(0, 0, extent, extent));
    }

    // Compare doubled centers so dwellings exactly on an edge count on both sides.
    private static bool CoversTent(Vector2I origin, int size, int radius, Vector2I tentOrigin)
    {
        int tentSize = EconomyRules.Building(BuildingKind.Tent).Definition.Size;
        var delta = (tentOrigin - origin) * 2 + Vector2I.One * (tentSize - size);
        int reach = size + 2 * radius;
        return Math.Abs(delta.X) <= reach && Math.Abs(delta.Y) <= reach;
    }

    public bool HasMarketBonus(int playerId, Vector2I tentOrigin)
    {
        if (_markets.Count == 0 || !HasEconomyAccount(playerId) || !_map.InBounds(tentOrigin)) return false;
        foreach (var market in _markets)
            if (Operating(market) && CoversTent(market.Origin, EconomyRules.MarketSize,
                EconomyRules.MarketRadius, tentOrigin)) return true;
        return false;
    }

    // Round once per dwelling. Its food is reserved from placement, even during construction.
    private int FoodSaving(int player, BuildingKind kind, Vector2I origin, int food) =>
        EconomyRules.IsHousing(kind) && HasMarketBonus(player, origin)
            ? (food * EconomyRules.MarketFoodReductionPercent + 50) / 100 : 0;

    public Price PlacementCost(int player, EconomyBuilding rule, Vector2I origin)
    {
        var cost = rule.Cost;
        return cost with { Food = cost.Food - FoodSaving(player, rule.Definition.Kind, origin, cost.Food) };
    }

    private int OperatingMarkets(int player)
    {
        int count = 0;
        foreach (var market in _markets)
            if (market.OwnerId == player && Operating(market)) count++;
        return count;
    }

    private CommandResult CheckTrade(Building market, ProductionAction action, Product product, out Price delta)
    {
        delta = default;
        if (market.Definition.Kind != BuildingKind.Market) return CommandResult.Invalid;
        int owner = market.OwnerId;
        int gold = EconomyRules.MarketPrice(OperatingMarkets(owner), product, action);
        if (gold == 0) return CommandResult.Invalid;
        var stock = _stock[owner];
        int capacity = StorageCapacity(owner);
        int amount = product switch
        {
            Product.Wood => stock.Wood, Product.Stone => stock.Stone, Product.Iron => stock.Iron, _ => stock.Oil
        };
        bool buy = action == ProductionAction.Buy;
        if (buy ? stock.Gold < gold : amount < EconomyRules.TradeSize)
            return CommandResult.InsufficientResources;
        if (buy ? amount + EconomyRules.TradeSize > capacity :
            stock.Gold + gold > capacity * EconomyRules.GoldStorageFactor)
            return CommandResult.StorageFull;
        int units = buy ? EconomyRules.TradeSize : -EconomyRules.TradeSize;
        delta = new Price(buy ? -gold : gold, product == Product.Wood ? units : 0,
            product == Product.Stone ? units : 0, product == Product.Iron ? units : 0,
            Oil: product == Product.Oil ? units : 0);
        return CommandResult.Success;
    }

    private int SellOverflow(int owner, Harvest batch)
    {
        int count = OperatingMarkets(owner);
        if (count == 0) return 0;
        int cap = StorageCapacity(owner);
        var stock = _stock[owner];
        // Only the part of this delivery that cannot fit is sold. Previously stored
        // surplus, refunds and purchases never enter the automatic sale path.
        int Value(Product product, int held, int delivery)
        {
            int excess = Math.Max(0, delivery - Math.Max(0, cap - held));
            return excess * EconomyRules.MarketPrice(count, product, ProductionAction.Sell);
        }
        int fifths = _saleRemainder[owner] + Value(Product.Wood, stock.Wood, batch.Wood)
            + Value(Product.Stone, stock.Stone, batch.Stone) + Value(Product.Iron, stock.Iron, batch.Iron)
            + Value(Product.Oil, stock.Oil, batch.Oil);
        _saleRemainder[owner] = fifths % EconomyRules.TradeSize;
        return fifths / EconomyRules.TradeSize;
    }
}
