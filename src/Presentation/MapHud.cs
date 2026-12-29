using Godot;
using System;

public partial class MapHud : Node2D
{
    private readonly Font _font = new SystemFont { FontNames = ["PingFang SC", "Microsoft YaHei", "Noto Sans CJK SC"] };
    private readonly Color _ink = new("101e21ef"), _white = new("f1f6e8"), _lime = new("d2f871");
    private readonly Color _muted = new("b1c5bd");
    private MapCamera _camera;
    private Transform2D _canvas;
    private bool _hasPointer;
    private Vector2I? _cell;
    private Terrain? _terrain;
    private Rect2? _box;
    private int _unitCount;
    private int _selectedCount;
    private int _buildingSelectionCount;
    private int _buildingRemovableCount;
    private bool _buildingSelectionConfirming;
    private BuildingKind? _buildingUpgradeSource;
    private int _buildingUpgradeCount;
    private Price _buildingUpgradeCost;
    private CommandResult _buildingUpgradeReason;
    private bool _paths;
    private CommandMode _mode;
    private int _activeGroup, _groups;
    private UnitOrder _first, _second;
    private int _orderCount;
    private bool _mixed, _holding, _mutedAudio, _assaultBlocked;
    private int _wave, _waveSize, _seconds, _zombies, _health, _secondHealth, _readyMask, _spawned, _buildingHealth;
    private DefensePhase _phase;
    private static readonly Color Warning = new("ff9066");
    // Keyboard and mouse use the same command slots, regardless of button order.
    private static readonly (int Slot, string Key, string Label)[] Actions =
        [(1, "M", "强制移动"), (4, "A", "攻击移动"), (2, "S", "停止"), (5, "H", "坚守"), (3, "B", "建造")];
    private int _version, _waiting;
    private double _refused;
    private string _reason;
    private int _points;
    private BuildingDefinition _tool;
    private CommandResult _placement;
    private Building _building;
    private int _progress;
    private bool _paused;
    private bool _clearing;
    private static readonly BuildingDefinition[] Tools =
        [BuildingDefinition.Headquarters, BuildingDefinition.Wall, BuildingDefinition.Tower];
    private int _ticks;
    private double _elapsed;
    private string _stats = "正在采样";
    private (int Rangers, int Soldiers, int Snipers, int Flamers, int Rockets, int Mechs, int Mutants) _composition;
    private int _singleHealth;
    private int _singleExperience, _singleCooldown, _singleRangeBonus;
    private bool _singleVeteran, _singleBurning, _singleMelee;
    private bool _economyMode;
    private string _selectionKinds = "";
    private string _unitDetails = "";
    private string _weaponDetails = "";
    public int LocalPlayer { get; set; }
    public bool HeavyTrial { get; set; }

    public override void _PhysicsProcess(double delta) => _ticks++;

    public override void _Process(double delta)
    {
        if (_economyNoticeTime > 0 && (_economyNoticeTime = Math.Max(0, _economyNoticeTime - delta)) == 0) QueueRedraw();
        if (_refused > 0 && (_refused -= delta) <= 0) QueueRedraw();
        _elapsed += delta;
        if (_elapsed < 1) return;
        double fps = Engine.GetFramesPerSecond();
        double physicsMs = Performance.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000;
        _stats = $"{fps:0} FPS  {1000 / Mathf.Max(1, fps):0.0} ms     {_ticks / _elapsed:0} TPS  {physicsMs:0.00} ms";
        _elapsed = 0;
        _ticks = 0;
        QueueRedraw();
    }

    public void OnEdit(Vector2I cell, bool accepted)
    {
        _reason = "该格已被占用或地形已改变，无法修改";
        _refused = accepted ? 0 : 1.5;
        QueueRedraw();
    }

    public void OnBuild(BuildCommand command, CommandResult result)
    {
        if (command.Action == BuildAction.Repair)
        {
            _economyNoticeTime = 0;
            _reason = result == CommandResult.Upgrading ? "升级期间暂不能维修" : Reason(result);
            _refused = result == CommandResult.Success ? 0 : 1.5;
            QueueRedraw();
            return;
        }
        _reason = result == CommandResult.Forbidden && command.Action == BuildAction.Demolish &&
            _economyMode && _economyWorld.Buildings.TryGetValue(command.BuildingId, out var b) &&
            b.OwnerId == _economyPlayer && b.Definition.Kind is BuildingKind.StoneWorkshop or BuildingKind.Foundry
            ? $"{EconomyBuildingName(b.Definition.Kind)}完工后不能拆除" : Reason(result, command.Kind);
        _refused = result == CommandResult.Success ? 0 : 1.5;
        QueueRedraw();
    }

