using Godot;
using System;
using System.Collections.Generic;

public sealed partial class UnitWorld
{
    private readonly int[,] _economyUnits = new int[3, (int)Product.Mutant + 1];
    private static readonly Product[] TrainedUnits =
        [Product.Ranger, Product.Soldier, Product.Sniper, Product.Flamer, Product.RocketTrooper, Product.Mech, Product.Mutant];
    private readonly List<Building> _activeEconomyJobs = new();

    private bool HasEconomyAccount(int playerId) =>
        playerId == 1 || playerId == 2 && (SecondBaseId != 0 || BaseId == 0 && _stock[2] != default);

    private void ChangeEconomyUnits(Unit unit, int delta)
    {
        if (unit.OwnerId is < 1 or > 2) return;
        Product? product = unit.Definition.Type switch
        {
            UnitType.Ranger => Product.Ranger,
            UnitType.Soldier => Product.Soldier,
            UnitType.Sniper => Product.Sniper,
            UnitType.Flamer => Product.Flamer,
            UnitType.RocketTrooper => Product.RocketTrooper,
            UnitType.Mech => Product.Mech,
            UnitType.Mutant => Product.Mutant,
            _ => null
        };
        if (product.HasValue) _economyUnits[unit.OwnerId, (int)product.Value] += delta;
    }

    public EconomyStatus Economy(int playerId)
    {
        if (!EconomyEnabled || !HasEconomyAccount(playerId)) return default;

        int workers = 0, food = 0, energy = 0, population = 0;
        int workersUsed = 0, foodUsed = 0, energyUsed = 0;
        int markets = 0, saved = 0;
        int banks = 0, activeBanks = 0, bankBonus = 0, victoryBonus = 0;
        int oilRate = 0, oilUpkeep = 0, woodUpkeep = 0;
        Price atlasConsumption = default;
        int goldRate = 0, woodRate = 0, stoneRate = 0, ironRate = 0, mineGoldRate = 0;
        _wonders.TryGetValue(BuildingKind.VictoryMemorial, out var victory);
        if (victory != null && !Operating(victory)) victory = null;
        void Reserve(Price cost, int count = 1)
        {
            workersUsed += cost.Workers * count;
            foodUsed += cost.Food * count;
            energyUsed += cost.Energy * count;
        }

        // Unit counts are maintained at insertion and removal, independent of horde size.
        foreach (var product in TrainedUnits)
        {
            int count = _economyUnits[playerId, (int)product];
            if (count == 0) continue;
            var unit = EconomyRules.Item(product);
            Reserve(unit.Cost, count);
            goldRate -= unit.Upkeep * count;
            oilUpkeep += unit.OilUpkeep * count;
        }

        foreach (var building in _buildings.Values)
        {
            if (building.OwnerId != playerId || EconomyRules.Building(building.Definition.Kind) is not { } rule)
                continue;
            // Reserve the full target's capacity during conversion. Production and
            // income continue to use the current building until the last work step.
            var reserved = building.Upgrading ? UpgradeRule(building) : rule;
            Reserve(reserved.Cost);
            if (building.Definition.Kind == BuildingKind.PowerPlant) woodUpkeep += EconomyRules.PowerPlantWood;
            if (building.Definition.Kind == BuildingKind.VictoryMemorial) oilUpkeep += EconomyRules.VictoryOilUpkeep;
            if (building.Definition.Kind == BuildingKind.Market) markets++;
            if (building.Definition.Kind == BuildingKind.Bank) banks++;
            saved += FoodSaving(playerId, building.Definition.Kind, building.Origin, reserved.Cost.Food);
            foreach (var job in building.Jobs)
            {
                var item = EconomyRules.Item(job);
                Reserve(item.Cost);
                oilUpkeep += item.OilUpkeep;
            }
            if (!Operating(building)) continue;
            if (building.Definition.Kind == BuildingKind.Bank) activeBanks++;
            if (EconomyRules.IsHousing(building.Definition.Kind) && HasBankBonus(playerId, building.Origin))
                bankBonus += EconomyRules.BankGoldPerHome(building.Definition.Kind);
            if (victory != null && VictoryCoversHome(victory.Origin, building))
                victoryBonus += VictoryGoldPerHome(rule.GoldChange);

            workers += rule.Workers;
            var harvest = EffectiveHarvest(building);
            food += rule.Food + harvest.Food;
            energy += rule.Energy;
            population += rule.Population;
            goldRate += rule.GoldChange;
            mineGoldRate += harvest.Gold;
            woodRate += harvest.Wood;
            stoneRate += harvest.Stone;
            ironRate += harvest.Iron;
            oilRate += harvest.Oil;
            if (building.Definition.Kind == BuildingKind.AtlasConverter && harvest.Oil > 0)
                atlasConsumption = EconomyRules.AtlasFeedstock;
        }

        var stock = _stock[playerId];
        foodUsed -= saved;
        return new EconomyStatus(stock.Gold, stock.Wood, stock.Stone, stock.Iron,
            workers - workersUsed, food - foodUsed, energy - energyUsed,
            population, goldRate + bankBonus + victoryBonus,
            woodRate - woodUpkeep - atlasConsumption.Wood, stoneRate - atlasConsumption.Stone,
            ironRate - atlasConsumption.Iron, _tech[playerId], mineGoldRate,
            StorageCapacity(playerId), markets, OperatingMarkets(playerId), saved, banks, activeBanks, bankBonus,
            stock.Oil, oilRate - oilUpkeep, woodUpkeep, oilUpkeep)
        {
            WorkersUsed = workersUsed, FoodUsed = foodUsed, EnergyUsed = energyUsed, VictoryGoldBonus = victoryBonus
        };
    }

