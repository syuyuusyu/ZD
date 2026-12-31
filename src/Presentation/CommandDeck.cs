using Godot;
using System;
using System.Collections.Generic;

public partial class MapHud
{
    private readonly Texture2D _observerArt = GD.Load<Texture2D>("res://assets/buildings/observer.png");
    private static readonly (int Slot, string Name, string Icon)[] DeckCategories =
    [
        (111, "经济", "coins"), (112, "资源", "pick"), (113, "电力", "bolt"),
        (114, "科技", "flask"), (115, "进攻", "attack"), (116, "防御", "hold"), (117, "奇观", "sun")
    ];

    private static readonly int[][] DeckTools =
    [
        [1, 17, 18, 13, 14, 16],
        [2, 12, 5, 22, 3, 4, 23, 24],
        [11, 6, 21, 19],
        [8, 15, 20],
        [7, 25],
        [33, 36, 34, 38, 39, 37, 35, 0, 47, 48, 45, 46],
        [40, 41, 42, 43, 44]
    ];

    private static readonly (int Slot, string Icon, string Name, string Key)[] DeckActions =
    [
        (1, "move", "移动", "M"), (4, "attack", "攻击移动", "A"),
        (2, "stop", "停止", "S"), (5, "hold", "坚守", "H"),
        (6, "", "巡逻", "P")
    ];
    internal const string JobKeys = "QWERASDFZXCG";
    private static Rect2 DeckCell(float y, int i) => new(1274 + i % 4 * 77, y + 18 + i / 4 * 64, 71, 58);
    private static Rect2 BuildButton(float y) => new(1101, y + 18, 144, 58);
    private static Rect2 RepairAllButton(float y) => new(1101, y + 82, 144, 58);
    private static Rect2 ContextButton(float y) => new(1101, y + 146, 144, 58);
    private static Rect2 CancelJob(float y) => new(939, y + 25, 121, 33);

    internal int BuildChoice(int index)
    {
        if (index is < 0 or >= 12) return 0;
        if (!_economyMode) return index < 3 ? index + 1 : 0;
        if (_buildPage == 0) return index < DeckCategories.Length ? DeckCategories[index].Slot : 0;
        var tools = DeckTools[_buildPage - 1];
        return index < tools.Length ? tools[index] : 0;
    }

    private int GridSlot(int index, CommandMode mode)
    {
        if (mode == CommandMode.Build) return BuildChoice(index);
        if (_buildingSelectionCount == 0)
            return index < DeckActions.Length && _orders.Selected.Count > 0 ? DeckActions[index].Slot : 0;
        if (mode != CommandMode.Normal) return 0;
        if (_buildingSelectionCount > 1)
            return index == 0 && CanUpgradeBuildingSelection ? 101 :
                index == 11 && _buildingRemovableCount > 0 ? 100 : 0;
        if (_economyBuilding?.OwnerId != _economyPlayer) return 0;
        if (!_economyBuilding.Complete) return index == 0 ? 104 : index == 11 ? 105 : 0;
        if (index == 0 && ShowCrew && !_economyBuilding.Infected) return 108;
        return index == 11 && _buildingRemovableCount > 0 ? 100 : 0;
    }

    private int CommandSlotAt(Vector2 p, float y, CommandMode mode)
    {
        if (BuildButton(y).HasPoint(p)) return 102;
        if (RepairAllButton(y).HasPoint(p)) return 109;
        if (mode == CommandMode.Build && (_buildPage != 0 || _tool != null) && ContextButton(y).HasPoint(p)) return 103;
        if (mode == CommandMode.Normal && ShowRepair && ContextButton(y).HasPoint(p)) return 107;
        if (p.X < 1266) return 0;
        for (int i = 0; i < 12; i++)
            if (DeckCell(y, i).HasPoint(p)) return GridSlot(i, mode);
        return 0;
    }

