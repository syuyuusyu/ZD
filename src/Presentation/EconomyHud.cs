using Godot;
using System;
using System.Collections.Generic;

public partial class MapHud
{
    private int _buildPage;
    public int BuildPage => _buildPage;
    private UnitWorld _economyWorld;
    private EconomyStatus _economy;
    private Building _economyBuilding;
    private int _economyBuildingId;
    private int _economyPlayer;
    private int _economyTick = -1;
    private int _unpoweredBuildings;
    private string _economyNotice = "";
    private double _economyNoticeTime;
    private readonly List<(Rect2 Rect, ProductionAction Action, Product Product)> _productionButtons = [];

    public void SetBuildPage(int page)
    {
        _buildPage = Math.Clamp(page, 0, 2);
        QueueRedraw();
    }
    public void ResetBuildPage() { _buildPage = 0; QueueRedraw(); }

    internal void InvalidateEconomy() => _economyTick = -1;

    public void UpdateEconomy(UnitWorld world, int player, int selectedBuildingId)
    {
        if (_economyWorld != world)
        {
            _economyTick = -1;
            _economyNoticeTime = 0;
            _productionButtons.Clear();
        }
        _economyWorld = world;
        _economyMode = world.EconomyEnabled;
        world.Buildings.TryGetValue(selectedBuildingId, out var building);
        if (_economyTick == world.Tick && _economyPlayer == player && _economyBuildingId == selectedBuildingId && _economyBuilding == building) return;
        _economyTick = world.Tick;
        _economyPlayer = player;
        _economyBuilding = building;
        _economyBuildingId = selectedBuildingId;
        if (!_economyMode)
        {
            if (building != null) QueueRedraw();
            return;
        }
        _economy = world.Economy(player);
        _unpoweredBuildings = 0;
        foreach (var buildingEntry in world.Buildings.Values)
            if (buildingEntry.OwnerId == player && !buildingEntry.Definition.IsWall && !buildingEntry.Powered)
                _unpoweredBuildings++;
        QueueRedraw();
    }

    public ProductionAction? EconomyActionAt(Vector2 point, out Product product)
    {
        product = default;
        if (!_economyMode || _economyBuilding == null || _economyBuilding.OwnerId != _economyPlayer) return null;
        foreach (var button in _productionButtons)
        {
            if (!button.Rect.HasPoint(point)) continue;
            product = button.Product;
            return button.Action;
        }
        return null;
    }

    internal void OnGarrison(CommandResult result)
    {
        _economyNotice = result switch
        {
            CommandResult.Success => "已指派驻军 · 选中哨塔按 G 选择守军，右键地面撤出",
            CommandResult.Limit => "哨塔已满，含在途守军最多 4 人",
            CommandResult.Forbidden => "只能将自己的士兵部署到己方哨塔",
            _ => "需可到达哨塔的游侠、士兵、狙击手或火箭兵"
        };
        _economyNoticeTime = 2.4;
        QueueRedraw();
    }

    public void OnProduction(ProductionCommand command, CommandResult result)
    {
        _economyNotice = result switch
        {
            CommandResult.Success => command.Action switch
            {
                ProductionAction.Disinfect => DisinfectionResult(command.BuildingId),
                ProductionAction.CancelLast => "末项已取消，费用按库存上限返还",
                ProductionAction.Upgrade => "升级已开始，建筑原地施工",
                ProductionAction.CancelUpgrade => "升级已取消，差价按库存上限返还",
                ProductionAction.Buy => $"买入 {ProductName(command.Product)} ×{EconomyRules.TradeSize}",
                ProductionAction.Sell => $"卖出 {ProductName(command.Product)} ×{EconomyRules.TradeSize}",
                _ => $"{ProductName(command.Product)}已入队"
            },
            CommandResult.Duplicate => "科技已解锁或指令重复",
            CommandResult.InsufficientResources => "资源不足，若费用超过库存上限请先扩建仓库",
            CommandResult.NoWorkers => "剩余工人不足",
            CommandResult.NoFood => "食物供给不足",
            CommandResult.NoEnergy => "供电不足",
            CommandResult.NoCoverage => "不在电网覆盖内",
            CommandResult.Locked => "需要先解锁对应科技",
            CommandResult.NeedPopulation => $"需要至少 {_economy.MarketPopulationRequired} 人口",
            CommandResult.NeedWorkshop => "需要一座已完工且接网的木工坊",
            CommandResult.MarketLimit => $"市场已达上限 {EconomyRules.MarketLimit} 座",
            CommandResult.StorageFull => command.Action == ProductionAction.Buy ? "材料剩余容量不足 5，未扣款" : "金币容量不足，未出售",
            CommandResult.NeedStoneWorkshop => "需要一座正常运行的石工坊",
            CommandResult.NeedsOil => "油井必须完整覆盖 2×2 油田",
            CommandResult.NeedFoundry => "需要已完工且接网的铸造厂",
            CommandResult.NeedEngineeringCenter => "需要已完工且接网的工程中心",
            CommandResult.OilShortage => "净油产量不足，增加油井产量后再生产",
            CommandResult.Upgrading => "升级期间不能拆除，请先取消升级",
            CommandResult.QueueFull => "队列已满（最多 5 项）",
            CommandResult.Limit => "该设施每人限建一座",
            CommandResult.Infected => "建筑已感染，请先消毒",
            CommandResult.Forbidden => "只能管理自己的建筑",
            _ => "生产指令未执行"
        };
        _economyNoticeTime = 2.4;
        QueueRedraw();
    }

    private string DisinfectionResult(int buildingId) =>
        _economyWorld.Buildings.TryGetValue(buildingId, out var building) && !building.Powered
            ? "消毒完成，但仍断电；恢复输电覆盖后才会复产"
            : "消毒完成，建筑恢复运行";

    private void DrawEconomy(Vector2 size)
    {
        DrawResourcePanel(size);
        DrawEconomyBuilding(size);
        DrawEconomyBar();
        float hintWidth = size.X - 348;
        DrawRect(new Rect2(18, size.Y - 64, hintWidth, 44), _ink);
        string hint = _economyNoticeTime > 0 && _mode != CommandMode.Build && !ShowRepair ? _economyNotice : _refused > 0 ? _reason :
            _buildingSelectionCount > 0 && _mode == CommandMode.Normal ? BuildingSelectionHint()
            : _mode == CommandMode.Build ? BuildEconomyHint()
                : _phase == DefensePhase.Preparing ? PreparationHint()
                : $"选中 {_selectedCount}/{_unitCount} · B 建造 · 左键点选 / 拖框选 · Shift 追加 · 右键移动 · 编队 1～9";
        Text(32, size.Y - 37, hint, _refused > 0 || (_tool != null && _cell.HasValue && _placement != CommandResult.Success)
            ? Warning : _lime, _mode == CommandMode.Build ? 13 : 14);
        DrawEconomyHover(size);
    }

