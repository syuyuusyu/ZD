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
    private string _economyNotice = "";
    private double _economyNoticeTime;

    public void SetBuildPage(int page)
    {
        _buildPage = Math.Clamp(page, 0, 7);
        QueueRedraw();
    }
    public void ResetBuildPage() { _buildPage = 0; QueueRedraw(); }

    internal void InvalidateEconomy() => _economyTick = _miniTick = -1;

    public void UpdateEconomy(UnitWorld world, int player, int selectedBuildingId)
    {
        if (_economyWorld != world)
        {
            _economyTick = -1;
            _economyNoticeTime = 0;
        }
        _economyWorld = world;
        _economyMode = world.EconomyEnabled;
        world.Buildings.TryGetValue(selectedBuildingId, out var building);
        if (_economyTick == world.Tick && _economyPlayer == player && _economyBuildingId == selectedBuildingId && _economyBuilding == building) return;
        _economyTick = world.Tick;
        _economyPlayer = player;
        _economy = world.Economy(player);
        _economyBuilding = building;
        _economyBuildingId = selectedBuildingId;
        QueueRedraw();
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
                ProductionAction.Queue when command.Product == Product.ObserverResearch => "观察者技术研发已开始",
                ProductionAction.Queue when command.Product == Product.Observer => "观察者雷达加装已开始",
                ProductionAction.Queue when command.Product == Product.WoodenTraps => "木质陷阱研发已开始",
                ProductionAction.Queue when command.Product == Product.IronTraps => "铁质陷阱研发已开始",
                _ => $"{ProductName(command.Product)}已入队"
            },
            CommandResult.Duplicate => command.Product == Product.Observer
                ? "全队已有观察者雷达" : "科技已解锁或指令重复",
            CommandResult.InsufficientResources => "资源不足，若费用超过库存上限请先扩建仓库",
            CommandResult.NoWorkers => "剩余工人不足",
            CommandResult.NoFood => "食物供给不足",
            CommandResult.NoEnergy => "供电不足",
            CommandResult.NoCoverage => "不在电网覆盖内",
            CommandResult.Locked when command.Product == Product.IronTraps => _economy.Unlocked(Product.WoodenTraps)
                ? "需要先解锁铸造厂技术" : "先在木工坊完成木质陷阱研发",
            CommandResult.Locked => command.Product == Product.Observer
                ? "先在木工坊研发观察者，再到指挥中心加装" : "需要先解锁对应科技",
            CommandResult.NeedPopulation => $"需要至少 {_economy.MarketPopulationRequired} 人口",
            CommandResult.NeedWorkshop => command.Product == Product.Observer
                ? "需要先建成木工坊，才能加装观察者" : "需要一座已完工且接网的木工坊",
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

    private string BuildEconomyHint()
    {
        if (_economyWorld.IsNewPausedSite(_building))
            return $"{EconomyBuildingName(_building.Definition.Kind)} · 本次暂停放置 · 按 X 免费取消";
        if (_tool == null) return _buildPage == 0 ? "选择建造分类 · 1～7 或点击图标 · B 关闭" :
            "按键帽选择建筑 · Esc 返回分类 · B 关闭";
        string label = EconomyBuildingName(_tool.Kind);
        string placement = _tool.IsGate ? " · 1×3 · R 旋转" : _tool.IsWatchtower || _tool.IsWall || _tool.IsTrap ? " · 1×1" : "";
        if (_tool.AllowsFriendlyPassage) placement += " · 友军可通过";
        if (_cell is not Vector2I cell) return $"{label}{placement} · Esc 返回";
        string result = _placement == CommandResult.Success ? "左键放置" : Reason(_placement, _tool.Kind);
        if (_placement is CommandResult.OilMargin or CommandResult.CollectionOverlap) return result;
        if (_tool.IsGate || _tool.IsWatchtower || _tool.IsWall)
            return $"{label}{placement} · {result}{CollectionLossHint(cell)}";
        if (_placement == CommandResult.TentTooDeep) return result;
        if (_placement is CommandResult.NeedsWood or CommandResult.NeedsMineral or CommandResult.NeedsGrass) return result;
        if (_tool.Kind == BuildingKind.Fisher && _placement is CommandResult.NeedsWater or CommandResult.BadTerrain)
            return Reason(CommandResult.NeedsWater);
        if (EconomyRules.VisionRange(_tool.Kind) is > 0 and var radiusInCells)
            return $"{label} · 视野 {radiusInCells} 格 · 可越过障碍 · {result}{CollectionLossHint(cell)}";
        if (_tool.Kind == BuildingKind.Relay)
        {
            int radius = _economyWorld.Rules.PowerGrid.Radius(_tool.Kind);
            string connection = _economyWorld.IsPowered(cell) ? "已在网内" : "未接网";
            return $"输电塔{placement} · 半径 {radius} 格 · {connection} · {result}{CollectionLossHint(cell)}";
        }
        if (EconomyRules.IsWonder(_tool.Kind))
        {
            string effect = WonderEffect(_tool.Kind);
            if (_tool.Kind == BuildingKind.VictoryMemorial)
            {
                var coverage = _economyWorld.VictoryCoverage(_economyPlayer, cell);
                effect += $" · 本方住宅 {coverage.Tents} 座，每轮 +{coverage.Gold} 金";
            }
            return $"{label} · {_tool.Size}×{_tool.Size} · {effect} · {result}{CollectionLossHint(cell)}";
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
            return $"油井 · 覆盖2×2油田 · 周围留1格，输电塔除外 · 预计油+{oilYield.Oil}/30秒 · {result}{CollectionLossHint(cell)}";
        }
        if (ResourceCollection.Radius(_tool.Kind) == 0)
            return $"{label}{placement} · {SpacingHint(_tool.Kind)} · {result}{CollectionLossHint(cell)} · Esc 返回";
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

    private void DrawEconomyHover(Vector2 origin)
    {
        if (_cell is not Vector2I cell || !_overviewMap.InBounds(cell) ||
            _economyWorld.Fog?.IsExplored(cell) == false) return;
        Terrain terrain = _economyWorld.TerrainAt(cell);
        string details = terrain switch
        {
            Terrain.Forest => "森林 · 阻挡通行 · 不可建 · 伐木/猎人小屋可采",
            Terrain.Stone => "石矿 · 可通行 · 不可建 · 每格0.5石",
            Terrain.Iron => "铁矿 · 可通行 · 不可建 · 每格0.5铁",
            Terrain.Gold => "金矿 · 可通行 · 不可建 · 采石场每格+10金",
            Terrain.Oil => "油田可通行 · 仅建油井 · 留1格，输电塔除外",
            Terrain.Dirt => "泥地 · 可通行 · 可建 · 猎人小屋每格+0.16食",
            Terrain.Rock => "普通岩石 · 阻挡通行 · 不可建",
            Terrain.Water => "水面 · 不可建 · 水泵房每格 +0.66 食物",
            Terrain.Bridge => "桥面 · 可通行 · 不可建",
            _ => "草地 · 可通行 · 猎人小屋/农场可采食"
        };
        if (!_overviewMap.BuildArea.HasPoint(cell)) details = "外围缓冲区 · 可通行 · 禁止建造";
        if (_building != null) details = EconomyBuildingName(_building.Definition.Kind) + " · 建筑占地";
        float x = origin.X, y = origin.Y;
        DrawRect(new Rect2(x, y, 300, 44), _ink);
        string grid = _economyWorld.IsPowered(cell) ? "电网覆盖" : "电网外";
        Text(x + 10, y + 17, $"格 {cell} · {grid}", _muted, 10);
        Text(x + 10, y + 35, details, _white, 12);
    }

    private static string SpacingHint(BuildingKind kind) => kind switch
    {
        BuildingKind.Tent or BuildingKind.Cottage or BuildingKind.StoneHouse => "横竖可贴建两排，长度不限",
        BuildingKind.Wall or BuildingKind.StoneWall => "墙可相连，最多邻接5面",
        BuildingKind.WoodenTrap or BuildingKind.IronTrap => "可贴邻铺设，需电网覆盖",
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
        bool survival = _economyWorld.Difficulty != HordeDifficulty.Trial;
        bool first = _wave == 1 && _seconds == 0;
        string timing = first ? "首波待命" : $"下一波准备 {_seconds}s";
        string wave = survival
            ? $"{timing} · 第 {_wave}/{_waveCount} 波 · {WaveFront}来袭 × {_waveSize}"
            : $"{timing} · {WaveFront}来袭 × {_waveSize}";
        if (survival && _wave == _waveCount) wave += " · 地图上所有丧尸将一同进攻";
        if (_wave == _waveCount && _economyWorld.DoomResidents > 0)
            wave += $" · 失钟镇增援 {_economyWorld.DoomResidents}";
        if (survival) wave += " · 清完终潮或守满 100 天即胜";
        if (LocalPlayer == 0) return wave + (first ? " · Enter 开战" : " · Enter 提前开战");
        string ready = $"P1 {((_readyMask & 1) != 0 ? "已确认" : "未确认")} · P2 {((_readyMask & 2) != 0 ? "已确认" : "未确认")}";
        return $"{wave} · {ready} · Enter 确认开战";
    }

    private string ConstructionHint(Building building)
    {
        if (building.OwnerId != _economyPlayer) return "队友工地 · 仅所有者可管理";
        if (_economyWorld.IsNewPausedSite(building)) return "本次暂停放置 · 按 X 免费取消";
        if (building.Clearing) return building.Paused
            ? "让位已暂停 · Shift+空格 继续 · X 取消退款"
            : "等待部队让位 · 不会堵住唯一出口";
        if (!building.Definition.IsWall && !building.Powered)
            return "断电，施工暂停 · 等待输电塔或恢复接网";
        return building.Paused ? "已暂停 · Shift+空格 继续 · X 取消并退款" : "Shift+空格 暂停施工 · X 取消并退款";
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
        BuildingKind.StoneWatchtower => "石哨塔", BuildingKind.WoodGate => "木门", BuildingKind.StoneGate => "石门",
        BuildingKind.LookoutTower => "瞭望塔", BuildingKind.RadarTower => "雷达塔",
        BuildingKind.CrystalPalace => "水晶宫", BuildingKind.ImmortalsAcademy => "不朽学院",
        BuildingKind.VictoryMemorial => "胜利之碑", BuildingKind.SolarAirship => "太阳能飞艇",
        BuildingKind.AtlasConverter => "阿特拉斯转换器",
        BuildingKind.WoodenTrap => "木质陷阱", BuildingKind.IronTrap => "铁质陷阱", _ => "建筑"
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
        Product.Observer => "观察者",
        Product.ObserverResearch => "观察者技术",
        Product.LookoutTowers => "瞭望塔技术", Product.RadarTowers => "雷达塔技术",
        Product.CrystalPalace => "水晶宫技术", Product.ImmortalsAcademy => "不朽学院技术",
        Product.VictoryMemorial => "胜利之碑技术", Product.SolarAirship => "太阳能飞艇技术",
        Product.AtlasConverter => "阿特拉斯转换器技术",
        Product.WoodenTraps => "木质陷阱技术", Product.IronTraps => "铁质陷阱技术",
        Product.Wood => "木材", Product.Stone => "石材", Product.Iron => "铁矿", _ => "产品"
    };
}