    internal ProductionAction? ProductionKey(int index, out Product product)
    {
        product = default;
        var b = _economyBuilding;
        if (!_economyMode || b == null || b.OwnerId != _economyPlayer || !b.Complete || index < 0) return null;
        if (index == 0 && b.Infected) return ProductionAction.Disinfect;
        if (index == 8 && b.Upgrading) return ProductionAction.CancelUpgrade;
        if (b.Infected || b.Upgrading) return null;
        var kind = b.Definition.Kind;
        if (kind == BuildingKind.Headquarters && (b.HasObserver || b.Jobs.Count > 0)) return null;
        if (index == 8 && EconomyRules.UpgradeTarget(kind).HasValue) return ProductionAction.Upgrade;
        if (kind == BuildingKind.Market && index < 8)
        {
            product = (index % 4) switch { 0 => Product.Wood, 1 => Product.Stone, 2 => Product.Iron, _ => Product.Oil };
            return index < 4 ? ProductionAction.Buy : ProductionAction.Sell;
        }
        var products = EconomyRules.ProductsFor(kind);
        if (index >= products.Length) return null;
        product = products[index];
        return ProductionAction.Queue;
    }

    public ProductionAction? EconomyActionAt(Vector2 point, out Product product)
    {
        product = default;
        if (!_economyMode || _economyBuilding?.OwnerId != _economyPlayer) return null;
        var p = ToDeck(point);
        float y = DeckTop;
        if (_economyBuilding.Jobs.Count > 0 && CancelJob(y).HasPoint(p)) return ProductionAction.CancelLast;
        for (int i = 0; i < 12; i++)
            if (DeckCell(y, i).HasPoint(p)) return ProductionKey(i, out product);
        return null;
    }

    private void DrawCommands(float y, Building selected)
    {
        Panel(new Rect2(1093, y + 10, 160, 202));
        Panel(new Rect2(1266, y + 10, 318, 202));
        var build = BuildButton(y);
        bool building = _mode == CommandMode.Build;
        Panel(build, building);
        HudIcon(new Rect2(1118, y + 32, 30, 30), "build");
        Text(1158, y + 54, "建造", MatchGold, 20);
        Text(1226, y + 36, "B", MatchGold, 14);
        AddSlot(build, 102, "B · 切换建造菜单，保留选择");
        var globalRepair = RepairAllButton(y);
        Panel(globalRepair);
        HudIcon(new Rect2(1117, y + 97, 28, 28), "hp");
        Text(1154, y + 118, "全局维修", MatchMint, 18);
        AddSlot(globalRepair, 109, "维修己方建筑 · 防御 → 经济资源 → 科技\n同类先修费用低的，资源不足则跳过\n受损后需等待 5 秒，感染建筑请先消毒");
        if (building && (_buildPage != 0 || _tool != null))
        {
            var back = ContextButton(y);
            Panel(back);
            HudIcon(new Rect2(1118, y + 163, 25, 25), "back");
            Text(1155, y + 182, "返回", _white, 18);
            Text(1214, y + 163, "Esc", _muted, 13);
            AddSlot(back, 103, "Esc · 返回上一级");
        }
        else if (_mode == CommandMode.Normal && ShowRepair)
        {
            var repair = ContextButton(y);
            bool ready = _economyWorld.CheckManagement(_economyPlayer, selected, BuildAction.Repair) == CommandResult.Success;
            Panel(repair, ready);
            HudIcon(new Rect2(1118, y + 160, 28, 28), "hp");
            Text(1158, y + 181, "维修", ready ? MatchMint : _muted, 18);
            Text(1226, y + 164, RepairKey.ToString(), MatchGold, 14);
            AddSlot(repair, 107, RepairHint());
        }
        DrawSelectionType(y);
        if (selected != null) DrawFacilityStatus(y, selected);
        else if (_buildingSelectionCount > 1)
        {
            HudIcon(new Rect2(300, y + 36, 145, 145), _buildingUpgradeSource.Value.ToString());
            Text(472, y + 69, $"{EconomyBuildingName(_buildingUpgradeSource.Value)}  × {_buildingSelectionCount}", _white, 24);
            Text(472, y + 114, $"可拆除 {_buildingRemovableCount} 座     可升级 {_buildingUpgradeCount} 座", MatchMint, 18);
            if (CanUpgradeBuildingSelection) Text(472, y + 158, $"升级合计   {PriceLabel(_buildingUpgradeCost)}", _muted, 16);
        }
        for (int i = 0; i < 12; i++)
        {
            var r = DeckCell(y, i);
            DrawRect(r, new Color("112125"));
            int slot = GridSlot(i, _mode);
            if (building) DrawBuildCell(r, i, slot);
            else if (selected != null && ProductionKey(i, out var product) is ProductionAction action)
                DrawProductCell(r, i, selected, action, product);
            else if (slot == 108)
                Cell(r, slot, "people", $"驻军 {_economyWorld.GarrisonCount(selected)}/4", "G",
                    $"射程 +{UnitWorld.TowerBonus(selected.Definition.Kind)} 格 · 右键哨塔进驻，G 选中驻军后右键地面撤出");
            else if (slot is 100 or 105)
                Cell(r, slot, "cancel", slot == 105 ? "取消施工" : _buildingSelectionConfirming ? "确认拆除" : "拆除",
                    "Del", BuildingSelectionHint());
            else if (slot == 104)
                Cell(r, slot, selected.Paused ? "play" : "pause", selected.Paused ? "恢复施工" : "暂停施工", "", "Shift + 空格");
            else if (slot == 101)
                Cell(r, slot, EconomyRules.UpgradeTarget(_buildingUpgradeSource.Value).Value.ToString(), "批量升级", "", BuildingUpgradeHint());
            else if (slot > 0)
            {
                var a = DeckActions[i];
                bool active = slot == 1 && _mode == CommandMode.ForceMove || slot == 4 && _mode == CommandMode.AttackMove ||
                    slot == 5 && _holding && !_mixed || slot == 6 && _mode == CommandMode.Patrol;
                string tip = slot == 6
                    ? "P · 往返巡逻，遇敌交战 · Shift + 左键追加巡逻点"
                    : a.Key + " · " + a.Name;
                Cell(r, slot, a.Icon, a.Name, a.Key, tip, active);
                if (slot == 6) DrawPatrolIcon(r.GetCenter() - new Vector2(0, 10), active ? MatchMint : MatchGold);
            }
        }
    }