    private static string Reason(CommandResult result, BuildingKind kind = default) => result switch
    {
        CommandResult.Duplicate => "相同生产指令已处理，未重复入队",
        CommandResult.BadTerrain when kind is BuildingKind.Farm or BuildingKind.Fisher => "该建筑需要草地",
        CommandResult.BadTerrain => "地形不可建造",
        CommandResult.NeedsWood => "伐木场需紧邻森林，斜角不算",
        CommandResult.NeedsMineral => "采石场需紧邻石、铁或金矿，斜角不算",
        CommandResult.NeedsGrass => "农场中心 2×2 需要草地",
        CommandResult.Occupied => "占地内有丧尸或建筑",
        CommandResult.NoExit => "施工会封住基地唯一出口，无法建造",
        CommandResult.WallTooThick => "墙最多两层，请隔一格再建",
        CommandResult.Outside => "超出地图范围",
        CommandResult.InsufficientPoints => "建造点不足",
        CommandResult.RepairCooldown => "受击后 5 秒内不能维修",
        CommandResult.Undamaged => "建筑生命已满",
        CommandResult.InsufficientResources => "资源不足",
        CommandResult.NoWorkers => "剩余工人不足",
        CommandResult.NoFood => "食物供给不足",
        CommandResult.NoEnergy => "供电不足",
        CommandResult.NoCoverage => "建筑占地需全部在电网内",
        CommandResult.Locked => "需要先解锁对应科技",
        CommandResult.QueueFull => "生产队列已满",
        CommandResult.Limit => $"每位玩家只能建一座{EconomyBuildingName(kind)}",
        CommandResult.Infected => "建筑已感染，请先消毒",
        CommandResult.BuildingMargin when kind == BuildingKind.Relay => "输电塔之间至少留 4 格",
        CommandResult.BuildingMargin when kind == BuildingKind.Warehouse =>
            $"仓库之间至少留 {EconomyRules.WarehouseMargin} 格，与其他普通建筑至少留 1 格",
        CommandResult.BuildingMargin when kind == BuildingKind.Market =>
            $"市场之间至少留 {EconomyRules.MarketMargin} 格，与其他普通建筑至少留 1 格",
        CommandResult.BuildingMargin when kind == BuildingKind.Bank =>
            $"银行之间至少留 {EconomyRules.BankMargin} 格，与其他普通建筑至少留 1 格",
        CommandResult.BuildingMargin when kind is BuildingKind.Mill or BuildingKind.AdvancedMill => "各级太阳能站之间至少留 4 格，其他普通建筑至少留 1 格",
        CommandResult.BuildingMargin => "建筑间需留出一格空地（含斜角）",
        CommandResult.CollectionOverlap => "同类采集范围与其他设施重叠",
        CommandResult.NoYield => "范围内没有可采资源，无法建造",
        CommandResult.NeedsWater => "水泵房需建在草地，且至少一边紧邻水格（斜角不算）",
        CommandResult.NeedPopulation => "本方人口未达到市场建造要求",
        CommandResult.NeedWorkshop => "需要已完工、已接网的木工坊",
        CommandResult.MarketLimit => $"每位玩家最多建 {EconomyRules.MarketLimit} 座市场",
        CommandResult.StorageFull => "市场交易后资源仓储会超过上限",
        CommandResult.NeedBankPopulation => "本方人口未达到银行建造要求",
        CommandResult.NeedStoneWorkshop => "需要已完工、已接网的石工坊",
        CommandResult.BankLimit => $"每位玩家最多建 {EconomyRules.BankLimit} 座银行",
        CommandResult.NeedsOil => "油井必须完整覆盖 2×2 油田",
        CommandResult.NeedFoundry => "需要已完工、已接网的铸造厂",
        CommandResult.NeedEngineeringCenter => "需要已完工、已接网的工程中心",
        CommandResult.OilShortage => "石油净产量不足",
        CommandResult.WoodShortage => $"每座发电厂需要每轮至少 {EconomyRules.PowerPlantWood} 木净产量",
        CommandResult.Upgrading => "升级期间不能拆除，请先取消升级",
        CommandResult.NotEnoughAccess => "周边通道不足，兵营及工程中心需 12 格、住宅需 2 格",
        CommandResult.TooManyNeighbors => kind == BuildingKind.StoneWall ? "石墙最多邻接 5 面" : "墙最多邻接 5 面",
        CommandResult.TentTooDeep => "住宅最多贴建两排，转角或第三排请隔一格",
        CommandResult.Forbidden => "只能管理自己的建筑",
        _ => "指令失效，请重新操作"
    };

    private static string Label(BuildingDefinition definition) => definition.Kind switch
    {
        BuildingKind.Headquarters => "指挥中心",
        BuildingKind.Wall => "围墙",
        BuildingKind.StoneWall => "石墙",
        _ => "防御塔"
    };