    private string BuildEconomyHint()
    {
        if (_tool == null) return _buildPage switch
        {
            0 => "1～9 / 0 选建筑 · E 输电塔 · F 水泵房 · G 仓库 · M 市场 · H 石工坊 · N 银行 · 点击标签切页 · B 返回",
            1 => "工业建筑 · 1～9 或点击卡片选建筑 · 点击标签切页 · B 返回",
            _ => "防御建筑 · 1～7 选建筑 · R 旋转门 · 友军可穿过塔和门，墙体挡路 · B 返回"
        };
        string label = EconomyBuildingName(_tool.Kind);
        string placement = _tool.IsGate ? " · 1×3 · R 旋转" : _tool.IsWatchtower || _tool.IsWall ? " · 1×1" : "";
        if (_tool.AllowsFriendlyPassage) placement += " · 友军可通过";
        if (_cell is not Vector2I cell) return $"{label}{placement} · Esc 退出";
        string result = _placement == CommandResult.Success ? "左键放置" : Reason(_placement, _tool.Kind);
        if (_tool.IsGate || _tool.IsWatchtower || _tool.IsWall)
            return $"{label}{placement} · {result}{CollectionLossHint(cell)}";
        if (_placement == CommandResult.TentTooDeep) return result;
        if (_placement is CommandResult.NeedsWood or CommandResult.NeedsMineral or CommandResult.NeedsGrass) return result;
        if (_tool.Kind == BuildingKind.Fisher && _placement is CommandResult.NeedsWater or CommandResult.BadTerrain)
            return Reason(CommandResult.NeedsWater);
        if (_tool.Kind == BuildingKind.Relay)
        {
            int radius = _economyWorld.Rules.PowerGrid.Radius(_tool.Kind);
            string connection = _economyWorld.IsPowered(cell) ? "已在网内" : "未接网";
            return $"输电塔{placement} · 半径 {radius} 格 · {connection} · {result}{CollectionLossHint(cell)}";
        }
        if (_tool.Kind == BuildingKind.Warehouse)
            return $"仓库 · {WarehouseRangeLabel()} 双方增产 {EconomyRules.WarehouseBonusPercent}%（不叠加） · 本方材料 +{EconomyRules.WarehouseStorage} / 金币 +{EconomyRules.WarehouseStorage * EconomyRules.GoldStorageFactor} · {result}{CollectionLossHint(cell)}";
        if (_tool.Kind == BuildingKind.Market)
            return $"市场 · {MarketRangeLabel()} · 双方住宅节粮 20% · {MarketRequirementHint()} · {result}{CollectionLossHint(cell)}";
        if (_tool.Kind == BuildingKind.StoneWorkshop)
            return $"石工坊 · {SpacingHint(_tool.Kind)} · {result}{CollectionLossHint(cell)}";
        if (_tool.Kind == BuildingKind.Bank)
        {
            return $"银行 · {BankRangeLabel()} · 新覆盖 {BankImpact(cell, true)} · {BankRequirementHint()} · {result}{CollectionLossHint(cell)}";
        }
        if (EconomyRules.IsHousing(_tool.Kind))
        {
            var rule = EconomyRules.Building(_tool.Kind);
            int food = _economyWorld.PlacementCost(_economyPlayer, rule, cell).Food;
            string effects = food < rule.Cost.Food ? $" · 市场食物 {rule.Cost.Food}→{food}" : "";
            if (_economyWorld.HasBankBonus(_economyPlayer, cell))
                effects += $" · 银行每轮 +{EconomyRules.BankGoldPerHome(_tool.Kind)}金";
            return $"{label}{effects} · {result}{CollectionLossHint(cell)}";
        }
        if (_tool.Kind == BuildingKind.OilPlatform)
        {
            var oilYield = _economyWorld.HarvestPreview(_tool.Kind, cell);
            return $"油井 · 必须完整覆盖2×2油田 · 预计油+{oilYield.Oil}/30秒 · {result}{CollectionLossHint(cell)}";
        }
        if (ResourceCollection.Radius(_tool.Kind) == 0)
            return $"{label}{placement} · {SpacingHint(_tool.Kind)} · {result}{CollectionLossHint(cell)} · Esc 退出";
        var harvest = _economyWorld.HarvestPreview(_tool.Kind, cell);
        string estimate = harvest == default ? "无产出" : HarvestLabel(harvest);
        string boost = _economyWorld.HasWarehouseBonus(_tool.Kind, cell) ? "（含仓库加成）" : "";
        return $"{label} · 预计 {estimate}{CycleHint(_tool.Kind)}{boost} · {result}{CollectionLossHint(cell)} · {SpacingHint(_tool.Kind)}";
    }

    private string CollectionLossHint(Vector2I origin)
    {
        if (_placement != CommandResult.Success) return string.Empty;
        int farmLoss = _economyWorld.CoveredFoodLoss(BuildingKind.Farm, origin, _tool.Size, _tool);
        int hunterLoss = _economyWorld.CoveredFoodLoss(BuildingKind.Hunter, origin, _tool.Size, _tool);
        string farm = farmLoss > 0 ? $" · 农场食物 -{farmLoss}" : string.Empty;
        string hunter = hunterLoss > 0 ? $" · 猎人小屋食物 -{hunterLoss}" : string.Empty;
        return farm + hunter;
    }

    private static string CycleHint(BuildingKind kind) =>
        EconomyRules.IsTimedCollector(kind)
            ? $" / {EconomyRules.HarvestPeriod / UnitWorld.TicksPerSecond}秒" : string.Empty;

    private void DrawEconomyHover(Vector2 size)
    {
        if (_cell is not Vector2I cell || !TestMap.Contains(cell)) return;
        Terrain terrain = _economyWorld.TerrainAt(cell);
        string details = terrain switch
        {
            Terrain.Forest => "森林 · 阻挡通行 · 不可建 · 伐木/猎人小屋可采",
            Terrain.Stone => "石矿 · 可通行 · 不可建 · 每格0.5石",
            Terrain.Iron => "铁矿 · 可通行 · 不可建 · 每格0.5铁",
            Terrain.Gold => "金矿 · 可通行 · 不可建 · 采石场每格+10金",
            Terrain.Oil => "油田 · 可通行 · 仅限完整覆盖 2×2 的油井",
            Terrain.Dirt => "泥地 · 可通行 · 可建 · 猎人小屋每格+0.16食",
            Terrain.Rock => "普通岩石 · 阻挡通行 · 不可建",
            Terrain.Water => "水面 · 不可建 · 水泵房每格 +0.66 食物",
            Terrain.Bridge => "桥面 · 可通行 · 不可建",
            _ => "草地 · 可通行 · 猎人小屋/农场可采食"
        };
        if (_building != null) details = EconomyBuildingName(_building.Definition.Kind) + " · 建筑占地";
        float x = size.X - 318;
        float y = size.Y - 64;
        DrawRect(new Rect2(x, y, 300, 44), _ink);
        string grid = _economyWorld.IsPowered(cell) ? "电网覆盖" : "电网外";
        Text(x + 10, y + 17, $"格 {cell} · {grid}", _muted, 10);
        Text(x + 10, y + 35, details, _white, 12);
    }