    private void DrawPatrolIcon(Vector2 center, Color color)
    {
        // Two opposing arrows make the repeated trip readable at command-button size.
        var left = center + new Vector2(-10, 1);
        var right = center + new Vector2(10, 1);
        DrawLine(left, right, color, 2, true);
        DrawLine(right, right + new Vector2(-5, -4), color, 2, true);
        DrawLine(right, right + new Vector2(-5, 4), color, 2, true);
        DrawLine(left, left + new Vector2(5, -4), color, 2, true);
        DrawLine(left, left + new Vector2(5, 4), color, 2, true);
    }

    private void Cell(Rect2 r, int slot, string icon, string label, string key, string tip,
        bool active = false, bool disabled = false, string badge = "")
    {
        Panel(r, active);
        var iconRect = new Rect2(r.GetCenter().X - 17, r.Position.Y + 3, 34, 34);
        if (icon.Length > 0) HudIcon(iconRect, icon);
        if (label == "阿特拉斯转换器") label = "转换器";
        int font = label.Length > 4 ? 11 : 14;
        Text(r.GetCenter().X - _font.GetStringSize(label, fontSize: font).X / 2, r.End.Y - 5, label, _white, font);
        if (disabled) DrawRect(r, new Color("07131677"));
        if (key.Length > 0) Text(r.End.X - (key.Length > 1 ? 24 : 13), r.Position.Y + 14, key, MatchGold, 12);
        if (badge.Length > 0)
        {
            DrawRect(new Rect2(r.Position, new Vector2(29, 16)), _ink);
            Text(r.Position.X + 2, r.Position.Y + 13, badge, MatchGold, 12);
        }
        AddSlot(r, slot, tip);
    }