    private static CommandResult CheckCost(EconomyStatus balance, Price cost)
    {
        if (balance.Gold < cost.Gold || balance.Wood < cost.Wood || balance.Stone < cost.Stone ||
            balance.Iron < cost.Iron || balance.Oil < cost.Oil)
            return CommandResult.InsufficientResources;
        // An existing capacity deficit only blocks orders that would deepen it.
        if (cost.Workers > 0 && balance.Workers < cost.Workers) return CommandResult.NoWorkers;
        if (cost.Food > 0 && balance.Food < cost.Food) return CommandResult.NoFood;
        if (cost.Energy > 0 && balance.Energy < cost.Energy) return CommandResult.NoEnergy;
        return CommandResult.Success;
    }

    private void ChangeStock(int playerId, Price amount, int direction = 1, Price restoreTo = default)
    {
        var stock = _stock[playerId];
        int cap = StorageCapacity(playerId);
        // A lost warehouse blocks deposits per resource without confiscating existing stock.
        int Adjust(int value, int change, int limit) =>
            Math.Clamp(value + direction * change, 0, Math.Max(value, limit));
        _stock[playerId] = new Price(
            Adjust(stock.Gold, amount.Gold, Math.Max(cap * EconomyRules.GoldStorageFactor, restoreTo.Gold)),
            Adjust(stock.Wood, amount.Wood, Math.Max(cap, restoreTo.Wood)),
            Adjust(stock.Stone, amount.Stone, Math.Max(cap, restoreTo.Stone)),
            Adjust(stock.Iron, amount.Iron, Math.Max(cap, restoreTo.Iron)),
            Oil: Adjust(stock.Oil, amount.Oil, Math.Max(cap, restoreTo.Oil)));
    }

    private CommandResult CheckEconomyPlacement(int playerId, BuildingKind kind, Vector2I origin)
    {
        // StartDefense validates both starting footprints before placing the initial HQs.
        if (kind == BuildingKind.Headquarters) return CommandResult.Success;
        if (_wonders.ContainsKey(kind)) return CommandResult.Duplicate;
        var rule = EconomyRules.Building(kind);
        var balance = Economy(playerId);
        var requirement = FreeBuild ? CommandResult.Success : CheckSiteTechnology(playerId, rule, balance);
        if (requirement != CommandResult.Success) return requirement;
        if (!FreeBuild && kind == BuildingKind.PowerPlant && balance.WoodRate < EconomyRules.PowerPlantWood)
            return CommandResult.WoodShortage;
        if (!FreeBuild && kind == BuildingKind.VictoryMemorial && balance.OilRate < EconomyRules.VictoryOilUpkeep)
            return CommandResult.OilShortage;
        if (kind is BuildingKind.Market or BuildingKind.Bank)
        {
            bool bank = kind == BuildingKind.Bank;
            int population = bank ? balance.BankPopulationRequired : balance.MarketPopulationRequired;
            if (population == 0) return bank ? CommandResult.BankLimit : CommandResult.MarketLimit;
            if (FreeBuild) return CommandResult.Success;
            if (balance.Population < population)
                return bank ? CommandResult.NeedBankPopulation : CommandResult.NeedPopulation;
            var facility = EconomyRules.Item(rule.Requires.Value).Facility;
            if (!HasOperatingFacility(playerId, facility))
                return bank ? CommandResult.NeedStoneWorkshop : CommandResult.NeedWorkshop;
        }
        if (kind is BuildingKind.Workshop or BuildingKind.StoneWorkshop or BuildingKind.Foundry)
        {
            foreach (var building in _buildings.Values)
                if (building.OwnerId == playerId && building.Definition.Kind == kind) return CommandResult.Limit;
        }
        return FreeBuild ? CommandResult.Success : CheckCost(balance, PlacementCost(playerId, rule, origin));
    }