    private static string SpacingHint(BuildingKind kind) => kind switch
    {
        BuildingKind.Tent or BuildingKind.Cottage or BuildingKind.StoneHouse => "横竖可贴建两排，长度不限",
        BuildingKind.Wall or BuildingKind.StoneWall => "墙可相连，最多邻接5面",
        BuildingKind.Mill or BuildingKind.AdvancedMill => "各级太阳能站间隔4格",
        BuildingKind.Relay => "输电塔间隔4格",
        BuildingKind.Warehouse => $"仓库间隔{EconomyRules.WarehouseMargin}格 · 共享范围增产{EconomyRules.WarehouseBonusPercent}%",
        BuildingKind.StoneWorkshop or BuildingKind.Foundry => "每人限一座，完工后不能拆除",
        BuildingKind.Bank => $"银行间隔{EconomyRules.BankMargin}格 · 覆盖住宅增税",
        BuildingKind.Barracks or BuildingKind.EngineeringCenter => "四边留12个侧向空格",
        BuildingKind.Fisher => "岸边草地 · 同类范围不重叠",
        BuildingKind.Farm or BuildingKind.AdvancedFarm => "中心2×2草地不产食 · 外沿可建 · 墙和输电塔可贴中心",
        BuildingKind.Sawmill => "紧邻森林 · 斜角不算 · 同类范围不重叠",
        BuildingKind.Quarry or BuildingKind.AdvancedQuarry => "紧邻石/铁/金矿 · 斜角不算 · 同类范围不重叠",
        BuildingKind.Hunter => "草地/泥地/森林 · 同类范围不重叠",
        _ => "建筑间留1格（含斜角）"
    };

    private static string CollectionSource(BuildingKind kind) => kind switch
    {
        BuildingKind.Sawmill => "林地",
        BuildingKind.Hunter => "草地/泥地/森林",
        BuildingKind.Fisher => "岸边草地",
        BuildingKind.Quarry or BuildingKind.AdvancedQuarry => "石/铁/金矿",
        BuildingKind.Farm or BuildingKind.AdvancedFarm => "草地",
        _ => "无资源"
    };

    private static string WarehouseRangeLabel()
    {
        const int width = EconomyRules.WarehouseSize + 2 * EconomyRules.WarehouseRadius;
        return $"{width}×{width}";
    }

    private static string MarketRangeLabel()
    {
        const int width = EconomyRules.MarketSize + 2 * EconomyRules.MarketRadius;
        return $"{width}×{width}";
    }

    private string BankImpact(Vector2I origin, bool onlyNew)
    {
        var one = _economyWorld.BankCoverage(1, origin, onlyNew);
        if (LocalPlayer == 0) return $"{one.Tents} 座住宅，每轮 +{one.Gold} 金";
        var two = _economyWorld.BankCoverage(2, origin, onlyNew);
        return $"P1 {one.Tents} 座 +{one.Gold} 金，P2 {two.Tents} 座 +{two.Gold} 金";
    }

    private static string BankRangeLabel() => $"{EconomyRules.BankSize + 2 * EconomyRules.BankRadius}×{EconomyRules.BankSize + 2 * EconomyRules.BankRadius}";

    private string MarketRequirementHint() =>
        _economy.MarketCount < EconomyRules.MarketLimit
            ? $"人口 {_economy.Population}/{_economy.MarketPopulationRequired}"
            : $"人口 {_economy.Population}";

    private string BankRequirementHint() =>
        _economy.BankCount < EconomyRules.BankLimit
            ? $"人口 {_economy.Population}/{_economy.BankPopulationRequired}"
            : $"人口 {_economy.Population}";

    private static string HarvestLabel(Harvest harvest)
    {
        var parts = new List<string>();
        if (harvest.Wood > 0) parts.Add($"木+{harvest.Wood}");
        if (harvest.Stone > 0) parts.Add($"石+{harvest.Stone}");
        if (harvest.Iron > 0) parts.Add($"铁+{harvest.Iron}");
        if (harvest.Gold > 0) parts.Add($"金+{harvest.Gold}");
        if (harvest.Food > 0) parts.Add($"食+{harvest.Food}");
        if (harvest.Oil > 0) parts.Add($"油+{harvest.Oil}");
        return string.Join("  ", parts) + (harvest.Food > 0 ? " 供给" : string.Empty);
    }

    private string PreparationHint()
    {
        bool first = _wave == 1 && _seconds == 0;
        string timing = first ? "首波待命" : $"下一波准备 {_seconds}s";
        string wave = $"{timing} · {WaveFront}来袭 × {_waveSize}";
        if (LocalPlayer == 0) return wave + (first ? " · Enter 开战" : " · Enter 提前开战");
        string ready = $"P1 {((_readyMask & 1) != 0 ? "已确认" : "未确认")} · P2 {((_readyMask & 2) != 0 ? "已确认" : "未确认")}";
        return $"{wave} · {ready} · Enter 确认开战";
    }