    private void DrawBuildCell(Rect2 r, int i, int slot)
    {
        string key = "1234567890EF"[i].ToString();
        if (slot >= 111)
        {
            var category = DeckCategories[i];
            Cell(r, slot, category.Icon, category.Name, key, category.Name + "建筑");
        }
        else if (_buildPage == 6 && i == 7)
        {
            Cell(r, 0, "advanced-defense-tower-v2", "机枪塔", "", "机枪塔 · 尚未开放", disabled: true, badge: "锁定");
        }
        else if (slot != 0)
        {
            BuildingKind kind = _economyMode ? EconomyTool(slot) :
                slot == 1 ? BuildingKind.Headquarters : slot == 2 ? BuildingKind.Wall : BuildingKind.Tower;
            var def = _economyWorld.DefinitionFor(kind);
            var rule = EconomyRules.Building(kind);
            bool locked = _economyMode ? !_economyWorld.FreeBuild && rule.Requires.HasValue && !_economy.Unlocked(rule.Requires.Value)
                : slot == 1 && _economyWorld.BaseId != 0;
            string cost = _economyMode ? PriceLabel(rule.Cost) + CapacityHint(rule.Cost) : $"{def.Cost} 建造点";
            string tip = $"{EconomyBuildingName(kind)} · {cost} · {def.BuildTicks / UnitWorld.TicksPerSecond} 秒";
            if (def.IsTrap)
            {
                string facility = EconomyBuildingName(EconomyRules.Item(rule.Requires.Value).Facility);
                tip += $"\n{TrapEffect(def)}\n耐久 {def.MaxHealth} · 每伤害一只消耗 1 耐久 · 友军安全通过";
                tip += locked ? $"\n先在{facility}完成{EconomyBuildingName(kind)}研发" : $"\n开工需{facility}运行 · 需电网覆盖";
            }
            else if (EconomyRules.IsWonder(kind))
            {
                var facility = EconomyRules.Item(rule.Requires.Value).Facility;
                tip += $"\n{def.Size}×{def.Size} · {WonderEffect(kind)}";
                tip += locked ? $"\n请先在{EconomyBuildingName(facility)}研发" :
                    $"\n全队限一座 · 开工需{EconomyBuildingName(facility)}运行";
            }
            else if (locked) tip += _economyMode ? $" · 需{ProductName(rule.Requires.Value)}" : " · 已建造";
            if (def.IsWatchtower) tip += $" · 驻军 4 人 · 射程 +{UnitWorld.TowerBonus(kind)} 格";
            if (EconomyRules.VisionRange(kind) > 0) tip += $" · 视野 {EconomyRules.VisionRange(kind)} 格，可越过岩石";
            Cell(r, slot, kind.ToString(), EconomyButtonName(kind), key, tip, _tool?.Kind == kind, locked);
        }
    }

    private static string ProductIcon(Product p) => p switch
    {
        Product.Farms => "Farm", Product.Snipers => "Sniper", Product.Ballista => "Tower",
        Product.Markets => "Market", Product.StoneWorkshops => "StoneWorkshop", Product.Banks => "Bank",
        Product.Cottages => "Cottage", Product.StoneHouses => "StoneHouse", Product.PowerPlants => "PowerPlant",
        Product.Foundries => "Foundry", Product.AdvancedMills => "AdvancedMill", Product.AdvancedFarms => "AdvancedFarm",
        Product.AdvancedQuarries => "AdvancedQuarry", Product.OilPlatforms => "OilPlatform",
        Product.EngineeringCenters => "EngineeringCenter", Product.RocketTroopers => "RocketTrooper",
        Product.Mechs => "Mech", Product.Mutants => "Mutant",
        Product.ObserverResearch => "Observer",
        Product.WoodenTraps => nameof(BuildingKind.WoodenTrap), Product.IronTraps => nameof(BuildingKind.IronTrap),
        Product.LookoutTowers => "LookoutTower", Product.RadarTowers => "RadarTower",
        Product.Wood or Product.Oil or Product.Stone or Product.Iron => p.ToString().ToLowerInvariant(),
        _ => p.ToString()
    };