    private Rect2 CommandBar => _economyMode && _mode == CommandMode.Build
        ? new Rect2(GetViewportRect().Size.X / 2 - 552, GetViewportRect().Size.Y - 214, 1104, 142)
        : new Rect2(GetViewportRect().Size.X / 2 - 276, GetViewportRect().Size.Y - 122, 552, 48);
    private Rect2 BuildingSelectionBar
    {
        get
        {
            var size = GetViewportRect().Size;
            float width = Mathf.Min(552, Mathf.Max(280, size.X - 24));
            return new Rect2((size.X - width) / 2, size.Y - 122, width, 48);
        }
    }
    private bool HasBuildingUpgradeButton => _economyMode && _buildingSelectionCount > 1 &&
        _buildingUpgradeSource is BuildingKind kind && EconomyRules.UpgradeTarget(kind).HasValue;
    private bool CanUpgradeBuildingSelection => HasBuildingUpgradeButton &&
        _buildingUpgradeCount > 0 && _buildingUpgradeReason == CommandResult.Success;
    private bool OwnSite => _buildingSelectionCount == 1 && _economyBuilding is { Complete: true } &&
        _economyBuilding.OwnerId == _economyPlayer;
    private bool ShowRepair => OwnSite && !_economyBuilding.Infected && !_economyBuilding.Upgrading &&
        _economyBuilding.Health < _economyBuilding.Definition.MaxHealth;
    private bool ShowCrew => OwnSite && _economyBuilding.Definition.IsWatchtower;
    private Rect2 CrewButton(Rect2 bar) => new(bar.Position.X + 5, bar.Position.Y + 5,
        bar.Size.X * 0.25f, bar.Size.Y - 10);
    private Rect2 BuildingDeleteButton(Rect2 bar) => HasBuildingUpgradeButton || ShowRepair
        ? new Rect2(bar.Position.X + bar.Size.X * 0.27f, bar.Position.Y + 5,
            bar.Size.X * 0.25f, bar.Size.Y - 10)
        : new Rect2(bar.Position.X + bar.Size.X * 0.39f, bar.Position.Y + 5,
            bar.Size.X * 0.32f, bar.Size.Y - 10);
    private Rect2 BuildingUpgradeButton(Rect2 bar) => new(bar.Position.X + bar.Size.X * 0.54f,
        bar.Position.Y + 5, bar.Size.X * 0.23f, bar.Size.Y - 10);
    private Rect2 BuildingBuildButton(Rect2 bar) => HasBuildingUpgradeButton || ShowRepair
        ? new Rect2(bar.Position.X + bar.Size.X * 0.79f, bar.Position.Y + 5,
            bar.Size.X * 0.19f, bar.Size.Y - 10)
        : new Rect2(bar.Position.X + bar.Size.X * 0.73f, bar.Position.Y + 5,
            bar.Size.X * 0.25f, bar.Size.Y - 10);
    private Rect2 SelectionPanel => new(18, CommandBar.Position.Y, 256, 48);
    private Rect2 GroupPanel => new(GetViewportRect().Size.X - 274, CommandBar.Position.Y, 256, 48);
    public bool InCommandBar(Vector2 point) => CommandBar.HasPoint(point) ||
        (_economyMode && (new Rect2(GetViewportRect().Size.X / 2 - 558, 16, 1116, 86).HasPoint(point) ||
            new Rect2(18, GetViewportRect().Size.Y - 64, GetViewportRect().Size.X - 36, 44).HasPoint(point) ||
            (_economyBuilding != null && new Rect2(18, 116, Mathf.Min(GetViewportRect().Size.X - 36, 540), 158).HasPoint(point)))) ||
        (!_economyMode && GetViewportRect().Size.X >= 1100 && ((_selectedCount > 0 && SelectionPanel.HasPoint(point)) ||
            (_groups != 0 && GroupPanel.HasPoint(point))));

    public int GroupAt(Vector2 point)
    {
        if (_buildingSelectionCount > 0 || _groups == 0 || GetViewportRect().Size.X < 1100 ||
            !GroupPanel.HasPoint(point)) return 0;
        float x = point.X - GroupPanel.Position.X - 45;
        return x < 0 || x >= 9 * 23 ? 0 : 1 + (int)(x / 23);
    }

    public int BarSlot(Vector2 point, CommandMode mode)
    {
        if (_buildingSelectionCount > 0 && mode == CommandMode.Normal)
        {
            var buildingBar = BuildingSelectionBar;
            if (ShowCrew && CrewButton(buildingBar).HasPoint(point)) return 103;
            if (ShowRepair && BuildingUpgradeButton(buildingBar).HasPoint(point)) return 102;
            if (BuildingDeleteButton(buildingBar).HasPoint(point))
                return _buildingRemovableCount > 0 ? 100 : 0;
            if (HasBuildingUpgradeButton && BuildingUpgradeButton(buildingBar).HasPoint(point))
                return CanUpgradeBuildingSelection ? 101 : 0;
            return BuildingBuildButton(buildingBar).HasPoint(point) ? 3 : 0;
        }
        if (!CommandBar.HasPoint(point)) return 0;
        if (_economyMode && mode == CommandMode.Build)
        {
            if (point.Y < CommandBar.Position.Y + 20)
            {
                float tabX = point.X - CommandBar.Position.X;
                int page = tabX >= 4 && tabX < 104 ? 0 : tabX >= 106 && tabX < 206 ? 1 :
                    tabX >= 208 && tabX < 308 ? 2 : -1;
                return page >= 0 && page != _buildPage ? 97 + page : 0;
            }
            float buildOffset = point.X - CommandBar.Position.X;
            int column = (int)(buildOffset / (CommandBar.Size.X / EconomyColumns));
            int row = point.Y < CommandBar.Position.Y + 76 ? 0 : 1;
            int index = row * EconomyColumns + column;
            if (BuildPage == 0) return index < 16 ? index + 1 : 0;
            if (BuildPage == 1) return index < 9 ? index + 17 : 0;
            return index < 7 ? index + 33 : 0;
        }
        float x = point.X - CommandBar.Position.X - 120;
        if (x < 0 || x >= 432) return 0;
        return mode == CommandMode.Build ? 1 + (int)(x / 144) : Actions[(int)(x / (432f / Actions.Length))].Slot;
    }

    internal void UpdateBuildingSelection(int count, int removable, bool confirming)
    {
        count = Math.Max(0, count);
        removable = Math.Clamp(removable, 0, count);
        if (_buildingSelectionCount == count && _buildingRemovableCount == removable &&
            _buildingSelectionConfirming == confirming) return;
        _buildingSelectionCount = count;
        _buildingRemovableCount = removable;
        _buildingSelectionConfirming = confirming;
        QueueRedraw();
    }

    internal void UpdateBuildingUpgrades(BuildingKind? source, int count, Price cost, CommandResult reason)
    {
        count = Math.Max(0, count);
        if (_buildingUpgradeSource == source && _buildingUpgradeCount == count &&
            _buildingUpgradeCost == cost && _buildingUpgradeReason == reason) return;
        _buildingUpgradeSource = source;
        _buildingUpgradeCount = count;
        _buildingUpgradeCost = cost;
        _buildingUpgradeReason = reason;
        QueueRedraw();
    }