    private void DrawResourcePanel(Vector2 size)
    {
        float panelWidth = Mathf.Min(size.X - 36, 1116);
        float x = (size.X - panelWidth) / 2;
        DrawRect(new Rect2(x, 16, panelWidth, 86), _ink);
        Text(x + 16, 40, $"营地经济  P{_economyPlayer}", _lime, 15);
        int elapsed = _economyWorld.Tick / UnitWorld.TicksPerSecond;
        Text(x + 112, 40, $"{elapsed / 60:00}:{elapsed % 60:00}", _white, 12);
        string baseStatus = LocalPlayer == 0 ? $"基地 {_health}" : $"P1/P2 {_health}/{_secondHealth}";
        string waveStatus = _phase == DefensePhase.Preparing
            ? _wave == 1 && _seconds == 0 ? "首波待命" : $"准备 {_seconds}s"
            : _assaultBlocked ? "进攻受阻" : $"剩余 {_zombies}";
        Text(x + 16, 63, $"第 {_wave}/5 波 · {waveStatus}", _white, 12);
        Text(x + 16, 85, baseStatus, _muted, 12);
        var values = new (string Name, int Value, int Cap, string Rate, Color Color)[]
        {
            ("金币", _economy.Gold, _economy.GoldCap,
                $"净税收 {_economy.GoldRate:+#;-#;0}" + (_economy.MineGoldRate > 0 ? $"  金矿 +{_economy.MineGoldRate}" : ""), _lime),
            ("木材", _economy.Wood, _economy.Capacity, Rate(_economy.WoodRate, EconomyRules.HarvestPeriod, _economy.WoodUpkeep), new Color("d9b477")),
            ("石材", _economy.Stone, _economy.Capacity, Rate(_economy.StoneRate, EconomyRules.HarvestPeriod), new Color("b9c9cf")),
            ("铁矿", _economy.Iron, _economy.Capacity, Rate(_economy.IronRate, EconomyRules.HarvestPeriod), new Color("e9a28b")),
            ("石油", _economy.Oil, _economy.Capacity, Rate(_economy.OilRate, EconomyRules.HarvestPeriod, _economy.OilUpkeep), new Color("b6a6e5"))
        };
        float start = x + 164;
        float cellWidth = (panelWidth - 386) / values.Length;
        for (int i = 0; i < values.Length; i++)
        {
            var item = values[i];
            float left = start + i * cellWidth;
            Text(left, 40, item.Name, _muted, 13);
            string capacity = $"{item.Value}/{item.Cap}" + (item.Value > item.Cap ? " 超额" : string.Empty);
            Text(left, 66, capacity, item.Value > item.Cap ? Warning : item.Color, capacity.Length > 13 ? 15 : 18);
            Text(left, 85, item.Rate, item.Rate.Contains('-') ? Warning : _muted, 11);
        }
        float statusX = x + panelWidth - 208;
        Text(statusX, 40, $"工人  {_economy.Workers}   食物  {_economy.Food}", _white, 13);
        Text(statusX, 62, $"电力余量  {_economy.Energy}   断电 {_unpoweredBuildings}   人口 {_economy.Population}",
            _unpoweredBuildings > 0 ? Warning : _white, 12);
        int untilSettlement = Math.Max(1, (EconomyRules.Period - _economyWorld.Tick % EconomyRules.Period + UnitWorld.TicksPerSecond - 1) / UnitWorld.TicksPerSecond);
        string market = _economy.MarketCount > 0 ? $"市场 {_economy.ActiveMarkets}/{_economy.MarketCount} " : "";
        string saved = _economy.MarketFoodSaved > 0 ? $"节粮{_economy.MarketFoodSaved} " : "";
        string bank = _economy.BankCount > 0 || _economy.BankGoldBonus > 0 ? $"银行 +{_economy.BankGoldBonus}金  " : "";
        Text(statusX, 83, $"{market}{saved}{bank}结算 {untilSettlement}s", _lime, 10);
    }

    private static string Rate(int rate, int period, int reserved = 0) =>
        $"{rate:+#;-#;0}/{period / UnitWorld.TicksPerSecond}秒" + (reserved > 0 ? $" · 预留{reserved}" : "");