    private void DrawProductCell(Rect2 r, int index, Building b, ProductionAction action, Product p)
    {
        string icon, name, tip, badge = "";
        switch (action)
        {
            case ProductionAction.Disinfect:
                icon = "hp"; name = "消毒";
                tip = $"消毒 · {EconomyRules.DisinfectionFee(b.Definition.Kind)} 金";
                break;
            case ProductionAction.CancelUpgrade:
                icon = "cancel"; name = "取消升级"; tip = "取消升级并退还差价";
                break;
            case ProductionAction.Upgrade:
                var target = EconomyRules.UpgradeTarget(b.Definition.Kind).Value;
                icon = target.ToString(); name = "升级";
                tip = $"升级为{EconomyBuildingName(target)} · {PriceLabel(_economyWorld.UpgradeCost(b))}";
                break;
            case ProductionAction.Buy:
            case ProductionAction.Sell:
                icon = ProductIcon(p);
                name = (action == ProductionAction.Buy ? "买" : "卖") + ProductName(p);
                tip = $"{name} ×{EconomyRules.TradeSize} · {EconomyRules.MarketPrice(_economy.ActiveMarkets, p, action)} 金";
                break;
            default:
                var item = EconomyRules.Item(p);
                icon = ProductIcon(p);
                name = ProductName(p).Replace("技术", "");
                tip = $"{ProductName(p)} · {PriceLabel(item.Cost)} · {item.Ticks / UnitWorld.TicksPerSecond} 秒";
                if (p == Product.ObserverResearch || EconomyRules.IsWonderProduct(p) ||
                    p is Product.WoodenTraps or Product.IronTraps)
                    tip += CapacityHint(item.Cost);
                if (p == Product.Observer) tip += $"\n指挥中心生命 +{EconomyRules.ObserverHealthBonus} · 全队限一座 · 全图视野";
                if (p is Product.LookoutTowers or Product.RadarTowers)
                {
                    BuildingKind tower = p == Product.LookoutTowers ? BuildingKind.LookoutTower : BuildingKind.RadarTower;
                    tip += $"\n视野 {EconomyRules.VisionRange(tower)} 格，可越过岩石";
                }
                else if (p == Product.ObserverResearch)
                {
                    var install = EconomyRules.Item(Product.Observer);
                    tip += $"\n总部加装另需 {PriceLabel(install.Cost)} · {install.Ticks / UnitWorld.TicksPerSecond} 秒";
                    tip += $"\n指挥中心生命 +{EconomyRules.ObserverHealthBonus} · 全队限一座 · 全图视野";
                    badge = _economy.Unlocked(Product.ObserverResearch) ? "完成" :
                        b.Jobs.Contains(p) ? "排队" : "";
                }
                else if (EconomyRules.WonderFor(p) is BuildingKind wonderKind)
                {
                    var buildingRule = EconomyRules.Building(wonderKind);
                    tip += $"\n开工另需 {PriceLabel(buildingRule.Cost)} · {buildingRule.Definition.BuildTicks / UnitWorld.TicksPerSecond} 秒";
                    tip += "\n" + WonderEffect(wonderKind);
                    if (item.Requires is Product prerequisite)
                        tip += $"\n研发前置 {ProductName(prerequisite)}";
                    tip += $"\n每队限一座 · 需运行中的{EconomyBuildingName(item.Facility)}";
                    badge = _economy.Unlocked(p) ? "完成" : b.Jobs.Contains(p) ? "排队" : "";
                }
                else if (item.Requires is Product prerequisite)
                    tip += $"\n研发前置 {ProductName(prerequisite)}";
                if (p is Product.WoodenTraps or Product.IronTraps)
                {
                    var trap = EconomyRules.Building(p == Product.WoodenTraps ? BuildingKind.WoodenTrap : BuildingKind.IronTrap);
                    tip += $"\n{TrapEffect(trap.Definition)}\n耐久 {trap.Definition.MaxHealth} · 可维修 · 友军安全通过";
                }
                if (item.Unit == null)
                    badge = _economy.Unlocked(p) ? "完成" : b.Jobs.Contains(p) ? "排队" : "";
                break;
        }
        var result = _economyWorld.CheckProduction(_economyPlayer, b.Id, action, p);
        if (result != CommandResult.Success && badge.Length == 0)
            tip += " · " + (p == Product.Observer ? ObserverRequirement(result) :
                p == Product.IronTraps && result == CommandResult.Locked
                    ? _economy.Unlocked(Product.WoodenTraps) ? "需要先解锁铸造厂技术" : "先完成木质陷阱研发"
                    : Reason(result, b.Definition.Kind));
        Cell(r, 0, icon, name, JobKeys[index].ToString(), tip,
            disabled: result != CommandResult.Success, badge: badge);
    }