    public static BuildingKind EconomyTool(int slot) => slot switch
    {
        1 => BuildingKind.Tent, 2 => BuildingKind.Hunter, 3 => BuildingKind.Sawmill,
        4 => BuildingKind.Quarry, 5 => BuildingKind.Farm, 6 => BuildingKind.Mill,
        7 => BuildingKind.Barracks, 8 => BuildingKind.Workshop, 9 => BuildingKind.Wall,
        10 => BuildingKind.Tower, 11 => BuildingKind.Relay, 12 => BuildingKind.Fisher,
        13 => BuildingKind.Warehouse, 14 => BuildingKind.Market,
        15 => BuildingKind.StoneWorkshop, 16 => BuildingKind.Bank,
        17 => BuildingKind.Cottage, 18 => BuildingKind.StoneHouse, 19 => BuildingKind.PowerPlant,
        20 => BuildingKind.Foundry, 21 => BuildingKind.AdvancedMill, 22 => BuildingKind.AdvancedFarm,
        23 => BuildingKind.AdvancedQuarry, 24 => BuildingKind.OilPlatform, 25 => BuildingKind.EngineeringCenter,
        33 => BuildingKind.Wall, 34 => BuildingKind.WoodWatchtower, 35 => BuildingKind.StoneWatchtower,
        36 => BuildingKind.WoodGate, 37 => BuildingKind.StoneGate, 38 => BuildingKind.Tower,
        39 => BuildingKind.StoneWall,
        _ => BuildingKind.Headquarters
    };

    public void UpdateDefense(UnitWorld world, bool muted)
    {
        if (_wave == world.Wave && _seconds == world.SecondsLeft && _phase == world.Phase &&
            _zombies == world.AssaultCount + world.PendingSpawns && _health == world.BaseHealth &&
            _assaultBlocked == world.AssaultBlocked && _mutedAudio == muted && _secondHealth == world.SecondBaseHealth && _readyMask == world.ReadyMask) return;
        _wave = world.Wave;
        _waveSize = world.WaveSize;
        _seconds = world.SecondsLeft;
        _phase = world.Phase;
        _zombies = world.AssaultCount + world.PendingSpawns;
        _assaultBlocked = world.AssaultBlocked;
        _health = world.BaseHealth;
        _secondHealth = world.SecondBaseHealth;
        _readyMask = world.ReadyMask;
        _spawned = world.TotalSpawned + world.PendingSpawns;
        _mutedAudio = muted;
        QueueRedraw();
    }

    public void UpdateCommands(CommandMode mode, UnitWorld world, UnitOrders orders)
    {
        int rangers = 0, soldiers = 0, snipers = 0, flamers = 0, rockets = 0, mechs = 0, mutants = 0;
        int waiting = 0, groups = 0;
        Unit example = null;
        bool mixed = false;
        for (int i = 1; i <= 9; i++)
            if (orders.GroupCount(i) > 0) groups |= 1 << i;
        foreach (int id in orders.Selected)
        {
            if (!world.Units.TryGetValue(id, out var unit)) continue;
            switch (unit.Definition.Type)
            {
                case UnitType.Ranger: rangers++; break;
                case UnitType.Soldier: soldiers++; break;
                case UnitType.Sniper: snipers++; break;
                case UnitType.Flamer: flamers++; break;
                case UnitType.RocketTrooper: rockets++; break;
                case UnitType.Mech: mechs++; break;
                case UnitType.Mutant: mutants++; break;
            }
            if (unit.Waiting) waiting++;
            if (example != null && (unit.CurrentOrder != example.CurrentOrder || unit.Holding != example.Holding ||
                unit.Destination != example.Destination || unit.Orders.Count != example.Orders.Count))
                mixed = true;
            if (example == null || unit.Orders.Count > example.Orders.Count) example = unit;
        }

        var composition = (rangers, soldiers, snipers, flamers, rockets, mechs, mutants);
        int health = orders.Selected.Count == 1 ? example?.Health ?? 0 : 0;
        int experience = health > 0 ? example.Experience : 0;
        int cooldown = health > 0 ? Mathf.Max(0, example.NextAttackTick - world.Tick) : 0;
        bool veteran = health > 0 && example.Veteran;
        bool burning = health > 0 && example.Burning;
        bool melee = health > 0 && example.MeleeMode;
        int bonus = health > 0 ? world.GarrisonBonus(example) : 0;
        if (_composition != composition || _singleHealth != health || _singleExperience != experience || _singleRangeBonus != bonus ||
            _singleCooldown != cooldown || _singleVeteran != veteran || _singleBurning != burning || _singleMelee != melee)
        {
            _composition = composition;
            _singleHealth = health;
            _singleExperience = experience;
            _singleCooldown = cooldown;
            _singleRangeBonus = bonus;
            _singleVeteran = veteran;
            _singleBurning = burning;
            _singleMelee = melee;
            _selectionKinds = "";
            void AddKind(string name, int count)
            {
                if (count > 0) _selectionKinds += health > 0 ? name : $"{name} {count}   ";
            }
            AddKind("游侠", rangers);
            AddKind("士兵", soldiers);
            AddKind("狙击手", snipers);
            AddKind("喷火兵", flamers);
            AddKind("火箭兵", rockets);
            AddKind("重型机甲", mechs);
            AddKind("近战变种人", mutants);
            _unitDetails = "";
            _weaponDetails = "";
            if (health > 0)
            {
                var definition = example.Definition;
                var weapon = example.Weapon;
                float rate = UnitWorld.TicksPerSecond / (float)weapon.AttackTicks;
                string shape = weapon.Shape switch
                {
                    AttackShape.Circle => $"溅射 {weapon.Radius:0.##} 格",
                    AttackShape.Cone => $"扇形 {weapon.ArcDegrees:0.#}°",
                    _ => "单体"
                };
                string rank = veteran ? "老兵" : definition.VeteranThreshold > 0
                    ? $"经验 {experience}/{definition.VeteranThreshold}" : "";
                string weaponMode = definition.Type switch
                {
                    UnitType.Sniper => "优先高威胁",
                    UnitType.RocketTrooper => melee ? "近战拳击" : "火箭炮",
                    UnitType.Flamer => "点燃 · 有友伤",
                    _ => ""
                };
                string damage = weapon.DirectDamage > 0 ? $"{weapon.DirectDamage} / {weapon.Damage}" : $"{weapon.Damage}";
                string range = weapon.MinRange > 0 ? $"{weapon.MinRange}–{weapon.AttackRange + bonus}" : $"{weapon.AttackRange + bonus:0.##}";
                if (bonus > 0) range += $"（驻军 +{bonus}）";
                _unitDetails = $"{_selectionKinds}   {rank}   生命 {health}/{definition.MaxHealth}   护甲 {definition.Defense.Physical}%   移速 {definition.MoveSpeed:0.##}   {weaponMode}" +
                    (burning ? "   燃烧中" : "");
                _weaponDetails = $"{shape}   射程 {range}   伤害 {damage}   攻速 {rate:0.##}/秒   冷却 {cooldown} 步   噪音 {weapon.NoiseRadius} 格" +
                    (weapon.BlocksOnWalls ? "   墙体阻挡" : "");
            }
            QueueRedraw();
        }

        UnitOrder first = null, second = null;
        if (example != null)
            foreach (var order in example.Orders)
            {
                if (first == null) first = order;
                else { second = order; break; }
            }
        int count = example?.Orders.Count ?? 0;
        if (_mode == mode && _activeGroup == orders.ActiveGroup && _groups == groups && _waiting == waiting &&
            _first == first && _second == second && _orderCount == count && _mixed == mixed && _holding == (example?.Holding ?? false)) return;
        _holding = example?.Holding ?? false;
        _mode = mode;
        _activeGroup = orders.ActiveGroup;
        _groups = groups;
        _waiting = waiting;
        _first = first;
        _second = second;
        _orderCount = count;
        _mixed = mixed;
        QueueRedraw();
    }