    private bool HasOperatingFacility(int player, BuildingKind kind)
    {
        foreach (var building in _buildings.Values)
            if (building.OwnerId == player && building.Definition.Kind == kind && Operating(building))
                return true;
        return false;
    }

    private void RefundConstruction(Building building)
    {
        var cost = EconomyRules.Building(building.Definition.Kind).Cost;
        int player = building.OwnerId;
        if (building.Complete)
            cost = new Price(cost.Gold / 2, cost.Wood / 2, cost.Stone / 2, cost.Iron / 2, Oil: cost.Oil / 2);
        // Undoing a paid placement can restore pre-existing excess, without increasing storage.
        if (!building.FreeConstruction)
            ChangeStock(player, cost, restoreTo: IsNewPausedSite(building) ? _pauseStart.Value.Stock : default);
        for (int i = 0; i < building.Jobs.Count; i++)
            if ((building.FreeJobs & (1 << i)) == 0)
                ChangeStock(player, EconomyRules.Item(building.Jobs[i]).Cost);
    }

    private static void RemoveJob(Building building, int index)
    {
        building.Jobs.RemoveAt(index);
        int lower = (1 << index) - 1;
        building.FreeJobs = (building.FreeJobs & lower) | ((building.FreeJobs >> 1) & ~lower);
    }

    private static Price DisinfectionCost(Building building) =>
        new(Gold: EconomyRules.DisinfectionFee(building.Definition.Kind));

    private bool IsObserverHost(int id, int player) => id == (player == 1 ? BaseId : SecondBaseId);

    private static bool ClaimsObserver(Building building) => building.HasObserver || building.Jobs.Contains(Product.Observer);

    private CommandResult CheckObserver(Building building, Price cost)
    {
        if (!IsObserverHost(building.Id, building.OwnerId) || building.Health <= 0) return CommandResult.Invalid;
        if (_buildings.TryGetValue(BaseId, out var first) && ClaimsObserver(first) ||
            _buildings.TryGetValue(SecondBaseId, out var second) && ClaimsObserver(second))
            return CommandResult.Duplicate;
        if (FreeBuild) return CommandResult.Success;
        if (!EconomyRules.IsResearched(_tech[building.OwnerId], Product.ObserverResearch)) return CommandResult.Locked;
        return CheckCost(Economy(building.OwnerId), cost);
    }

    public CommandResult CheckProduction(int playerId, int buildingId, ProductionAction action, Product product = default) =>
        CheckProduction(playerId, buildingId, action, product, out _);

    private CommandResult CheckProduction(int playerId, int buildingId, ProductionAction action, Product product,
        out Price trade)
    {
        trade = default;
        if (!EconomyEnabled || !HasEconomyAccount(playerId)) return CommandResult.Forbidden;
        if (!_buildings.TryGetValue(buildingId, out var building)) return CommandResult.Invalid;
        if (building.OwnerId != playerId) return CommandResult.Forbidden;
        if (!building.Complete) return CommandResult.Invalid;
        if (action == ProductionAction.CancelUpgrade)
            return building.Upgrading ? CommandResult.Success : CommandResult.Invalid;
        if (action == ProductionAction.Upgrade) return CheckUpgrade(building);
        if (action == ProductionAction.CancelLast)
            return building.Jobs.Count > 0 ? CommandResult.Success : CommandResult.Invalid;
        if (action == ProductionAction.Disinfect)
            return building.Infected ? CheckCost(Economy(playerId), DisinfectionCost(building)) : CommandResult.Invalid;
        if (action is not (ProductionAction.Queue or ProductionAction.Buy or ProductionAction.Sell)) return CommandResult.Invalid;
        if (building.Infected) return CommandResult.Infected;
        if (!building.Powered) return CommandResult.NoCoverage;
        if (action is ProductionAction.Buy or ProductionAction.Sell)
            return CheckTrade(building, action, product, out trade);
        if (EconomyRules.Item(product) is not { } item || item.Facility != building.Definition.Kind)
            return CommandResult.Invalid;
        if (product == Product.Observer) return CheckObserver(building, item.Cost);
        if (FreeBuild && item.Unit != null)
            return building.Jobs.Count < EconomyRules.QueueLimit ? CommandResult.Success : CommandResult.QueueFull;

        var balance = Economy(playerId);
        if (!item.PrerequisitesMet(balance.TechMask)) return CommandResult.Locked;
        if (item.Facility == BuildingKind.EngineeringCenter && !HasOperatingFacility(playerId, BuildingKind.Foundry))
            return CommandResult.NeedFoundry;
        if (item.Requires == Product.EngineeringCenters && !HasOperatingFacility(playerId, BuildingKind.EngineeringCenter))
            return CommandResult.NeedEngineeringCenter;
        // Each research item belongs to one workshop type, limited to one per player.
        if (item.Unit == null && (balance.Unlocked(product) || building.Jobs.Contains(product)))
            return CommandResult.Duplicate;
        if (building.Jobs.Count >= EconomyRules.QueueLimit) return CommandResult.QueueFull;
        if (item.OilUpkeep > 0 && balance.OilRate < item.OilUpkeep) return CommandResult.OilShortage;
        return CheckCost(balance, item.Cost);
    }