    private static string TrapEffect(BuildingDefinition def) =>
        $"每 {BuildingDefinition.TrapInterval / (float)UnitWorld.TicksPerSecond:0.0} 秒造成 {def.TrapDamage} 物理伤害 · 减速 {def.TrapSlowPercent}%";

    private static string WonderEffect(BuildingKind kind) => kind switch
    {
        BuildingKind.CrystalPalace => $"+{EconomyRules.Building(kind).Food} 食物 · 人口 +{EconomyRules.Building(kind).Population}",
        BuildingKind.ImmortalsAcademy => "全队游侠、士兵、狙击手晋升老兵",
        BuildingKind.VictoryMemorial => $"周边 {EconomyRules.VictoryRadius} 格住宅税收 +{EconomyRules.VictoryBonusPercent}% · 每轮耗油 {EconomyRules.VictoryOilUpkeep}",
        BuildingKind.SolarAirship => $"+{EconomyRules.Building(kind).Energy} 电力 · 供电半径 {EconomyRules.AirshipRadius} 格",
        BuildingKind.AtlasConverter => $"每轮用 {PriceLabel(EconomyRules.AtlasFeedstock)} 转换 {EconomyRules.AtlasOil} 油",
        _ => string.Empty
    };

    private string ObserverRequirement(CommandResult result)
    {
        var cost = EconomyRules.Item(Product.Observer).Cost;
        return result switch
        {
            CommandResult.NeedWorkshop => "需要已完工、已接网的木工坊",
            CommandResult.Locked => "先在木工坊研发观察者",
            CommandResult.Duplicate => "队友已加装或正在施工",
            CommandResult.InsufficientResources => "缺 " + PriceLabel(new Price(cost.Gold - _economy.Gold,
                cost.Wood - _economy.Wood, cost.Stone - _economy.Stone, cost.Iron - _economy.Iron)) + CapacityHint(cost),
            _ => Reason(result, BuildingKind.Headquarters)
        };
    }