    public void UpdateBuild(int points, BuildingDefinition tool, CommandResult placement, Building building)
    {
        if (_points == points && _tool == tool && _placement == placement && _building == building &&
            (building == null || (_progress == building.ProgressTicks && _paused == building.Paused &&
                _clearing == building.Clearing && _buildingHealth == building.Health))) return;
        _points = points;
        _tool = tool;
        _placement = placement;
        _building = building;
        _buildingHealth = building?.Health ?? 0;
        _progress = building?.ProgressTicks ?? 0;
        _paused = building?.Paused ?? false;
        _clearing = building?.Clearing ?? false;
        QueueRedraw();
    }

    private void DrawCommandBar()
    {
        if (_buildingSelectionCount > 0 && _mode == CommandMode.Normal)
        {
            DrawBuildingSelectionBar();
            return;
        }
        var bar = CommandBar;
        DrawRect(bar, _ink);
        float x = bar.Position.X, y = bar.Position.Y;
        Text(x + 14, y + 30, "建造点", _muted, 14);
        Text(x + 66, y + 31, _points.ToString(), _lime, 19);
        bool build = _mode == CommandMode.Build;
        int count = build ? Tools.Length : Actions.Length;
        float width = 432f / count;
        for (int i = 0; i < count; i++)
        {
            float left = x + 120 + width * i;
            bool locked = build && i == 0 && _phase != DefensePhase.Sandbox;
            bool active = build ? _tool == Tools[i] :
                (i == 0 && _mode == CommandMode.ForceMove) || (i == 1 && _mode == CommandMode.AttackMove)
                || (i == 3 && _holding && !_mixed);
            bool disabled = build ? locked : Actions[i].Slot != 3 && _selectedCount == 0;
            string key = build ? (i + 1).ToString() : Actions[i].Key;
            string name = build ? Label(Tools[i]) : Actions[i].Label;
            DrawRect(new Rect2(left + 2, y + 4, width - 5, 40), active ? _lime : new Color("304343"));
            bool compact = !build && name.Length > 2;
            Text(left + (compact ? 7 : 12), y + 30, key, disabled ? _muted : active ? _ink : _lime, 16);
            Text(left + (compact ? 25 : 34), y + 30, name, disabled ? _muted : active ? _ink : _white, compact ? 13 : 14);
            if (build) Text(left + 104, y + 30, locked ? "已有" : Tools[i].Cost.ToString(), active ? _ink : _muted, 14);
        }

        if (GetViewportRect().Size.X < 1100) return;
        if (_selectedCount > 0)
        {
            DrawRect(SelectionPanel, _ink);
            string group = _activeGroup == 0 ? "" : $"   编队 {_activeGroup}";
            Text(32, y + 18, (_selectedCount == 1 ? _selectionKinds : $"选中 {_selectedCount} 名守军") + group, _lime, 12);
            var current = _holding ? "坚守" : _waiting == _selectedCount ? "等待开路" : OrderLabel(_first);
            var next = _second == null ? "" : $" → {OrderLabel(_second)}";
            string rest = _orderCount > 2 ? $" +{_orderCount - 2}" : "";
            Text(32, y + 39, (_mixed ? "示例  " : "") + current + next + rest, _white, 13);
        }
        if (_groups != 0)
        {
            float gx = GroupPanel.Position.X;
            DrawRect(GroupPanel, _ink);
            Text(gx + 12, y + 29, "编队", _muted, 13);
            for (int n = 1; n <= 9; n++)
            {
                bool active = n == _activeGroup;
                float nx = gx + 45 + (n - 1) * 23;
                if (active) DrawRect(new Rect2(nx, y + 10, 20, 28), _lime);
                Text(nx + 5, y + 29, n.ToString(), active ? _ink :
                    (_groups & (1 << n)) != 0 ? _white : new Color("607670"), 14);
            }
        }
    }