    private void DrawEconomyBuilding(Vector2 size)
    {
        _productionButtons.Clear();
        if (_economyBuilding == null) return;
        float x = 18, y = 116, width = Mathf.Min(size.X - 36, 540);
        DrawRect(new Rect2(x, y, width, 158), _ink);
        var b = _economyBuilding;
        var kind = b.Definition.Kind;
        var rule = EconomyRules.Building(kind);
        var cost = _economyWorld.PlacementCost(b.OwnerId, rule, b.Origin);
        bool stopped = b.Infected || !b.Powered || b.Paused;
        string state = b.Infected ? b.Powered ? "感染停产" : "感染停产 · 断电" :
            !b.Powered ? b.Complete ? "断电" : "断电停工" :
            b.Complete ? "运行中" : b.Clearing ? b.Paused ? "让位暂停" : "部队让位" : b.Paused ? "施工暂停" : "施工中";
        Text(x + 14, y + 24, $"{EconomyBuildingName(kind)}   {state}", stopped ? Warning : _lime, 16);
        if (kind is BuildingKind.Headquarters or BuildingKind.Relay)
            Text(x + width - 145, y + 24, $"供电半径 {_economyWorld.Rules.PowerGrid.Radius(kind)}", _muted, 11);
        if (kind == BuildingKind.Warehouse)
            Text(x + width - 150, y + 24, $"P{b.OwnerId} 仓库 · {WarehouseRangeLabel()}", _muted, 11);
        if (ResourceCollection.Radius(kind) > 0 || kind == BuildingKind.OilPlatform)
        {
            string status = b.Infected ? "停产前" : !b.Powered ? "断电前" : b.Complete ? "产出" : "预计";
            var effective = b.Complete ? _economyWorld.NetDelivery(b) : _economyWorld.EffectiveHarvest(b);
            string harvest = effective == default ? kind == BuildingKind.OilPlatform ? "净产油 0" : kind == BuildingKind.Sawmill ? "净产木 0" : "食物 0" : HarvestLabel(effective);
            if (_economyWorld.HasWarehouseBonus(kind, b.Origin))
                harvest += $" · 仓库+{EconomyRules.WarehouseBonusPercent}%";
            Text(x + 245, y + 24, $"{status}  {harvest}", stopped ? _muted : _lime, 14);
        }
        if (EconomyRules.IsTimedCollector(kind) && b.Complete)
        {
            int remaining = Math.Max(0, EconomyRules.HarvestPeriod - b.HarvestTicks);
            int seconds = (remaining + UnitWorld.TicksPerSecond - 1) / UnitWorld.TicksPerSecond;
            string timer = (b.Infected || !b.Powered ? "暂停 · 剩余 " : "下次收获 ") + $"{seconds} 秒";
            Text(x + 14, y + 86, timer, b.Powered && !b.Infected ? _lime : Warning, 12);
        }
        if (!b.Complete)
        {
            int pct = b.Definition.BuildTicks == 0 ? 0 : 100 * b.ProgressTicks / b.Definition.BuildTicks;
            Text(x + 14, y + 48, $"进度 {pct}%   生命 {b.Health}/{b.Definition.MaxHealth}   防线 {rule.Defense}", _white, 12);
            DrawRect(new Rect2(x + 14, y + 59, 210, 6), new Color("344641"));
            DrawRect(new Rect2(x + 14, y + 59, 210 * pct / 100f, 6), stopped ? Warning : _lime);
            Text(x + 14, y + 80, $"建造费 {PriceLabel(cost)}", _muted, 11);
            Text(x + 14, y + 98, ConstructionHint(b), b.Clearing || !b.Powered ? Warning : _muted, 11);
        }
        else
        {
            Text(x + 14, y + 47, $"生命 {b.Health}/{b.Definition.MaxHealth}   防线 {rule.Defense}   建造费 {PriceLabel(cost)}", _white, 11);
            string yield = YieldLabel(rule);
            if (b.Definition.IsGate || b.Definition.IsWatchtower)
                yield = "友军可通过 · 阻挡感染者 · 无需接入电网";
            if (b.Definition.IsWatchtower)
                yield = $"驻军 {_economyWorld.GarrisonCount(b)}/4 · 射程 +{UnitWorld.TowerBonus(kind)} 格 · 选中远程步兵后右键哨塔";
            if (EconomyRules.IsHousing(kind))
            {
                if (cost.Food < rule.Cost.Food) yield += $" · 市场节粮 {rule.Cost.Food - cost.Food}";
                if (b.Powered && !b.Infected && _economyWorld.HasBankBonus(b.OwnerId, b.Origin))
                    yield += $" · 银行 +{EconomyRules.BankGoldPerHome(kind)}金/轮";
            }
            if (kind == BuildingKind.Bank) yield = $"住宅税收 +{EconomyRules.BankBonusPercent}% · {BankRangeLabel()} · 重叠范围只计一次";
            if (kind is BuildingKind.StoneWorkshop or BuildingKind.Foundry) yield += " · 每人限一座，完工后不可拆除";
            if (kind == BuildingKind.PowerPlant) yield += $" · 每轮消耗 {EconomyRules.PowerPlantWood} 木";
            string buildingStatus = b.Infected
                ? b.Powered ? "防线被击穿 · 清除附近感染者后消毒复产" : "防线被击穿 · 清除附近感染者、消毒并恢复供电后复产"
                : !b.Powered ? "电网断开 · 检查输电塔是否被毁或感染，接网后自动恢复" : yield;
            Text(x + 14, y + 64, buildingStatus,
                b.Infected || !b.Powered ? Warning : _muted, 11);
            if (kind == BuildingKind.Market)
            {
                var account = b.OwnerId == _economyPlayer ? _economy : _economyWorld.Economy(b.OwnerId);
                string status = b.Infected || !b.Powered
                    ? "交易、溢出自动出售和节粮暂停"
                    : $"P{b.OwnerId} 运行 {account.ActiveMarkets}/{account.MarketCount} · 自动出售超出容量的新产出 · 双方住宅节粮 20%";
                Text(x + 14, y + 80, status, b.Infected || !b.Powered ? Warning : _lime, 11);
                if (b.OwnerId != _economyPlayer)
                    Text(x + 14, y + 116, "队友市场 · 仅所有者可交易", _muted, 11);
                else if (b.Infected)
                    DrawProductionButtons(x + 14, y + 102, width - 28, b);
                else if (b.Powered)
                    DrawMarketTradeButtons(x + 14, y + 88, width - 28);
                return;
            }
            if (kind == BuildingKind.Bank)
            {
                string status = b.Infected || !b.Powered
                    ? "增税暂停"
                    : $"本行覆盖 {BankImpact(b.Origin, false)}";
                Text(x + 14, y + 86, status, b.Infected || !b.Powered ? Warning : _lime, 12);
                if (b.Infected && b.OwnerId == _economyPlayer)
                    DrawProductionButtons(x + 14, y + 102, width - 28, b);
                else if (LocalPlayer != 0)
                    Text(x + 14, y + 116, "税金归各自的住宅主人", _muted, 11);
                return;
            }
            if (b.Upgrading)
            {
                BuildingKind? target = EconomyRules.UpgradeTarget(kind);
                int total = target.HasValue ? Math.Max(1, EconomyRules.Building(target.Value).Definition.BuildTicks) : 1;
                int percent = Math.Clamp(100 * b.UpgradeTicks / total, 0, 100);
                int seconds = (total - b.UpgradeTicks + UnitWorld.TicksPerSecond - 1) / UnitWorld.TicksPerSecond;
                string phase = stopped ? "升级暂停" : "升级";
                Text(x + (EconomyRules.IsTimedCollector(kind) ? 156 : 14), y + 86,
                    $"{phase} · {EconomyBuildingName(target.Value)} {percent}% · 剩余 {seconds} 秒", stopped ? Warning : _lime, 11);
                if (b.OwnerId == _economyPlayer)
                {
                    if (b.Infected) DrawProductionButtons(x + 14, y + 102, 190, b);
                    float cancelX = b.Infected ? x + 214 : x + 14;
                    var cancelUpgrade = new Rect2(cancelX, y + 102, 190, 34);
                    _productionButtons.Add((cancelUpgrade, ProductionAction.CancelUpgrade, default));
                    DrawRect(cancelUpgrade, new Color("594238"));
                    Text(cancelUpgrade.Position.X + 8, cancelUpgrade.Position.Y + 22, "取消升级", _white, 12);
                }
                else Text(x + 14, y + 116, "队友建筑 · 升级由所有者管理", _muted, 11);
                return;
            }
            var current = b.Jobs.Count == 0 ? null : EconomyRules.Item(b.Jobs[0]);
            int progress = current == null ? 0 : Math.Clamp(100 * b.WorkTicks / Math.Max(1, current.Ticks), 0, 100);
            string queue = b.Jobs.Count == 0 ? "队列空闲" : $"队列 {b.Jobs.Count}/{EconomyRules.QueueLimit}   {ProductName(b.Jobs[0])}   进度 {progress}%";
            bool blocked = current != null && (stopped || progress == 100);
            if (blocked) queue += stopped ? " · 已暂停" : " · 出口受阻";
            if (kind is BuildingKind.Barracks or BuildingKind.Workshop or BuildingKind.StoneWorkshop or BuildingKind.Foundry or BuildingKind.EngineeringCenter)
                Text(x + 14, y + 84, queue, blocked ? Warning : _muted, 11);
            if (current != null)
            {
                DrawRect(new Rect2(x + 300, y + 78, 120, 6), new Color("344641"));
                DrawRect(new Rect2(x + 300, y + 78, 120 * progress / 100f, 6), blocked ? Warning : _lime);
            }
            if (b.OwnerId == _economyPlayer)
            {
                if (b.Jobs.Count > 0)
                {
                    var cancel = new Rect2(x + width - 102, y + 72, 88, 24);
                    _productionButtons.Add((cancel, ProductionAction.CancelLast, default));
                    DrawRect(cancel, new Color("4b4237"));
                    Text(cancel.Position.X + 6, cancel.Position.Y + 17, "取消末项", _white, 11);
                }
                DrawProductionButtons(x + 14, y + 102, width - 28, b);
                if (!b.Infected && !b.Upgrading && EconomyRules.UpgradeTarget(kind) is BuildingKind upgradeTarget)
                    DrawUpgradeButton(x + 14, y + 102, width - 28, b, upgradeTarget);
            }
            else Text(x + 14, y + 118, "队友建筑 · 仅所有者可管理", _muted, 11);
        }
        if (kind == BuildingKind.Warehouse)
        {
            string storage = $"P{b.OwnerId} 材料上限 +{EconomyRules.WarehouseStorage} · 金币上限 +{EconomyRules.WarehouseStorage * EconomyRules.GoldStorageFactor}";
            string warehouseState = b.Infected ? "扩容和增产暂停，超额库存仍可使用"
                : !b.Complete ? $"完工后 {storage}"
                : !b.Powered ? $"{storage} · 断电保留容量，暂停增产"
                : $"{storage} · 双方采集 +{EconomyRules.WarehouseBonusPercent}%（不叠加）";
            Text(x + 14, y + (b.Complete ? 87 : 120), warehouseState, b.Infected || !b.Powered ? Warning : _lime, 12);
        }
    }