    private void DrawFacilityStatus(float y, Building b)
    {
        var kind = b.Definition.Kind;
        var rule = EconomyRules.Building(kind);
        bool stopped = b.Infected || _economyMode && !b.Powered || b.Paused;
        string state = b.Infected ? "感染停产" : _economyMode && !b.Powered ? "断电" : b.Paused ? "施工暂停" :
            b.Clearing ? "部队让位" : !b.Complete ? "施工中" : b.Upgrading ? "升级中" : _economyMode && rule.Cost.Energy > 0 ? "供电正常" : "已完工";
        if (b.HasObserver) DrawTextureRect(_observerArt, new Rect2(306, y + 27, 145, 166), false);
        else HudIcon(new Rect2(299, y + 31, 159, 159), kind.ToString());
        string title = EconomyButtonName(kind);
        Text(475, y + 58, title, _white, title.Length > 6 ? 19 : 23);
        Text(628, y + 56, state, stopped ? Warning : MatchMint, 16);
        HudIcon(new Rect2(475, y + 77, 21, 21), "hp");
        Text(503, y + 95, $"{(b.Definition.IsTrap ? "耐久" : "生命")}   {b.Health} / {b.Definition.MaxHealth}", _white, 17);
        Meter(new Rect2(475, y + 109, 217, 9), b.Health, b.Definition.MaxHealth, MatchMint);
        HudIcon(new Rect2(475, y + 142, 21, 21), "armor");
        Text(503, y + 159, _economyMode ? $"防线   {rule.Defense}" : $"建造点   {b.Definition.Cost}", _white, 17);
        DrawLine(new Vector2(712, y + 30), new Vector2(712, y + 189), Edge);
        var products = EconomyRules.ProductsFor(kind);
        if (kind == BuildingKind.Headquarters && b.Complete && _economyMode)
        {
            bool installing = b.Jobs.Contains(Product.Observer);
            Text(730, y + 50, installing ? "加装观察者" : b.HasObserver ? "观察者 · 全队全图视野" : "指挥中心供给", _white, 19);
            DrawOutput(b, rule, y);
            if (installing)
            {
                if (_mode != CommandMode.Build && b.OwnerId == _economyPlayer)
                {
                    var cancel = CancelJob(y);
                    Panel(cancel);
                    Text(961, y + 48, "取消加装", Warning, 17);
                    AddSlot(cancel, 0, "取消观察者，按库存上限退款");
                }
                JobProgress(y, _matchPaused ? "已暂停" : "安装中", b.WorkTicks, EconomyRules.Item(Product.Observer).Ticks);
            }
            else if (!b.HasObserver && b.OwnerId == _economyPlayer)
            {
                var check = _economyWorld.CheckProduction(_economyPlayer, b.Id, ProductionAction.Queue, Product.Observer);
                Text(730, y + 168, "观察者 · " + (check == CommandResult.Success ? "Q 加装雷达" : ObserverRequirement(check)),
                    check == CommandResult.Success ? MatchGold : Warning, 14);
            }
        }
        else if (b.Complete && products.Length > 0 && kind != BuildingKind.Headquarters)
        {
            string action = EconomyRules.Item(products[0]).Unit.HasValue ? "训练" : "研究";
            Text(730, y + 50, $"{action}队列   {b.Jobs.Count} / {EconomyRules.QueueLimit}", _white, 19);
            if (_mode != CommandMode.Build && b.OwnerId == _economyPlayer && b.Jobs.Count > 0)
            {
                var cancel = CancelJob(y);
                Panel(cancel);
                Text(961, y + 48, "取消末项", Warning, 17);
                AddSlot(cancel, 0, "取消队列末项并退款");
            }
            for (int i = 0; i < EconomyRules.QueueLimit; i++)
            {
                var r = new Rect2(730 + 67 * i, y + 72, 60, 60);
                Panel(r, i == 0 && b.Jobs.Count > 0);
                if (i >= b.Jobs.Count) continue;
                HudIcon(r.Grow(-3), ProductIcon(b.Jobs[i]));
                AddSlot(r, 0, $"{i + 1} · {ProductName(b.Jobs[i])}");
            }
            if (b.Jobs.Count == 0) Text(730, y + 170, "队列空闲", _muted, 16);
            else
            {
                var job = b.Jobs[0];
                int total = EconomyRules.Item(job).Ticks;
                string phase = stopped || _matchPaused ? "已暂停" : b.WorkTicks >= total ? "出口受阻" : action + "中";
                JobProgress(y, phase + "  " + ProductName(job), b.WorkTicks, total);
            }
        }
        else if (!b.Complete || b.Upgrading)
        {
            var def = b.Upgrading ? EconomyRules.Building(EconomyRules.UpgradeTarget(kind).Value).Definition : b.Definition;
            Text(730, y + 60, b.Upgrading ? $"升级为{EconomyBuildingName(def.Kind)}" : "施工进度", _white, 21);
            Text(730, y + 106, b.Upgrading ? "Z 取消升级" : _economyMode ? ConstructionHint(b) : "Shift + 空格 暂停或恢复施工", _muted, 14);
            JobProgress(y, state, b.Upgrading ? b.UpgradeTicks : b.ProgressTicks, def.BuildTicks);
        }
        else
        {
            Text(730, y + 56, b.OwnerId == _economyPlayer ? "建筑状态" : $"队友建筑   P{b.OwnerId}", _white, 20);
            if (_economyMode) DrawOutput(b, rule, y);
            else Text(730, y + 107, kind == BuildingKind.Headquarters ? "保护指挥中心，迎击尸潮" : "Delete 拆除，不返还建造点", _muted, 15);
        }
    }