    private static string OrderLabel(UnitOrder order) => order?.Kind switch
    {
        UnitOrderKind.ForceMove => "强制移动",
        UnitOrderKind.Move => "移动",
        UnitOrderKind.AttackMove => "攻击移动",
        _ => "待命"
    };

    private string BuildingSelectionHint() => _buildingSelectionConfirming
        ? $"4 秒内再按 Delete 或点击确认，拆除 {_buildingRemovableCount} 座 · Esc 取消"
        : ShowRepair ? RepairHint()
        : ShowCrew ? "选中远程步兵后右键哨塔进驻 · G 选中驻军，再右键地面撤出"
        : HasBuildingUpgradeButton
            ? BuildingUpgradeHint()
            : _buildingRemovableCount == 0
                ? "选中建筑不可拆除 · Esc 取消选择"
                : "Delete 拆除或取消施工 · 双击选择屏内己方同类建筑 · Esc 取消";

    private string RepairHint()
    {
        var site = _economyBuilding;
        var price = _economyWorld.RepairCost(site);
        string cost = _economyWorld.FreeBuild ? "免费" : _economyMode ? PriceLabel(price) : $"{price.Gold} 建造点";
        var check = _economyWorld.CheckManagement(_economyPlayer, site, BuildAction.Repair);
        string status = check switch
        {
            CommandResult.Success => "R 修满",
            CommandResult.RepairCooldown => $"受击后冷却 {Mathf.CeilToInt((site.RepairAllowedTick - _economyWorld.Tick) / (float)UnitWorld.TicksPerSecond)} 秒",
            _ => Reason(check)
        };
        return $"生命 {site.Health}/{site.Definition.MaxHealth} · 维修 {cost} · {status}";
    }

    private string BuildingUpgradeHint()
    {
        var source = _buildingUpgradeSource!.Value;
        var target = EconomyRules.UpgradeTarget(source)!.Value;
        string label = $"{EconomyBuildingName(source)} → {EconomyBuildingName(target)}";
        if (!CanUpgradeBuildingSelection)
        {
            string reason = _buildingUpgradeReason switch
            {
                CommandResult.Invalid => "没有已完工的建筑",
                CommandResult.Upgrading => "建筑正在升级",
                _ => Reason(_buildingUpgradeReason, target)
            };
            return $"{label} · {reason} · Esc 取消选择";
        }
        string cost = _economyWorld.FreeBuild ? "免费升级" : $"合计 {PriceLabel(_buildingUpgradeCost)}";
        return $"{label} · 可升 {_buildingUpgradeCount} 座 · {cost} · 点击升级 · Esc 取消选择";
    }

    private string Hint()
    {
        if (_refused > 0) return _reason;
        if (_buildingSelectionCount > 0 && _mode == CommandMode.Normal) return BuildingSelectionHint();
        if (_mode == CommandMode.Edit) return "左键  放岩 / 挖岩 / 架桥 / 拆桥      右键 / Esc  退出";
        if (_mode == CommandMode.ForceMove) return "左键  强制移动    Shift  追加    右键 / Esc  退出";
        if (_mode == CommandMode.AttackMove) return "左键  攻击移动    Shift  追加    右键 / Esc  退出";
        if (_mode == CommandMode.Build && _tool == null) return _phase == DefensePhase.Sandbox
            ? "按 1～3 或点击建筑     右键 / Esc  退出建造" : "2  围墙      3  防御塔       右键 / Esc  退出建造";
        if (_building != null)
        {
            if (LocalPlayer != 0 && _building.OwnerId != LocalPlayer)
                return $"队友建筑      生命  {_building.Health} / {_building.Definition.MaxHealth}      仅所有者可管理";
            if (_clearing)
                return $"{(_paused ? "部队让位中，施工已暂停" : "等待部队让位")}      空格  {(_paused ? "恢复" : "暂停")}      X  取消并退点";
            if (_building.Definition.Kind == BuildingKind.Headquarters && _phase != DefensePhase.Sandbox)
                return "保护指挥中心      迎击五波尸潮";
            if (_building.Complete)
                return $"生命  {_building.Health} / {_building.Definition.MaxHealth}      Delete  拆除（不退款）";
            int percent = 100 * _progress / _building.Definition.BuildTicks;
            return $"施工  {percent}%      空格  {(_paused ? "恢复" : "暂停")}      X  取消并退回 {_building.Definition.Cost} 点";
        }
        if (_tool != null)
        {
            var action = _cell.HasValue && _placement != CommandResult.Success ? Reason(_placement) : "左键建造";
            return $"{Label(_tool)}  {_tool.Size} × {_tool.Size}      {action}      右键 / Esc  退出";
        }
        return _selectedCount > 0
            ? "右键  移动    Shift  追加    Ctrl + 1～9  编队    双按定位"
            : "左键  点选 / 框选    贴边 / 中键  平移    滚轮  缩放    F11  全屏";
    }