    private void DrawMarketTradeButtons(float x, float y, float width)
    {
        ReadOnlySpan<Product> goods = [Product.Wood, Product.Stone, Product.Iron, Product.Oil];
        float gap = 5;
        float buttonWidth = (width - gap * (goods.Length - 1)) / goods.Length;
        for (int actionRow = 0; actionRow < 2; actionRow++)
        {
            var action = actionRow == 0 ? ProductionAction.Buy : ProductionAction.Sell;
            for (int i = 0; i < goods.Length; i++)
            {
                var product = goods[i];
                int price = EconomyRules.MarketPrice(_economy.ActiveMarkets, product, action);
                bool enabled = _economyWorld.CheckProduction(_economyPlayer, _economyBuildingId, action, product) == CommandResult.Success;
                float bx = x + i * (buttonWidth + gap);
                float by = y + actionRow * 27;
                var rect = new Rect2(bx, by, buttonWidth, 24);
                _productionButtons.Add((rect, action, product));
                DrawRect(rect, !enabled ? new Color("292f30") : actionRow == 0 ? new Color("354b45") : new Color("4b4237"));
                string verb = actionRow == 0 ? "买" : "卖";
                Text(bx + 4, by + 16, $"{verb} {ProductName(product)} ×5", enabled ? _white : _muted, 10);
                Text(bx + buttonWidth - 51, by + 16, $"{price}金", !enabled ? _muted : actionRow == 0 ? new Color("e2c777") : _lime, 10);
            }
        }
    }

    private string ConstructionHint(Building building)
    {
        if (building.OwnerId != _economyPlayer) return "队友工地 · 仅所有者可管理";
        if (building.Clearing) return building.Paused
            ? "让位已暂停 · Space 继续 · X 取消退款"
            : "等待部队让位 · 不会堵住唯一出口";
        if (!building.Definition.IsWall && !building.Powered)
            return "断电，施工暂停 · 等待输电塔或恢复接网";
        return building.Paused ? "已暂停 · Space 继续 · X 取消并退款" : "Space 暂停施工 · X 取消并退款";
    }

    private void DrawProductionButtons(float x, float y, float width, Building building)
    {
        if (building.Infected)
        {
            var rect = new Rect2(x, y, Mathf.Min(width, 190), 34);
            _productionButtons.Add((rect, ProductionAction.Disinfect, default));
            DrawRect(rect, new Color("6a3b34"));
            int fee = EconomyRules.DisinfectionFee(building.Definition.Kind);
            Text(rect.Position.X + 8, rect.Position.Y + 22, $"消毒  {fee} 金", _white, 12);
            return;
        }
        var products = EconomyRules.ProductsFor(building.Definition.Kind);
        if (products.Length == 0) return;
        bool heavy = building.Definition.Kind == BuildingKind.EngineeringCenter;
        bool research = EconomyRules.Item(products[0]).Unit == null;
        int columns = heavy ? 2 : Math.Min(4, products.Length);
        float each = (width + 4) / columns;
        for (int i = 0; i < products.Length; i++)
        {
            var product = products[i];
            var item = EconomyRules.Item(product);
            bool learned = research && _economy.Unlocked(product);
            bool queued = research && building.Jobs.Contains(product);
            bool locked = (research || !_economyWorld.FreeBuild) && item.Requires is Product tech && !_economy.Unlocked(tech);
            bool unavailable = locked || !building.Powered;
            var rect = new Rect2(x + i % columns * each, y + i / columns * 26, each - 4, research || heavy ? 23 : 36);
            _productionButtons.Add((rect, ProductionAction.Queue, product));
            DrawRect(rect, learned || queued || unavailable ? new Color("273235") : new Color("304343"));
            float left = rect.Position.X + 5, top = rect.Position.Y;
            int seconds = item.Ticks / UnitWorld.TicksPerSecond;
            if (research)
            {
                string state = learned ? "已完成" : queued ? "已排队" :
                    CapacityHint(item.Cost).Length > 0 ? $"{item.Cost.Gold}金 需扩仓" :
                    $"{item.Cost.Gold}金 {seconds}秒";
                Text(left, top + 16, $"{ProductName(product)}  {state}", learned ? _lime : queued || unavailable ? _muted : _white, 9);
            }
            else if (_economyWorld.FreeBuild)
                Text(left, top + 16, $"{ProductName(product)} · 免费训练", unavailable ? _muted : _lime, 10);
            else if (heavy)
            {
                string state = locked ? "需研发" : CapacityHint(item.Cost).Length > 0 ? "需扩仓" : $"{seconds}秒";
                Text(left, top + 16, $"{ProductName(product)} {state}   {PriceLabel(item.Cost)}  ·  油-{item.OilUpkeep}/轮",
                    unavailable ? _muted : _white, 9);
            }
            else
            {
                Text(left, top + 14, locked ? $"需 {ProductName(item.Requires.Value)}" : ProductName(product),
                    unavailable ? _muted : _white, 10);
                Text(left, top + 29, $"{PriceLabel(item.Cost)} · {seconds}秒", _muted, 9);
            }
        }
    }

    private void DrawUpgradeButton(float x, float y, float width, Building building, BuildingKind target)
    {
        Price cost = _economyWorld.UpgradeCost(building);
        var result = _economyWorld.CheckProduction(_economyPlayer, building.Id, ProductionAction.Upgrade);
        bool enabled = result == CommandResult.Success;
        var rect = new Rect2(x, y, Mathf.Min(width, 300), 34);
        _productionButtons.Add((rect, ProductionAction.Upgrade, default));
        DrawRect(rect, enabled ? new Color("385348") : new Color("292f30"));
        var definition = EconomyRules.Building(target).Definition;
        Text(rect.Position.X + 6, rect.Position.Y + 13, $"升级为{EconomyBuildingName(target)} · {definition.BuildTicks / (float)UnitWorld.TicksPerSecond:0.#}秒", enabled ? _white : _muted, 10);
        Text(rect.Position.X + 6, rect.Position.Y + 29, _economyWorld.FreeBuild ? "免费升级" : PriceLabel(cost) + CapacityHint(cost), _muted, 9);
        if (!enabled && width >= 480)
            Text(rect.End.X + 12, rect.Position.Y + 21, Reason(result, target), Warning, 10);
    }

    private int EconomyColumns => _buildPage switch { 0 => 8, 1 => 5, _ => 4 };

