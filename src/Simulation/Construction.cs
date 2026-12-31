using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public sealed partial class UnitWorld
{
    // The local prototype has two independent player accounts.
    private readonly Dictionary<int, int> _points = new() { [1] = 500, [2] = 500 };
    private readonly Dictionary<int, Building> _buildings = new();
    private readonly List<Building> _economyConstruction = new();
    private readonly HashSet<int> _visitedTents = new();
    private readonly List<Vector2I> _tentOrigins = new();
    private readonly record struct Exit(Building Site, Vector2I Inside, Vector2 Destination);
    private readonly Dictionary<int, Exit> _exits = new();

    public IReadOnlyDictionary<int, Building> Buildings { get; }
    internal Dictionary<int, Building>.ValueCollection BuildingValues => _buildings.Values;
    public event Action<BuildCommand, CommandResult> BuildResolved;
    public int Points(int playerId) => _points.GetValueOrDefault(playerId);
    public void Enqueue(BuildCommand command) => _commands.Enqueue(command);

    public CommandResult CheckPlacement(int playerId, BuildingKind kind, Vector2I origin,
        GateDirection direction = default) =>
        CheckPlacement(playerId, kind, origin, out _, out _, out _, direction);

    private CommandResult CheckPlacement(int playerId, BuildingKind kind, Vector2I origin,
        out List<Unit> occupants, out List<Vector2I> exits, out Harvest harvest, GateDirection direction = default)
    {
        occupants = null;
        exits = null;
        harvest = default;
        if (!_points.ContainsKey(playerId) || EconomyEnabled && !HasEconomyAccount(playerId))
            return CommandResult.Forbidden;
        if (!CanPlaceInDefense(kind)) return CommandResult.Forbidden;
        var definition = DefinitionFor(kind, direction);
        if (definition == null) return CommandResult.Invalid;
        var area = _map.BuildArea;
        var limit = area.End - Vector2I.One * definition.Size;
        if (origin.X < area.Position.X || origin.Y < area.Position.Y || origin.X > limit.X || origin.Y > limit.Y)
            return CommandResult.Outside;

        if (definition.IsGate && (!area.HasPoint(origin - definition.GateAxis) || !area.HasPoint(origin + definition.GateAxis)))
            return CommandResult.Outside;
        bool keepOilClear = EconomyEnabled && kind is not (BuildingKind.Relay or BuildingKind.OilPlatform);
        for (int i = 0; i < definition.CellCount; i++)
        {
            var cell = definition.CellAt(origin, i);
            var terrainResult = CheckFoundation(kind, _map[cell], EconomyEnabled);
            if (terrainResult != CommandResult.Success) return terrainResult;
            if (_map.BuildingAt(cell) != 0) return CommandResult.Occupied;
            // Check the actual footprint, including both ends of a rotated gate.
            if (keepOilClear || _doomBuildings.Count > 0)
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    var near = cell + new Vector2I(x, y);
                    if (keepOilClear && _map.InBounds(near) && _map[near] == Terrain.Oil)
                        return CommandResult.OilMargin;
                    if (_doomBuildings.Count > 0 && _map.DoomAt(near) != null) return CommandResult.BuildingMargin;
                }
            if (!definition.AllowsFriendlyPassage && IsExit(cell)) return CommandResult.NoExit;
            if (WideUnitOverlaps(cell)) return CommandResult.Occupied;
            foreach (var unit in _index.At(cell))
            {
                if (unit.IsZombie) return CommandResult.Occupied;
                if (!definition.AllowsFriendlyPassage) (occupants ??= new()).Add(unit);
            }
        }
        if (definition.IsWall && WouldEncloseWall(origin)) return CommandResult.WallTooThick;
        if (EconomyEnabled)
        {
            if (!HasPower(definition, origin)) return CommandResult.NoCoverage;
            var result = CheckEconomySpacing(definition, origin);
            if (result != CommandResult.Success) return result;
            result = CheckCollection(kind, origin, out harvest);
            if (result != CommandResult.Success) return result;
            result = CheckEconomyPlacement(playerId, kind, origin);
            if (result != CommandResult.Success) return result;
        }
        else if (Points(playerId) < definition.Cost) return CommandResult.InsufficientPoints;
        if (occupants == null) return CommandResult.Success;

        // The entire footprint is clear ground, so any open side cell is reachable from within.
        exits = new();
        int size = definition.Size;
        for (int i = 0; i < size; i++)
        {
            exits.Add(origin + new Vector2I(i, -1));
            exits.Add(origin + new Vector2I(i, size));
            exits.Add(origin + new Vector2I(-1, i));
            exits.Add(origin + new Vector2I(size, i));
        }
        exits.RemoveAll(cell => !_map.IsWalkable(cell, friendly: true) || _index.At(cell).Any(u => u.IsZombie));
        return exits.Count == 0 ? CommandResult.NoExit : CommandResult.Success;
    }

    private static CommandResult CheckFoundation(BuildingKind kind, Terrain terrain, bool economy)
    {
        if (kind == BuildingKind.OilPlatform)
            return terrain == Terrain.Oil ? CommandResult.Success : CommandResult.NeedsOil;
        if (terrain == Terrain.Grass) return CommandResult.Success;
        if (!economy || !TestMap.IsBuildable(terrain) || kind == BuildingKind.Fisher) return CommandResult.BadTerrain;
        return ResourceCollection.IsFarm(kind) ? CommandResult.NeedsGrass : CommandResult.Success;
    }

    private CommandResult CheckEconomySpacing(BuildingDefinition definition, Vector2I origin)
    {
        if (definition.IsGate || definition.IsWatchtower || definition.IsTrap) return CommandResult.Success;
        var kind = definition.Kind;
        int size = definition.Size;
        if (EconomyRules.IsHousing(kind) && ExceedsTentRows(origin, size)) return CommandResult.TentTooDeep;
        int access = RequiredAccess(kind);
        if (access != 0 && CountOpenSides(origin, size, default, 0) < access) return CommandResult.NotEnoughAccess;

        int sameKindMargin = kind switch
        {
            BuildingKind.Mill or BuildingKind.AdvancedMill or BuildingKind.Relay => 4,
            BuildingKind.Warehouse => EconomyRules.WarehouseMargin,
            BuildingKind.Market => EconomyRules.MarketMargin,
            BuildingKind.Bank => EconomyRules.BankMargin,
            _ => 0
        };
        int scan = Math.Max(1, sameKindMargin);
        var min = (origin - Vector2I.One * scan).Max(Vector2I.Zero);
        var max = (origin + Vector2I.One * (size + scan - 1)).Min(Vector2I.One * (_map.Extent - 1));
        Span<int> seen = stackalloc int[(max.X - min.X + 1) * (max.Y - min.Y + 1)];
        int seenCount = 0, wallNeighbors = 0;
        const int wallNeighborLimit = 5;

        for (int y = min.Y; y <= max.Y; y++)
        for (int x = min.X; x <= max.X; x++)
        {
            int id = _map.BuildingAt(new Vector2I(x, y));
            if (id == 0 || seen[..seenCount].Contains(id)) continue;
            seen[seenCount++] = id;
            if (!_buildings.TryGetValue(id, out var neighbor)) continue;
            var otherKind = neighbor.Definition.Kind;
            // Older saves may already have a building on the oil field's perimeter.
            if (kind == BuildingKind.OilPlatform && otherKind != BuildingKind.Relay) return CommandResult.OilMargin;
            if (neighbor.Definition.IsGate || neighbor.Definition.IsWatchtower || neighbor.Definition.IsTrap) continue;
            int otherSize = neighbor.Definition.Size;
            var delta = neighbor.Origin - origin;
            int gapX = Math.Max(delta.X - size, -delta.X - otherSize);
            int gapY = Math.Max(delta.Y - size, -delta.Y - otherSize);
            int gap = Math.Max(gapX, gapY);

            bool sameMill = kind is BuildingKind.Mill or BuildingKind.AdvancedMill &&
                otherKind is BuildingKind.Mill or BuildingKind.AdvancedMill;
            if ((otherKind == kind || sameMill) && gap < sameKindMargin)
                return CommandResult.BuildingMargin;
            if (gap != 0) continue;

            if (!definition.IsWall && kind != BuildingKind.Relay &&
                !neighbor.Definition.IsWall && otherKind != BuildingKind.Relay &&
                !(EconomyRules.IsHousing(kind) && EconomyRules.IsHousing(otherKind))) return CommandResult.BuildingMargin;

            if (definition.IsWall && neighbor.Definition.IsWall &&
                (++wallNeighbors > wallNeighborLimit || AtWallNeighborLimit(neighbor, wallNeighborLimit)))
                return CommandResult.TooManyNeighbors;

            int neighborAccess = definition.AllowsFriendlyPassage ? 0 : RequiredAccess(otherKind);
            if (neighborAccess != 0 && CountOpenSides(neighbor.Origin, otherSize, origin, size) < neighborAccess)
                return CommandResult.NotEnoughAccess;
        }
        return CommandResult.Success;
    }

    // Treat the proposed site as a bridge between all touching groups. A legal
    // group fits in a horizontal or vertical strip two tent footprints wide.
    private bool ExceedsTentRows(Vector2I origin, int size)
    {
        _visitedTents.Clear();
        _tentOrigins.Clear();
        _tentOrigins.Add(origin);
        var min = origin;
        var max = origin;
        for (int i = 0; i < _tentOrigins.Count; i++)
        {
            var current = _tentOrigins[i];
            for (int y = -1; y <= size; y++)
            for (int x = -1; x <= size; x++)
            {
                if (x >= 0 && x < size && y >= 0 && y < size) continue;
                int id = _map.BuildingAt(current + new Vector2I(x, y));
                if (id == 0 || !_visitedTents.Add(id)) continue;
                var neighbor = _buildings[id];
                if (!EconomyRules.IsHousing(neighbor.Definition.Kind)) continue;
                min = min.Min(neighbor.Origin);
                max = max.Max(neighbor.Origin);
                if (max.X - min.X > size && max.Y - min.Y > size) return true;
                _tentOrigins.Add(neighbor.Origin);
            }
        }
        return false;
    }

    private static int RequiredAccess(BuildingKind kind) => kind switch
    {
        BuildingKind.Tent or BuildingKind.Cottage or BuildingKind.StoneHouse => 2,
        BuildingKind.Barracks or BuildingKind.EngineeringCenter => 12,
        _ => 0
    };

    private int CountOpenSides(Vector2I origin, int size, Vector2I blocked, int blockedSize)
    {
        // Access measures permanent obstructions. Units on open tiles can move away.
        int Open(Vector2I cell) => _map.IsWalkable(cell, friendly: true) &&
            (cell.X < blocked.X || cell.X >= blocked.X + blockedSize ||
             cell.Y < blocked.Y || cell.Y >= blocked.Y + blockedSize) ? 1 : 0;

        int count = 0;
        for (int i = 0; i < size; i++)
        {
            count += Open(origin + new Vector2I(i, -1));
            count += Open(origin + new Vector2I(i, size));
            count += Open(origin + new Vector2I(-1, i));
            count += Open(origin + new Vector2I(size, i));
        }
        return count;
    }

    private bool AtWallNeighborLimit(Building building, int limit)
    {
        int size = building.Definition.Size;
        Span<int> seen = stackalloc int[limit];
        int count = 0;
        for (int y = -1; y <= size; y++)
        for (int x = -1; x <= size; x++)
        {
            int id = _map.BuildingAt(building.Origin + new Vector2I(x, y));
            if (id == 0 || id == building.Id || seen[..count].Contains(id) ||
                !_buildings[id].Definition.IsWall) continue;
            seen[count++] = id;
            if (count == limit) return true;
        }
        return false;
    }

    private bool WouldEncloseWall(Vector2I origin)
    {
        // The new tile can be either the center or the last arm of a cross.
        bool Wall(Vector2I cell) => cell == origin ||
            (_buildings.TryGetValue(_map.BuildingAt(cell), out var building) &&
             building.Definition.IsWall);

        bool Enclosed(Vector2I cell) => Wall(cell) &&
            Wall(cell + Vector2I.Left) && Wall(cell + Vector2I.Right) &&
            Wall(cell + Vector2I.Up) && Wall(cell + Vector2I.Down);

        return Enclosed(origin) || Enclosed(origin + Vector2I.Left) || Enclosed(origin + Vector2I.Right) ||
            Enclosed(origin + Vector2I.Up) || Enclosed(origin + Vector2I.Down);
    }

    private bool IsExit(Vector2I cell)
    {
        foreach (var exit in _exits.Values)
            if ((Vector2I)exit.Destination == cell) return true;
        return false;
    }

    private void ClearSite(Building site, List<Unit> occupants, List<Vector2I> exits)
    {
        site.Clearing = true;
        var spots = exits.ToDictionary(cell => cell, cell => _index.At(cell).Select(u => u.Position).ToList());
        foreach (var exit in _exits.Values)
            if (spots.TryGetValue((Vector2I)exit.Destination, out var positions)) positions.Add(exit.Destination);
        var last = site.Origin + Vector2I.One * (site.Definition.Size - 1);
        foreach (var unit in occupants.OrderBy(u => u.Id))
        {
            var cell = exits.MinBy(c => (spots[c].Count, unit.Position.DistanceSquaredTo((Vector2)c + Vector2.One / 2)));
            var inside = cell.Clamp(site.Origin, last);
            var center = (Vector2)cell + Vector2.One / 2;
            var side = ((Vector2)(cell - inside)).Orthogonal();
            // Use the widest gap along the edge, including soldiers already standing outside.
            float left = -0.5f, widest = 0, offset = 0;
            foreach (float right in spots[cell].Select(p => (p - center).Dot(side)).Order().Append(0.5f))
            {
                if (right - left > widest)
                    (widest, offset) = (right - left, (left + right) / 2);
                left = right;
            }
            var destination = center + side * offset;
            spots[cell].Add(destination);
            _exits.Add(unit.Id, new Exit(site, inside, destination));
            unit.Route.Clear();
            unit.RouteVersion = -1;
        }
    }

    private Vector2 MoveOffSite(Unit unit, Exit exit)
    {
        // Approach the inside cell before crossing the edge so we never cut a blocked corner.
        var cell = (Vector2I)unit.Position;
        var target = cell == exit.Inside || cell == (Vector2I)exit.Destination
            ? exit.Destination : (Vector2)exit.Inside + Vector2.One / 2;
        var next = unit.Position.MoveToward(target, unit.Definition.MoveSpeed / TicksPerSecond);
        if (next == exit.Destination) _exits.Remove(unit.Id);
        return next;
    }

    // Each material is charged independently, rounding up even a small repair.
    // Outside economy matches the Gold component denotes construction points.
    internal Price RepairCost(Building building)
    {
        if (FreeBuild) return default;
        var definition = building.Definition;
        int missing = definition.MaxHealth - building.Health;
        int divisor = definition.MaxHealth * 2;
        int Part(int value) => (int)(((long)value * missing + divisor - 1) / divisor);
        if (!EconomyEnabled) return new Price(Part(definition.Cost));
        var cost = EconomyRules.Building(definition.Kind).Cost;
        return new Price(Part(cost.Gold), Part(cost.Wood), Part(cost.Stone), Part(cost.Iron), Oil: Part(cost.Oil));
    }

    private CommandResult RepairEligibility(Building building)
    {
        if (!building.Complete || building.Health <= 0) return CommandResult.Invalid;
        if (building.Infected) return CommandResult.Infected;
        if (building.Upgrading) return CommandResult.Upgrading;
        if (building.Health == building.Definition.MaxHealth) return CommandResult.Undamaged;
        return Tick < building.RepairAllowedTick ? CommandResult.RepairCooldown : CommandResult.Success;
    }

    private CommandResult CheckRepairCost(int player, Price price)
    {
        if (!EconomyEnabled)
            return Points(player) >= price.Gold ? CommandResult.Success : CommandResult.InsufficientPoints;
        // Repairs only spend inventory. Do not recalculate the colony's production for every site.
        var stock = _stock[player];
        return stock.Gold >= price.Gold && stock.Wood >= price.Wood && stock.Stone >= price.Stone &&
            stock.Iron >= price.Iron && stock.Oil >= price.Oil
            ? CommandResult.Success : CommandResult.InsufficientResources;
    }

    private void FinishRepair(int player, Building building, Price price)
    {
        if (EconomyEnabled) ChangeStock(player, price, -1);
        else _points[player] -= price.Gold;
        building.Health = building.Definition.MaxHealth;
        building.RepairAllowedTick = 0;
    }

    private static int RepairPriority(BuildingDefinition def)
    {
        if (def.IsWall || def.IsGate || def.IsWatchtower || def.IsTrap ||
            def.Kind is BuildingKind.Headquarters or BuildingKind.Barracks or BuildingKind.EngineeringCenter
                or BuildingKind.Tower or BuildingKind.LookoutTower or BuildingKind.RadarTower) return 0;
        if (def.Kind is BuildingKind.Workshop or BuildingKind.StoneWorkshop or BuildingKind.Foundry ||
            EconomyRules.IsWonder(def.Kind)) return 2;
        return 1;
    }

    private CommandResult RepairAll(int player)
    {
        var pending = new List<(Building Site, Price Price, int Priority, int Total)>();
        bool coolingDown = false;
        foreach (var site in _buildings.Values)
        {
            if (site.OwnerId != player) continue;
            var eligibility = RepairEligibility(site);
            if (eligibility == CommandResult.RepairCooldown) coolingDown = true;
            if (eligibility != CommandResult.Success) continue;
            var price = RepairCost(site);
            pending.Add((site, price, RepairPriority(site.Definition),
                price.Gold + price.Wood + price.Stone + price.Iron + price.Oil));
        }
        if (pending.Count == 0) return coolingDown ? CommandResult.RepairCooldown : CommandResult.Undamaged;
        // A snapshot can rebuild the dictionary in a different order. Always break ties by entity ID.
        pending.Sort(static (a, b) => (a.Priority, a.Total, a.Site.Id).CompareTo((b.Priority, b.Total, b.Site.Id)));
        bool repaired = false;
        foreach (var item in pending)
        {
            if (CheckRepairCost(player, item.Price) != CommandResult.Success) continue;
            FinishRepair(player, item.Site, item.Price);
            repaired = true;
        }
        if (repaired) return CommandResult.Success;
        return EconomyEnabled ? CommandResult.InsufficientResources : CommandResult.InsufficientPoints;
    }

    internal CommandResult CheckManagement(int player, Building building, BuildAction action)
    {
        if (building.OwnerId != player) return CommandResult.Forbidden;
        if (action == BuildAction.Repair)
        {
            var result = RepairEligibility(building);
            return result == CommandResult.Success ? CheckRepairCost(player, RepairCost(building)) : result;
        }
        if (building.Id == BaseId || building.Id == SecondBaseId) return CommandResult.Forbidden;
        if (building.Infected) return CommandResult.Infected;
        if (action == BuildAction.Demolish && building.Complete &&
            building.Definition.Kind is BuildingKind.StoneWorkshop or BuildingKind.Foundry) return CommandResult.Forbidden;
        if (building.Upgrading) return CommandResult.Upgrading;
        return CommandResult.Success;
    }

    private CommandResult ApplyBuild(BuildCommand command)
    {
        int player = command.PlayerId;
        if (EconomyEnabled && !HasEconomyAccount(player)) return CommandResult.Forbidden;
        if (command.Action == BuildAction.RepairAll)
        {
            if (!_points.ContainsKey(player)) return CommandResult.Forbidden;
            if (command.BuildingId != 0 || command.Kind != default || command.Origin != default || command.Direction != default)
                return CommandResult.Invalid;
            return RepairAll(player);
        }
        if (command.Action == BuildAction.Place)
        {
            var result = CheckPlacement(player, command.Kind, command.Origin, out var occupants, out var exits, out var harvest, command.Direction);
            if (result != CommandResult.Success) return result;

            var definition = DefinitionFor(command.Kind, command.Direction);
            var site = new Building(checked(++_lastEntityId), player, definition, command.Origin) { Harvest = harvest };
            _buildings.Add(site.Id, site);
            if (EconomyEnabled)
            {
                site.FreeConstruction = FreeBuild;
                if (!site.FreeConstruction) ChangeStock(player, EconomyRules.Building(command.Kind).Cost, -1);
                if (command.Kind == BuildingKind.Warehouse) _warehouses.Add(site);
                if (command.Kind == BuildingKind.Market) _markets.Add(site);
                if (command.Kind == BuildingKind.Bank) _banks.Add(site);
                if (EconomyRules.IsWonder(command.Kind)) _wonders.Add(command.Kind, site);
                SetCollectionClaims(site, reserve: true);
            }
            else _points[player] -= definition.Cost;
            if (occupants != null) ClearSite(site, occupants, exits);
            _map.SetBuilding(site.Origin, definition, site.Id, Tick);
            if (EconomyEnabled) RefreshCoveredFoodSources(site);
            return CommandResult.Success;
        }

        // Target an instance, so a delayed order cannot affect its replacement.
        if (!_buildings.TryGetValue(command.BuildingId, out var building)) return CommandResult.Invalid;
        var permission = CheckManagement(player, building, command.Action);
        if (permission != CommandResult.Success) return permission;
        switch (command.Action)
        {
            case BuildAction.Repair:
                FinishRepair(player, building, RepairCost(building));
                break;
            case BuildAction.Pause when !building.Complete && !building.Paused:
                building.Paused = true;
                break;
            case BuildAction.Resume when building.Paused:
                building.Paused = false;
                building.NoiseOnResume = true;
                break;
            case BuildAction.Cancel when !building.Complete:
            case BuildAction.Demolish when building.Complete:
                RemoveBuilding(building);
                // Refunds use the capacity remaining after a warehouse is removed.
                if (EconomyEnabled) RefundConstruction(building);
                else if (!building.Complete) _points[player] += building.Definition.Cost;
                break;
            default:
                return CommandResult.Invalid;
        }
        return CommandResult.Success;
    }

    private void AdvanceConstruction()
    {
        if (!EconomyEnabled)
        {
            foreach (var site in _buildings.Values) AdvanceSite(site);
            return;
        }

        // Use one feedstock check for all deliveries this step, including oil wells
        // whose allocation can depend on Atlas even before or after it pays for a batch.
        bool atlasReady = AtlasReady;
        foreach (var site in _buildings.Values)
        {
            if (!site.Complete || site.Upgrading) _economyConstruction.Add(site);
            if (Operating(site) && EconomyRules.IsTimedCollector(site.Definition.Kind))
                AdvanceHarvest(site, atlasReady);
        }
        if (_economyConstruction.Count > 1)
            _economyConstruction.Sort(static (left, right) => left.Id.CompareTo(right.Id));
        bool coverageChanged = false, academyCompleted = false;
        foreach (var site in _economyConstruction)
        {
            if (site.Upgrading)
            {
                if (Operating(site)) AdvanceUpgrade(site);
                continue;
            }
            AdvanceSite(site);
            if (!site.Complete) continue;
            academyCompleted |= site.Definition.Kind == BuildingKind.ImmortalsAcademy;
            coverageChanged |= PowerGridRules.IsSource(site.Definition.Kind);
        }
        _economyConstruction.Clear();
        if (coverageChanged) RebuildPowerGrid();
        if (academyCompleted) PromoteAcademyVeterans();
    }

    private void AdvanceSite(Building site)
    {
        if (site.Clearing) site.Clearing = _exits.Values.Any(exit => exit.Site == site);
        if (site.Complete || site.Paused || site.Clearing || !site.Powered) return;
        site.ProgressTicks = InstantProduction ? site.Definition.BuildTicks : site.ProgressTicks + 1;
        if (InstantProduction || site.ProgressTicks % TicksPerSecond == 1 || site.NoiseOnResume)
            EmitNoise(site.Id, site.Center, 12);
        site.NoiseOnResume = false;
    }

    internal void RemoveBuilding(Building building)
    {
        if (building.Definition.IsWatchtower) ReleaseGarrison(building.Id);
        if (building.Clearing)
            foreach (var (id, exit) in _exits)
                if (exit.Site == building) _exits.Remove(id);
        _assaultFields.Remove(building.Id);
        if (_buildings.Remove(building.Id))
        {
            if (EconomyEnabled)
            {
                SetCollectionClaims(building, reserve: false);
                if (building.Definition.Kind == BuildingKind.Warehouse) _warehouses.Remove(building);
                if (building.Definition.Kind == BuildingKind.Market) _markets.Remove(building);
                if (building.Definition.Kind == BuildingKind.Bank) _banks.Remove(building);
                if (EconomyRules.IsWonder(building.Definition.Kind)) _wonders.Remove(building.Definition.Kind);
                if (building.Complete && !building.Infected && PowerGridRules.IsSource(building.Definition.Kind))
                    RebuildPowerGrid();
            }
            _map.SetBuilding(building.Origin, building.Definition, 0, Tick);
            if (EconomyEnabled) RefreshCoveredFoodSources(building);
        }
    }
}