    public void UpdateMap(MapCamera camera, Vector2I? cell, Terrain? terrain, int count, int selected, Rect2? box,
        bool paths, int version)
    {
        var canvas = GetViewport().CanvasTransform;
        if (_camera != null && _cell == cell && _hasPointer == camera.Pointer.HasValue && _canvas == canvas
            && _box == box && _unitCount == count && _selectedCount == selected && _terrain == terrain
            && _paths == paths && _version == version)
            return;

        _paths = paths;
        _version = version;
        _unitCount = count;
        _selectedCount = selected;
        _box = box;
        _canvas = canvas;
        _hasPointer = camera.Pointer.HasValue;
        _camera = camera;
        _cell = cell;
        _terrain = terrain;
        QueueRedraw();
    }

    private void Text(float x, float y, string text, Color color, int size = 15) =>
        DrawString(_font, new Vector2(x, y), text, fontSize: size, modulate: color);

    public override void _Draw()
    {
        if (_camera == null) return;
        var size = GetViewportRect().Size;
        var projection = _camera.Projection;
        var accent = _building != null || _terrain is Terrain.Water or Terrain.Rock or Terrain.Gold ? new Color("ffb86b") : _lime;
        if (_box is Rect2 box)
        {
            DrawRect(box, _lime with { A = 0.15f });
            DrawRect(box, _lime, false, 1.5f);
        }
        else if (_tool == null && _cell is Vector2I cell)
        {
            Vector2 Project(Vector2 offset) => _canvas * projection.ToWorld((Vector2)cell + offset);
            Vector2[] corners = [Project(Vector2.Zero), Project(Vector2.Right), Project(Vector2.One), Project(Vector2.Down)];
            DrawColoredPolygon(corners, accent with { A = 0.4f });
            Vector2[] outline = [.. corners, corners[0]];
            DrawPolyline(outline, _ink, 5, true);
            DrawPolyline(outline, accent, 2.5f, true);
        }

        if (_economyMode) DrawEconomy(size);
        else if (_phase != DefensePhase.Sandbox) DrawDefense(size);
        else DrawSandbox(size);
        if (!_economyMode)
        {
            DrawUnitDetails(size);
            DrawCommandBar();
            DrawStatus(size, projection, accent);
        }
        if (_phase is DefensePhase.Victory or DefensePhase.Defeat) DrawResult(size);
    }

    private string WaveFront => (_wave, _camera.Projection.Isometric) switch
    {
        (1, true) => "右上", (2, true) => "右下", (3, true) => "左下", (4, true) => "右上、左下",
        (1, false) => "上方", (2, false) => "右侧", (3, false) => "下方", (4, false) => "上下两侧",
        _ => "四面"
    };

    private void DrawDefense(Vector2 size)
    {
        float right = size.X - 18;
        float middle = size.X / 2;
        DrawRect(new Rect2(18, 18, 252, 60), _ink);
        int localHealth = LocalPlayer == 2 ? _secondHealth : _health;
        Text(33, 45, LocalPlayer == 0 ? "指挥中心" : $"P{LocalPlayer} 指挥中心", _white, 16);
        int max = BuildingDefinition.Headquarters.MaxHealth;
        var healthColor = localHealth * 3 < max ? Warning : _lime;
        Text(145, 45, $"{localHealth} / {max}", healthColor, 16);
        DrawRect(new Rect2(33, 58, 220, 6), new Color("394b46"));
        DrawRect(new Rect2(33, 58, 220f * localHealth / max, 6), healthColor);
        bool prep = _phase == DefensePhase.Preparing;
        DrawRect(new Rect2(middle - 209, 18, 418, LocalPlayer == 0 ? 60 : 82), _ink);
        Text(middle - 192, 43, $"第 {_wave} / 5 波", _white, 17);
        Text(middle - 87, 43, $"{WaveFront}来袭   × {_waveSize}", Warning, 16);
        Text(middle + 110, 43, prep ? $"备战  {_seconds}s" : $"剩余 {_zombies}", prep ? _lime : Warning, 16);
        for (int i = 0; i < 5; i++)
            DrawRect(new Rect2(middle - 191 + i * 18, 58, 14, 5),
                i < _wave - 1 ? _lime : i == _wave - 1 ? Warning : new Color("51635f"));
        string hint = prep ? (LocalPlayer == 0 ? "Enter  提前迎战" : "Enter  双方确认后提前迎战")
            : _assaultBlocked ? (LocalPlayer == 2 ? "进攻受阻，请房主开路" : "进攻受阻   F3 开路")
            : LocalPlayer == 0 ? "守住指挥中心" : "至少守住一座指挥中心";
        if (LocalPlayer == 0 && !_assaultBlocked)
            hint = (prep ? "Enter 迎战" : "守住基地") + (HeavyTrial ? "   Shift+T 重开普通局" : "   Shift+T 重开重装局");
        Text(middle - 87, 66, hint, _assaultBlocked ? Warning : _muted, 13);
        Text(middle + 110, 66, _mutedAudio ? "V  已静音" : "V  音效开", _muted, 13);
        if (LocalPlayer != 0)
        {
            string Ready(int bit) => !prep ? "" : (_readyMask & bit) != 0 ? "  已确认" : "  未确认";
            Text(middle - 190, 90, $"P1 房主基地  {_health}{Ready(1)}", _white, 13);
            Text(middle + 10, 90, $"P2 来宾基地  {_secondHealth}{Ready(2)}", _white, 13);
        }
        DrawRect(new Rect2(right - 252, 18, 252, 60), _ink);
        Text(right - 237, 43, $"守军  {_selectedCount} / {_unitCount}", _lime, 15);
        Text(right - 105, 43, _waiting > 0 ? $"待开路  {_waiting}" : $"地图  v{_version}", _muted, 14);
        Text(right - 237, 65, _stats, _muted, 11);
        Text(right - 57, 65, LocalPlayer == 0 ? "F2 联机" : "F2 房间", _lime, 12);
        if (_mode == CommandMode.Edit || _paths)
        {
            DrawRect(new Rect2(right - 252, 82, 252, 30), _ink);
            Text(right - 237, 103, LocalPlayer == 2 ? "仅房主可改图" : _mode == CommandMode.Edit ? "F3   改图中" : "F3   改图", _lime, 13);
            Text(right - 115, 103, _paths ? "F4   路径开" : "F4   路径", _muted, 13);
        }
    }