    private CommandResult ApplyProduction(ProductionCommand command)
    {
        var result = CheckProduction(command.PlayerId, command.BuildingId, command.Action, command.Product, out var trade);
        if (result != CommandResult.Success) return result;
        var building = _buildings[command.BuildingId];
        switch (command.Action)
        {
            case ProductionAction.Upgrade:
                building.FreeUpgrade = FreeBuild;
                if (!building.FreeUpgrade) ChangeStock(command.PlayerId, UpgradeCost(building), -1);
                building.UpgradeTicks = 0;
                break;
            case ProductionAction.CancelUpgrade:
                if (!building.FreeUpgrade) ChangeStock(command.PlayerId, UpgradeCost(building));
                building.FreeUpgrade = false;
                building.UpgradeTicks = -1;
                break;
            case ProductionAction.Buy:
            case ProductionAction.Sell:
                ChangeStock(command.PlayerId, trade);
                break;
            case ProductionAction.Queue:
                var item = EconomyRules.Item(command.Product);
                if (FreeBuild && (item.Unit != null || command.Product == Product.Observer))
                    building.FreeJobs |= 1 << building.Jobs.Count;
                else ChangeStock(command.PlayerId, item.Cost, -1);
                building.Jobs.Add(command.Product);
                break;
            case ProductionAction.CancelLast:
                int last = building.Jobs.Count - 1;
                if ((building.FreeJobs & (1 << last)) == 0)
                    ChangeStock(command.PlayerId, EconomyRules.Item(building.Jobs[last]).Cost);
                RemoveJob(building, last);
                if (last == 0) building.WorkTicks = 0;
                break;
            case ProductionAction.Disinfect:
                ChangeStock(command.PlayerId, DisinfectionCost(building), -1);
                building.Infected = false;
                building.Health = building.Definition.MaxHealth;
                if (PowerGridRules.IsSource(building.Definition.Kind)) RebuildPowerGrid();
                if (building.Definition.Kind == BuildingKind.ImmortalsAcademy) PromoteAcademyVeterans();
                break;
        }
        return CommandResult.Success;
    }

    private CommandResult ApplyRally(RallyCommand command)
    {
        if (!EconomyEnabled || !HasEconomyAccount(command.PlayerId)) return CommandResult.Forbidden;
        if (!_buildings.TryGetValue(command.BuildingId, out var building)) return CommandResult.Invalid;
        if (building.OwnerId != command.PlayerId) return CommandResult.Forbidden;
        if (!building.Complete || !building.Definition.SupportsRally) return CommandResult.Invalid;
        if (building.Infected) return CommandResult.Infected;
        if (command.Target is Vector2 target && !InBounds(target, _map.Extent)) return CommandResult.Outside;

        building.RallyPoint = command.Target;
        return CommandResult.Success;
    }

    // Called for operating sites before this step's construction completions.
    private void AdvanceHarvest(Building building, bool atlasReady)
    {
        bool atlas = building.Definition.Kind == BuildingKind.AtlasConverter;
        if (atlas && !atlasReady) return;
        if (++building.HarvestTicks < EconomyRules.HarvestPeriod) return;
        building.HarvestTicks = 0;
        var batch = NetDelivery(building, atlasReady);
        if (atlas) ChangeStock(building.OwnerId, EconomyRules.AtlasFeedstock, -1);
        int sales = SellOverflow(building.OwnerId, batch);
        ChangeStock(building.OwnerId, new Price(batch.Gold + sales, batch.Wood, batch.Stone, batch.Iron, Oil: batch.Oil));
    }