    private void DrawEconomyBar()
    {
        if (_buildingSelectionCount > 0 && _mode == CommandMode.Normal)
        {
            DrawBuildingSelectionBar();
            return;
        }
        if (_mode != CommandMode.Build)
        {
            var actionBar = CommandBar;
            DrawRect(actionBar, _ink);
            Text(actionBar.Position.X + 12, actionBar.Position.Y + 29, $"选中 {_selectedCount}/{_unitCount}", _white, 13);
            float actionWidth = 432f / Actions.Length;
            for (int i = 0; i < Actions.Length; i++)
            {
                float left = actionBar.Position.X + 120 + i * actionWidth;
                bool active = (i == 0 && _mode == CommandMode.ForceMove) || (i == 1 && _mode == CommandMode.AttackMove)
                    || (i == 3 && _holding && !_mixed);
                var rect = new Rect2(left + 2, actionBar.Position.Y + 4, actionWidth - 5, 40);
                DrawRect(rect, active ? _lime : new Color("304343"));
                Text(left + 9, actionBar.Position.Y + 30, Actions[i].Key, active ? _ink : _lime, 14);
                Text(left + 31, actionBar.Position.Y + 30, Actions[i].Label, active ? _ink : _white, 12);
            }
            return;
        }
        var buildBar = CommandBar;
        DrawRect(buildBar, _ink);
        var firstTab = new Rect2(buildBar.Position.X + 4, buildBar.Position.Y + 3, 100, 16);
        var secondTab = new Rect2(buildBar.Position.X + 106, buildBar.Position.Y + 3, 100, 16);
        var thirdTab = new Rect2(buildBar.Position.X + 208, buildBar.Position.Y + 3, 100, 16);
        DrawRect(firstTab, _buildPage == 0 ? _lime : new Color("304343"));
        DrawRect(secondTab, _buildPage == 1 ? _lime : new Color("304343"));
        DrawRect(thirdTab, _buildPage == 2 ? _lime : new Color("304343"));
        Text(firstTab.Position.X + 8, firstTab.Position.Y + 12, "基础建筑", _buildPage == 0 ? _ink : _white, 10);
        Text(secondTab.Position.X + 8, secondTab.Position.Y + 12, "工业建筑", _buildPage == 1 ? _ink : _white, 10);
        Text(thirdTab.Position.X + 8, thirdTab.Position.Y + 12, "防御建筑", _buildPage == 2 ? _ink : _white, 10);
        float slotWidth = buildBar.Size.X / EconomyColumns;
        int firstSlot = _buildPage switch { 0 => 1, 1 => 17, _ => 33 };
        int lastSlot = _buildPage switch { 0 => 16, 1 => 25, _ => 39 };
        for (int slot = firstSlot; slot <= lastSlot; slot++)
        {
            var kind = EconomyTool(slot);
            var data = EconomyRules.Building(kind);
            int index = slot - firstSlot;
            int column = index % EconomyColumns;
            int row = index / EconomyColumns;
            var rect = new Rect2(buildBar.Position.X + column * slotWidth + 2,
                buildBar.Position.Y + 21 + row * 56, slotWidth - 4, 53);
            bool active = _tool?.Kind == kind;
            DrawRect(rect, active ? _lime : new Color("304343"));
            int keySlot = _buildPage == 0 ? slot : index + 1;
            string key = keySlot switch { 10 => "0", 11 => "E", 12 => "F", 13 => "G", 14 => "M", 15 => "H", 16 => "N", _ => keySlot.ToString() };
            Text(rect.Position.X + 8, rect.Position.Y + 18, $"{key}  {EconomyButtonName(kind)}", active ? _ink : _white, 11);
            Text(rect.Position.X + 88, rect.Position.Y + 18, $"{data.Definition.BuildTicks / (float)UnitWorld.TicksPerSecond:0.#}秒", active ? _ink : _muted, 9);
            var price = active && _cell is Vector2I site ? _economyWorld.PlacementCost(_economyPlayer, data, site) : data.Cost;
            Text(rect.Position.X + 9, rect.Position.Y + 35, PriceLabel(price), active ? _ink : _muted, 8);
            int range = ResourceCollection.Width(kind);
            string requirement = _economyWorld.FreeBuild ? "免费建造 · 仍需合法选址" :
                CapacityHint(price).Length > 0 ? "需先扩建仓库" : data.Requires is Product required && !_economy.Unlocked(required)
                ? $"需 {ProductName(required)}"
                : kind is BuildingKind.WoodGate or BuildingKind.StoneGate ? "1×3 · R旋转 · 友军可通过"
                : kind is BuildingKind.WoodWatchtower or BuildingKind.StoneWatchtower ? $"驻军 4 人 · 射程 +{UnitWorld.TowerBonus(kind)}"
                : kind == BuildingKind.Farm ? $"{range}×{range} · 草地+2 · 基础上限64"
                : kind == BuildingKind.OilPlatform ? "2×2油田 · +10油/30秒"
                : EconomyRules.IsTimedCollector(kind) ? $"{CollectionSource(kind)} · {range}×{range} · {EconomyRules.HarvestPeriod / UnitWorld.TicksPerSecond}秒"
                : kind == BuildingKind.Warehouse ? $"{WarehouseRangeLabel()} · 增产 {EconomyRules.WarehouseBonusPercent}%"
                : kind == BuildingKind.Market ? $"{MarketRangeLabel()} · 住宅节粮 · {_economy.MarketCount}/{EconomyRules.MarketLimit}"
                : kind == BuildingKind.Bank ? $"{BankRangeLabel()} · 住宅+{EconomyRules.BankBonusPercent}%金 · {_economy.BankCount}/{EconomyRules.BankLimit}"
                : kind == BuildingKind.StoneWorkshop ? $"研发工业 · 维护{-data.GoldChange}金"
                : kind == BuildingKind.Cottage || kind == BuildingKind.StoneHouse ? $"租金 {data.GoldChange:+#;-#}金/轮 · 住宅"
                : kind == BuildingKind.AdvancedFarm ? $"{range}×{range} · 草地+4 · 基础上限128"
                : kind == BuildingKind.PowerPlant ? "产电160 · 消耗10木/轮"
                : kind == BuildingKind.Foundry ? "解锁进阶工业设施"
                : kind == BuildingKind.EngineeringCenter ? "生产重装单位"
                : kind == BuildingKind.Relay ? $"半径 {_economyWorld.Rules.PowerGrid.Radius(kind)} · 接力扩网"
                : range > 0 ? $"{CollectionSource(kind)} · {range}×{range} 格" : YieldLabel(data);
            Text(rect.Position.X + 8, rect.Position.Y + 50, requirement, active ? _ink : _muted, 9);
        }
    }