    private void DrawResult(Vector2 size)
    {
        var center = size / 2;
        bool won = _phase == DefensePhase.Victory;
        var color = won ? _lime : Warning;
        DrawRect(new Rect2(Vector2.Zero, size), new Color("060e12a0"));
        DrawRect(new Rect2(center - new Vector2(200, 94), 400, 188), _ink);
        DrawRect(new Rect2(center - new Vector2(200, 94), 400, 4), color);
        Text(center.X - 159, center.Y - 33, won ? "成功抵御五波尸潮" : "指挥中心已陷落", color, 28);
        Text(center.X - 158, center.Y + 6, $"第 {_wave} 波      尸潮击杀 {_spawned - _zombies}      存活守军 {_unitCount}", _white);
        Text(center.X - 158, center.Y + 55, LocalPlayer == 0 ? "按 R 返回开局设置" : "按 F2 返回房间", _lime, 18);
    }

    private void DrawUnitDetails(Vector2 size)
    {
        string text = _selectedCount > 1 ? $"选中 {_selectedCount} 名守军" : _unitDetails;
        if (text.Length == 0 || size.X < 420) return;
        float middle = size.X / 2;
        float panelWidth = Mathf.Min(size.X - 32, 568);
        float top = LocalPlayer == 0 && _phase != DefensePhase.Sandbox ? 84 : 112;
        DrawRect(new Rect2(middle - panelWidth / 2, top, panelWidth, 48), _ink);
        int fontSize = size.X < 600 ? 10 : 13;
        Text(middle - panelWidth / 2 + 12, top + 19, text, _white, fontSize);
        Text(middle - panelWidth / 2 + 12, top + 38, _selectedCount > 1 ? _selectionKinds : _weaponDetails, _lime, fontSize);
    }

    private void DrawSandbox(Vector2 size)
    {
        DrawRect(new Rect2(18, 18, 237, 46), _ink);
        DrawRect(new Rect2(18, 18, 4, 46), _lime);
        Text(36, 49, "ZD", _lime, 23);
        Text(82, 47, "湖岸试验区", _white, 16);
        Text(176, 46, "128 × 128", _muted, 13);

        float right = size.X - 18;
        if (size.X >= 1030)
        {
            float left = (255 + right - 420 - 318) / 2;
            DrawRect(new Rect2(left, 18, 318, 46), _ink);
            Text(left + 16, 47, _mode == CommandMode.Edit ? "F3  改图中" : "F3  改图", _mode == CommandMode.Edit ? _lime : _white);
            Text(left + 108, 47, _paths ? "F4  路径开" : "F4  路径", _paths ? _lime : _white);
            Text(left + 202, 47, _waiting > 0 ? $"待开路  {_waiting}" : $"地图  v{_version}",
                _waiting > 0 ? new Color("ffb86b") : _muted);
        }
        DrawRect(new Rect2(right - 420, 18, 420, 46), _ink);
        Text(right - 404, 46, _stats, _white, 14);
        Text(right - 137, 46, $"选中  {_selectedCount} / {_unitCount}", _lime, 15);
        Text(18, 75, LocalPlayer == 0 ? "F2 联机" : "F2 房间", _lime, 12);

    }

    private void DrawStatus(Vector2 size, MapProjection projection, Color accent)
    {
        float right = size.X - 18;
        float y = size.Y - 64;
        DrawRect(new Rect2(18, y, 256, 46), _ink);
        var label = _building != null ? $"{Label(_building.Definition)}  P{_building.OwnerId}" : _terrain switch
        {
            Terrain.Grass => "草地   可通行",
            Terrain.Water => "水面   不可通行",
            Terrain.Bridge => "桥梁   减速通行",
            Terrain.Rock => "岩石   不可通行",
            Terrain.Dirt => "泥地   可通行   可建造",
            Terrain.Gold => "金矿   可通行   不可建",
            _ => _camera.Pointer is Vector2 mouse && !InCommandBar(mouse) ? "地图外" : "移动鼠标查看"
        };
        DrawCircle(new Vector2(37, y + 23), 5, _cell.HasValue ? accent : _muted);
        Text(52, y + 29, label, accent);
        Text(172, y + 29, _cell?.ToString() ?? "—", _white);

        if (size.X >= 990)
        {
            float x = size.X / 2 - 210;
            DrawRect(new Rect2(x, y, 452, 46), _ink);
            Text(x + 16, y + 29, Hint(), _refused > 0 ? new Color("ffb86b") : _white);
        }
        DrawRect(new Rect2(right - 206, y, 206, 46), _ink);
        Text(right - 190, y + 29, "Tab", _lime);
        Text(right - 147, y + 29, projection.Isometric ? "等距视角" : "正俯视角", _white);
        Text(right - 70, y + 29, _camera.Zoom.X.ToString("0%"), _muted);
    }
}