    private void JobProgress(float y, string label, int done, int total)
    {
        int pct = Math.Clamp(done * 100 / Math.Max(1, total), 0, 100);
        int seconds = Math.Max(0, total - done + UnitWorld.TicksPerSecond - 1) / UnitWorld.TicksPerSecond;
        Text(730, y + 164, label, MatchGold, 16);
        Text(917, y + 164, $"{pct}%    剩余 {seconds} 秒", _white, 15);
        DrawRect(new Rect2(730, y + 179, 328, 8), _ink);
        DrawRect(new Rect2(730, y + 179, 3.28f * pct, 8), MatchGold);
    }

    private void DrawOutput(Building b, EconomyBuilding rule, float y)
    {
        var kind = b.Definition.Kind;
        string output = YieldLabel(rule);
        string detail = b.Definition.AllowsFriendlyPassage ? "友军可以通过" : "";
        if (b.Definition.IsTrap)
        {
            output = TrapEffect(b.Definition);
            detail = "友军安全通过 · 每伤害一只消耗 1 耐久";
        }
        if (EconomyRules.VisionRange(kind) > 0)
        {
            output = $"视野 {EconomyRules.VisionRange(kind)} 格";
            detail = "可越过岩石观察";
        }
        if (PowerGridRules.IsSource(kind))
            detail = $"供电半径  {_economyWorld.Rules.PowerGrid.Radius(kind)} 格";
        if (kind == BuildingKind.Warehouse)
            detail = $"材料上限 +{EconomyRules.WarehouseStorage} · 周边采集 +{EconomyRules.WarehouseBonusPercent}%";
        if (kind == BuildingKind.Bank) detail = "住宅增税 · " + BankImpact(b.Origin, false);
        if (kind == BuildingKind.Market) detail = "自动出售超额产出 · 住宅节粮 20%";
        if (kind == BuildingKind.ImmortalsAcademy) detail = WonderEffect(kind);
        if (kind == BuildingKind.PowerPlant) detail = $"每轮消耗 {EconomyRules.PowerPlantWood} 木";
        if (kind == BuildingKind.VictoryMemorial)
        {
            var coverage = _economyWorld.VictoryCoverage(_economyPlayer, b.Origin);
            output = $"本方住宅 {coverage.Tents} 座 · 每轮增收 {(b.Infected || !b.Powered ? 0 : coverage.Gold)} 金";
            detail = WonderEffect(kind);
        }
        if (kind == BuildingKind.AtlasConverter)
        {
            output += $" · 每轮净产油 {_economyWorld.NetDelivery(b).Oil}";
            detail = (_economyWorld.AtlasHasFeedstock(b) ? "每轮消耗 " : "待补原料 ") + PriceLabel(EconomyRules.AtlasFeedstock);
        }
        if (EconomyRules.IsHousing(kind))
        {
            int saved = rule.Cost.Food - _economyWorld.PlacementCost(b.OwnerId, rule, b.Origin).Food;
            if (saved > 0) detail = $"市场节粮 {saved} ";
            if (_economyWorld.HasBankBonus(b.OwnerId, b.Origin)) detail += $"银行 +{EconomyRules.BankGoldPerHome(kind)} 金/轮";
        }
        if (ResourceCollection.Radius(kind) > 0 || kind == BuildingKind.OilPlatform)
        {
            output = HarvestLabel(_economyWorld.NetDelivery(b));
            if (_economyWorld.HasWarehouseBonus(kind, b.Origin)) output += $" · 仓库 +{EconomyRules.WarehouseBonusPercent}%";
        }
        Text(730, y + 91, output, MatchMint, 15);
        Text(730, y + 123, b.Infected ? "清除周边感染者后消毒" : !b.Powered ? "接入电网后恢复" : detail, _muted, 15);
        if (EconomyRules.IsTimedCollector(kind))
        {
            bool stalled = kind == BuildingKind.AtlasConverter && !_economyWorld.AtlasHasFeedstock(b);
            JobProgress(y, b.Infected || !b.Powered || _matchPaused || stalled ? "生产暂停" : "下次收获",
                b.HarvestTicks, EconomyRules.HarvestPeriod);
        }
    }
}