    private void DrawBuildingSelectionBar()
    {
        var bar = BuildingSelectionBar;
        var delete = BuildingDeleteButton(bar);
        var build = BuildingBuildButton(bar);
        DrawRect(bar, _ink);
        float countSize = bar.Size.X < 440 ? 9 : 12;
        if (ShowCrew)
        {
            var crew = CrewButton(bar);
            DrawRect(crew, new Color("304343"));
            Text(crew.Position.X + 6, bar.Position.Y + 29,
                $"G 驻军 {_economyWorld.GarrisonCount(_economyBuilding)}/4", _lime, (int)(bar.Size.X < 440 ? 8 : 11));
        }
        else Text(bar.Position.X + 12, bar.Position.Y + 29,
            $"建筑 {_buildingSelectionCount} · 可拆 {_buildingRemovableCount}", _white, (int)countSize);
        bool enabled = _buildingRemovableCount > 0;
        Color fill = _buildingSelectionConfirming ? new Color("b8443e") :
            enabled ? new Color("304343") : new Color("24302f");
        Color edge = _buildingSelectionConfirming ? Warning : enabled ? _lime : _muted;
        DrawRect(delete, fill);
        DrawRect(delete, edge, false, _buildingSelectionConfirming ? 2 : 1);
        string deleteLabel = _buildingSelectionConfirming
            ? "再次 Delete / 点击确认"
            : enabled ? "Delete 拆除 / 取消施工" : "Delete 无可拆建筑";
        Text(delete.Position.X + 8, delete.Position.Y + delete.Size.Y * 0.66f, deleteLabel,
            enabled ? _white : _muted, (int)(bar.Size.X < 440 ? 8 : 11));
        if (ShowRepair)
        {
            var repair = BuildingUpgradeButton(bar);
            bool ready = _economyWorld.CheckManagement(_economyPlayer, _economyBuilding, BuildAction.Repair) == CommandResult.Success;
            DrawRect(repair, ready ? new Color("385348") : new Color("24302f"));
            DrawRect(repair, ready ? _lime : _muted, false, 1);
            Text(repair.Position.X + 8, bar.Position.Y + 29, "R 维修", ready ? _white : _muted, (int)countSize);
        }
        else if (HasBuildingUpgradeButton)
        {
            var upgrade = BuildingUpgradeButton(bar);
            bool canUpgrade = CanUpgradeBuildingSelection;
            DrawRect(upgrade, canUpgrade ? new Color("385348") : new Color("24302f"));
            DrawRect(upgrade, canUpgrade ? _lime : _muted, false, 1);
            string label = canUpgrade ? $"升级 {_buildingUpgradeCount} 座" : "不可升级";
            Text(upgrade.Position.X + 7, upgrade.Position.Y + upgrade.Size.Y * 0.66f,
                label, canUpgrade ? _white : _muted, (int)(bar.Size.X < 440 ? 8 : 10));
        }
        DrawRect(build, new Color("304343"));
        Text(build.Position.X + 8, build.Position.Y + build.Size.Y * 0.66f, "B 建造", _lime,
            (int)(bar.Size.X < 440 ? 8 : 10));
    }

    private static string YieldLabel(EconomyBuilding building)
    {
        var parts = new List<string>();
        if (building.GoldChange != 0) parts.Add($"金{building.GoldChange:+#;-#}");
        if (building.Food != 0) parts.Add($"食{building.Food:+#;-#}");
        if (building.Energy != 0) parts.Add($"电{building.Energy:+#;-#}");
        if (building.Workers != 0) parts.Add($"工+{building.Workers}");
        if (building.Population != 0) parts.Add($"人+{building.Population}");
        return parts.Count == 0 ? "无周期产出" : string.Join(" ", parts);
    }

    private static string PriceLabel(Price price)
    {
        var parts = new List<string>();
        if (price.Gold > 0) parts.Add($"{price.Gold}金");
        if (price.Wood > 0) parts.Add($"{price.Wood}木");
        if (price.Stone > 0) parts.Add($"{price.Stone}石");
        if (price.Iron > 0) parts.Add($"{price.Iron}铁");
        if (price.Workers > 0) parts.Add($"工{price.Workers}");
        if (price.Food > 0) parts.Add($"粮{price.Food}");
        if (price.Energy > 0) parts.Add($"电{price.Energy}");
        if (price.Oil > 0) parts.Add($"油{price.Oil}");
        return string.Join(" ", parts);
    }

    private string CapacityHint(Price price)
    {
        bool exceeds = price.Gold > _economy.GoldCap || price.Wood > _economy.Capacity || price.Stone > _economy.Capacity ||
            price.Iron > _economy.Capacity || price.Oil > _economy.Capacity;
        return exceeds ? " 需扩仓" : "";
    }

    internal static string EconomyBuildingName(BuildingKind kind) => kind switch
    {
        BuildingKind.Tent => "帐篷", BuildingKind.Hunter => "猎人小屋", BuildingKind.Fisher => "水泵房", BuildingKind.Sawmill => "伐木场",
        BuildingKind.Quarry => "采石场", BuildingKind.Farm => "农场", BuildingKind.Mill => "太阳能发电站",
        BuildingKind.Barracks => "兵营", BuildingKind.Workshop => "木工坊", BuildingKind.Wall => "木墙",
        BuildingKind.StoneWall => "石墙",
        BuildingKind.Tower => "弩塔", BuildingKind.Relay => "输电塔", BuildingKind.Warehouse => "仓库", BuildingKind.Market => "市场",
        BuildingKind.StoneWorkshop => "石工坊", BuildingKind.Bank => "银行",
        BuildingKind.Cottage => "木屋", BuildingKind.StoneHouse => "石屋", BuildingKind.PowerPlant => "发电厂",
        BuildingKind.Foundry => "铸造厂", BuildingKind.AdvancedMill => "高级太阳能发电站", BuildingKind.AdvancedFarm => "高级农场",
        BuildingKind.AdvancedQuarry => "高级采石场", BuildingKind.OilPlatform => "油井", BuildingKind.EngineeringCenter => "工程中心",
        BuildingKind.Headquarters => "指挥中心", BuildingKind.WoodWatchtower => "木哨塔",
        BuildingKind.StoneWatchtower => "石哨塔", BuildingKind.WoodGate => "木门", BuildingKind.StoneGate => "石门", _ => "建筑"
    };

    private static string EconomyButtonName(BuildingKind kind) => kind switch
    {
        BuildingKind.Mill => "太阳能站",
        BuildingKind.AdvancedMill => "高级太阳能站",
        _ => EconomyBuildingName(kind)
    };

    private static string ProductName(Product product) => product switch
    {
        Product.Ranger => "游侠", Product.Soldier => "士兵", Product.Sniper => "狙击手",
        Product.Farms => "农场技术", Product.Snipers => "狙击技术", Product.Ballista => "弩塔技术",
        Product.Markets => "市场技术", Product.StoneWorkshops => "石工坊技术", Product.Banks => "银行技术",
        Product.Cottages => "木屋", Product.StoneHouses => "石屋", Product.PowerPlants => "发电厂", Product.Foundries => "铸造厂",
        Product.AdvancedMills => "高级太阳能站", Product.AdvancedFarms => "高级农场", Product.AdvancedQuarries => "高级采石场",
        Product.OilPlatforms => "油井", Product.EngineeringCenters => "工程中心", Product.RocketTroopers => "火箭兵技术",
        Product.Mechs => "机甲技术", Product.Mutants => "变异者技术", Product.Flamer => "喷火兵", Product.RocketTrooper => "火箭兵",
        Product.Mech => "机甲", Product.Mutant => "变异者", Product.Oil => "石油",
        Product.Wood => "木材", Product.Stone => "石材", Product.Iron => "铁矿", _ => "产品"
    };
}