    private void AdvanceEconomy()
    {
        if (!EconomyEnabled) return;

        _activeEconomyJobs.Clear();
        foreach (var building in _buildings.Values)
            if (building.Complete && !building.Infected && building.Powered && building.Jobs.Count > 0)
                _activeEconomyJobs.Add(building);

        // Two facilities may share an exit. Lower IDs receive the first chance to use it.
        if (_activeEconomyJobs.Count > 1)
            _activeEconomyJobs.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        foreach (var building in _activeEconomyJobs)
        {
            var job = building.Jobs[0];
            var item = EconomyRules.Item(job);
            if (building.WorkTicks < item.Ticks) building.WorkTicks++;
            if (building.WorkTicks < item.Ticks && !InstantProduction) continue;

            if (item.Unit is UnitType unit)
            {
                if (FindBuildingExit(building, requireEmpty: true) is not Vector2 position) continue;
                var recruit = Spawn(building.OwnerId, position, unit);
                if (recruit.Definition.VeteranThreshold > 0 && AcademyOperating)
                    recruit.Experience = recruit.Definition.VeteranThreshold;
                if (building.RallyPoint is Vector2 target)
                    recruit.MoveTo(CreateMoveOrder(UnitOrderKind.AttackMove, target, [recruit.Id]), append: false);
            }
            else if (job == Product.Observer)
            {
                building.Definition = EconomyRules.ObserverHeadquarters;
                building.Health += EconomyRules.ObserverHealthBonus;
            }
            else _tech[building.OwnerId] |= EconomyRules.ResearchFlag(job);
            RemoveJob(building, 0);
            building.WorkTicks = 0;
        }
        _activeEconomyJobs.Clear();

        if (Tick % EconomyRules.Period != 0) return;
        for (int playerId = 1; playerId <= 2; playerId++)
        {
            var balance = Economy(playerId);
            ChangeStock(playerId, new Price(balance.GoldRate));
        }
    }

    private Vector2? FindBuildingExit(Building building, bool requireEmpty)
    {
        Vector2? Exit(Vector2I offset)
        {
            var cell = building.Origin + offset;
            if (!_map.IsWalkable(cell, friendly: !building.Infected) || requireEmpty && (_index.Occupied(cell) || IsExit(cell) || WideUnitOverlaps(cell)))
                return null;
            return (Vector2)cell + Vector2.One / 2;
        }

        int size = building.Definition.Size;
        for (int offset = 0; offset < size; offset++)
        {
            var position = Exit(new Vector2I(offset, -1)) ?? Exit(new Vector2I(offset, size)) ??
                Exit(new Vector2I(-1, offset)) ?? Exit(new Vector2I(size, offset));
            if (position.HasValue) return position;
        }
        return null;
    }

    private bool TryInfect(Building building)
    {
        if (!EconomyEnabled || building.Infected || !building.Complete || building.Definition.Kind == BuildingKind.Headquarters ||
            EconomyRules.Building(building.Definition.Kind) is not { Defense: > 0 } rule ||
            building.Definition.MaxHealth - building.Health < rule.Defense)
            return false;

        building.Infected = true;
        building.Health = Math.Max(1, building.Health);
        if (PowerGridRules.IsSource(building.Definition.Kind)) RebuildPowerGrid();
        if ((FindBuildingExit(building, requireEmpty: true) ?? FindBuildingExit(building, requireEmpty: false) ??
            FindInfectionExit(building)) is Vector2 position)
            SpawnZombie(position);
        return true;
    }

    private Vector2? FindInfectionExit(Building building)
    {
        // If all straight exits are sealed by terrain or other buildings, search outward.
        Vector2? Exit(int x, int y) => _map.IsWalkable(new Vector2I(x, y)) ? new Vector2(x + 0.5f, y + 0.5f) : null;
        int size = building.Definition.Size - 1;
        for (int distance = 1; distance < _map.Extent; distance++)
        {
            int left = building.Origin.X - distance, top = building.Origin.Y - distance;
            int right = building.Origin.X + size + distance, bottom = building.Origin.Y + size + distance;
            for (int x = Math.Max(0, left); x <= Math.Min(right, _map.Extent - 1); x++)
                if ((Exit(x, top) ?? Exit(x, bottom)) is Vector2 position) return position;
            for (int y = Math.Max(0, top + 1); y <= Math.Min(bottom - 1, _map.Extent - 1); y++)
                if ((Exit(left, y) ?? Exit(right, y)) is Vector2 sidePosition) return sidePosition;
        }
        return null;
    }
}
