using Godot;
using System;

public partial class MapHud : Node2D
{
    private readonly Font _font = new SystemFont { FontWeight = 550, FontNames = ["PingFang SC", "Microsoft YaHei", "Noto Sans CJK SC"] };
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
    private int _inspectedEnemyId;
    private int _buildingSelectionCount;
    private UnitType? _selectionUnitType;
    private BuildingKind? _selectionBuildingType;
    private int _selectionTypeIndex, _selectionTypeCount;
    private int _buildingRemovableCount;
    private bool _buildingSelectionConfirming;
    private BuildingKind? _buildingUpgradeSource;
    private int _buildingUpgradeCount;
    private Price _buildingUpgradeCost;
    private CommandResult _buildingUpgradeReason;
    private bool _paths;
    private CommandMode _mode;
    private bool _mixed, _holding, _mutedAudio, _assaultBlocked;
    private int _wave, _waveCount, _waveSize, _seconds, _zombies, _actualAlive, _health, _secondHealth, _readyMask, _spawned, _buildingHealth, _waveDirection;
    private bool _waveWarning, _survivalMode;
    private DefensePhase _phase;
    private static readonly Color Warning = new("ff9066");
    private int _version;
    private double _refused;
    private double _noticeTime;
    private string _notice;
    private bool _noticeError;

    internal void ShowNotice(string message, bool error = false, double seconds = 4)
    {
        _notice = message;
        _noticeError = error;
        _noticeTime = seconds;
        QueueRedraw();
    }
    private string _reason;
    private int _points;
    private BuildingDefinition _tool;
    private CommandResult _placement;
    private Building _building;
    private int _progress;
    private bool _paused;
    private bool _clearing;
    private bool _economyMode;
    public int LocalPlayer { get; set; }
    public bool HeavyTrial { get; set; }

    public override void _Process(double delta)
    {
        if (_noticeTime > 0 && (_noticeTime -= delta) <= 0) QueueRedraw();
        if (_economyNoticeTime > 0 && (_economyNoticeTime = Math.Max(0, _economyNoticeTime - delta)) == 0) QueueRedraw();
        if (_refused > 0 && (_refused -= delta) <= 0) QueueRedraw();
    }

    public void OnEdit(Vector2I cell, bool accepted)
    {
        _reason = "该格已被占用或地形已改变，无法修改";
        _refused = accepted ? 0 : 1.5;
        QueueRedraw();
    }

    public void OnBuild(BuildCommand command, CommandResult result)
    {
        if (command.Action == BuildAction.RepairAll)
        {
            ShowNotice(result switch
            {
                CommandResult.Success => "已修复当前资源能修满的己方建筑",
                CommandResult.Undamaged => "当前没有可维修的己方建筑",
                CommandResult.RepairCooldown => "受损建筑尚在维修冷却中",
                CommandResult.Duplicate => "全局维修指令已处理",
                _ => Reason(result)
            }, result != CommandResult.Success, 2);
            return;
        }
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
        CommandResult.Duplicate when EconomyRules.IsWonder(kind) => $"全队已有{EconomyBuildingName(kind)}或正在施工",
        CommandResult.Duplicate => "相同生产指令已处理，未重复入队",
        CommandResult.BadTerrain when kind is BuildingKind.Farm or BuildingKind.Fisher => "该建筑需要草地",
        CommandResult.BadTerrain => "地形不可建造",
        CommandResult.NeedsWood => "伐木场需紧邻森林，斜角不算",
        CommandResult.NeedsMineral => "采石场需紧邻石、铁或金矿，斜角不算",
        CommandResult.NeedsGrass => "农场中心 2×2 需要草地",
        CommandResult.Occupied => "占地内有丧尸或建筑",
        CommandResult.NoExit => "施工会封住基地唯一出口，无法建造",
        CommandResult.WallTooThick => "墙最多两层，请隔一格再建",
        CommandResult.Outside => "超出可建区域",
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
        CommandResult.OilMargin => "油田四周须留 1 格（含斜角），输电塔可贴建",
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

    private bool HasBuildingUpgradeButton => _economyMode && _buildingSelectionCount > 1 &&
        _buildingUpgradeSource is BuildingKind kind && EconomyRules.UpgradeTarget(kind).HasValue;
    private bool CanUpgradeBuildingSelection => HasBuildingUpgradeButton &&
        _buildingUpgradeCount > 0 && _buildingUpgradeReason == CommandResult.Success;
    private bool OwnSite => _buildingSelectionCount == 1 && _economyBuilding is { Complete: true } &&
        _economyBuilding.OwnerId == _economyPlayer;
    internal bool ShowRepair => OwnSite && !_economyBuilding.Infected && !_economyBuilding.Upgrading &&
        _economyBuilding.Health < _economyBuilding.Definition.MaxHealth;
    private bool ShowCrew => OwnSite && _economyBuilding.Definition.IsWatchtower;
    // Keep the fourth production shortcut on facilities that already use R.
    internal Key RepairKey => ProductionKey(3, out _) == null ? Key.R : Key.Y;

    internal void UpdateSelectionType(UnitType? unit, BuildingKind? building, int index, int count)
    {
        if (_selectionUnitType == unit && _selectionBuildingType == building &&
            _selectionTypeIndex == index && _selectionTypeCount == count) return;
        _selectionUnitType = unit;
        _selectionBuildingType = building;
        _selectionTypeIndex = index;
        _selectionTypeCount = count;
        QueueRedraw();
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
        39 => BuildingKind.StoneWall, 40 => BuildingKind.CrystalPalace,
        41 => BuildingKind.ImmortalsAcademy, 42 => BuildingKind.VictoryMemorial,
        43 => BuildingKind.SolarAirship, 44 => BuildingKind.AtlasConverter,
        45 => BuildingKind.LookoutTower, 46 => BuildingKind.RadarTower,
        47 => BuildingKind.WoodenTrap, 48 => BuildingKind.IronTrap,
        _ => BuildingKind.Headquarters
    };

    public void UpdateDefense(UnitWorld world, bool muted)
    {
        int remaining = world.AssaultCount + world.PendingSpawns + world.PendingDoomSpawns;
        if (_wave == world.Wave && _seconds == world.SecondsLeft && _phase == world.Phase &&
            _zombies == remaining && _actualAlive == world.AssaultCount && _waveCount == world.WaveCount &&
            _waveDirection == world.WaveDirection && _waveWarning == world.WaveWarning &&
            _survivalMode == (world.Difficulty != HordeDifficulty.Trial) && _health == world.BaseHealth &&
            _assaultBlocked == world.AssaultBlocked && _mutedAudio == muted && _secondHealth == world.SecondBaseHealth && _readyMask == world.ReadyMask) return;
        _wave = world.Wave;
        _waveCount = world.WaveCount;
        _waveSize = world.WaveSize;
        _seconds = world.SecondsLeft;
        _waveDirection = world.WaveDirection;
        _waveWarning = world.WaveWarning;
        _survivalMode = world.Difficulty != HordeDifficulty.Trial;
        _phase = world.Phase;
        _zombies = remaining;
        _actualAlive = world.AssaultCount;
        _assaultBlocked = world.AssaultBlocked;
        _health = world.BaseHealth;
        _secondHealth = world.SecondBaseHealth;
        _readyMask = world.ReadyMask;
        _spawned = world.TotalSpawned + world.DoomAssaultSpawned + world.MobilizedCount;
        _mutedAudio = muted;
        QueueRedraw();
    }

    public void UpdateCommands(CommandMode mode, UnitWorld world, UnitOrders orders)
    {
        int enemyId = orders.InspectedEnemy?.Id ?? 0;
        bool changed = _inspectedEnemyId != enemyId || !_selection.SetEquals(orders.Selected);
        if (_mode != mode || _lastPointer != _camera?.Pointer || _activeGroup != orders.ActiveGroup || changed)
        {
            _mode = mode;
            _lastPointer = _camera?.Pointer;
            _activeGroup = orders.ActiveGroup;
            if (changed)
            {
                _inspectedEnemyId = enemyId;
                if (!_filteredSelection.SetEquals(orders.Selected)) _filteredFrom.Clear();
                _selection.Clear();
                _selection.UnionWith(orders.Selected);
                _rosterRow = 0;
            }
            QueueRedraw();
        }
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

    private static string OrderLabel(UnitOrder order) => order?.Kind switch
    {
        UnitOrderKind.ForceMove => "强制移动",
        UnitOrderKind.Move => "移动",
        UnitOrderKind.AttackMove => "攻击移动",
        UnitOrderKind.AttackUnit => "锁定攻击",
        UnitOrderKind.Patrol => "巡逻",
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
            CommandResult.Success => $"{RepairKey} 修满",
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
        if (_buildingSelectionCount > 0 && _mode == CommandMode.Normal)
            return (_selectedCount > 0 ? "左键点可见丧尸锁定攻击 · " : "") + BuildingSelectionHint();
        if (_mode == CommandMode.Edit) return "左键  放岩 / 挖岩 / 架桥 / 拆桥      右键 / Esc  退出";
        if (_mode == CommandMode.ForceMove) return "左键  强制移动    Shift  追加    右键 / Esc  退出";
        if (_mode == CommandMode.AttackMove) return "左键  攻击移动    Shift  追加    右键 / Esc  退出";
        if (_mode == CommandMode.Patrol) return "左键  往返巡逻    Shift + 左键  追加巡逻点    右键 / Esc  退出选点";
        if (_mode == CommandMode.Build && _tool == null) return _phase == DefensePhase.Sandbox
            ? "按 1～3 或点击建筑     右键 / Esc  退出建造" : "2  围墙      3  防御塔       右键 / Esc  退出建造";
        if (_building != null)
        {
            if (LocalPlayer != 0 && _building.OwnerId != LocalPlayer)
                return $"队友建筑      生命  {_building.Health} / {_building.Definition.MaxHealth}      仅所有者可管理";
            if (_clearing)
                return $"{(_paused ? "部队让位中，施工已暂停" : "等待部队让位")}      Shift+空格  {(_paused ? "恢复" : "暂停")}      X  取消并退点";
            if (_building.Definition.Kind == BuildingKind.Headquarters && _phase != DefensePhase.Sandbox)
                return _survivalMode
                    ? "保护指挥中心      迎击 100 天尸潮 · 清完终潮或守满 100 天即胜"
                    : "保护指挥中心      迎击短局尸潮";
            if (_building.Complete)
                return $"生命  {_building.Health} / {_building.Definition.MaxHealth}      Delete  拆除（不退款）";
            int percent = 100 * _progress / _building.Definition.BuildTicks;
            return $"施工  {percent}%      Shift+空格  {(_paused ? "恢复" : "暂停")}      X  取消并退回 {_building.Definition.Cost} 点";
        }
        if (_tool != null)
        {
            var action = _cell.HasValue && _placement != CommandResult.Success ? Reason(_placement) : "左键建造";
            return $"{Label(_tool)}  {_tool.Size} × {_tool.Size}      {action}      右键 / Esc  退出";
        }
        return _selectedCount > 0
            ? "左键点可见丧尸  锁定攻击/追击    右键  移动    Shift  追加    Ctrl + 1～9  编队    双按定位"
            : "左键  点选 / 框选    贴边 / 中键  平移    滚轮  缩放    F11  全屏";
    }

    public void UpdateMap(MapCamera camera, Vector2I? cell, Terrain? terrain, int count, int selected, Rect2? box,
        bool paths, int version)
    {
        SetCursor(camera.Pointer.HasValue && _phase is not (DefensePhase.Victory or DefensePhase.Defeat)
            ? CursorFor(cell.HasValue, box.HasValue) : null);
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
        if (_mode == CommandMode.Normal && _orders?.Selected.Count == 0)
            DrawRallyPoints();
        if (_box is Rect2 box)
        {
            DrawRect(box, MatchMint with { A = 0.11f });
            DrawRect(box, _ink, false, 3);
            DrawRect(box, MatchMint, false, 1);
            float arm = Mathf.Min(11, Mathf.Min(box.Size.X, box.Size.Y) / 3);
            if (arm >= 3)
            {
                ReadOnlySpan<Vector2> signs = [Vector2.One, -Vector2.One, new(1, -1), new(-1, 1)];
                foreach (var sign in signs)
                {
                    var corner = box.GetCenter() - sign * box.Size / 2;
                    DrawLine(corner, corner + Vector2.Right * sign.X * arm, MatchMint, 3);
                    DrawLine(corner, corner + Vector2.Down * sign.Y * arm, MatchMint, 3);
                }
            }
        }
        else if (_mode == CommandMode.Build && _tool != null && _cell is Vector2I origin &&
            _economyWorld?.Fog is { } fog)
        {
            // The world preview is under the fog. Show only the intended footprint above it.
            var tint = _placement == CommandResult.Success ? new Color("81ed8e") : new Color("ff6659");
            for (int i = 0; i < _tool.CellCount; i++)
            {
                var tile = _tool.CellAt(origin, i);
                if (fog.IsVisible(tile)) continue;
                if (_tool.IsGate) DrawMapOutline(tile, 1, tint);
                else
                {
                    DrawMapOutline(origin, _tool.Size, tint);
                    break;
                }
            }
        }
        else if (_mode == CommandMode.Edit && _cell is Vector2I cell)
        {
            var accent = _building != null || _terrain is Terrain.Water or Terrain.Rock or Terrain.Gold ? new Color("ffb86b") : _lime;
            DrawMapOutline(cell, 1, accent);
        }

        DrawDeck(size);
        if (_phase is DefensePhase.Victory or DefensePhase.Defeat) DrawResult(size);
        if (_noticeTime > 0)
        {
            float scale = ScaleFor(size);
            DrawSetTransform(new Vector2(size.X / 2, 0), 0, Vector2.One * scale);
            float half = _font.GetStringSize(_notice, fontSize: 19).X / 2;
            Panel(new Rect2(-half - 22, 100, 2 * half + 44, 44));
            Text(-half, 129, _notice, _noticeError ? Warning : MatchMint, 19);
            DrawSetTransform(Vector2.Zero, 0, Vector2.One);
        }
    }

    // Draw only the player's order above the fog, without revealing the destination tile.
    private void DrawRallyPoints()
    {
        for (int i = 0; i < _rallyBuildings.Count; i++)
        {
            var site = _rallyBuildings[i];
            if (site.RallyPoint is not Vector2 target) continue;
            Vector2 from = _canvas * _camera.Projection.ToWorld(site.Center);
            Vector2 to = _canvas * _camera.Projection.ToWorld(target);
            DrawLine(from, to, _ink, 4, true);
            DrawLine(from, to, MatchGold, 2, true);
            DrawCircle(to, 7, _ink);
            DrawCircle(to, 5, MatchGold, false, 2, true);
            HudIcon(new Rect2(to - new Vector2(9, 31), Vector2.One * 34), "flag");
        }
    }

    private void DrawMapOutline(Vector2I origin, int size, Color accent)
    {
        Vector2 Project(Vector2 offset) => _canvas * _camera.Projection.ToWorld((Vector2)origin + offset * size);
        Vector2[] corners = [Project(Vector2.Zero), Project(Vector2.Right), Project(Vector2.One), Project(Vector2.Down)];
        DrawColoredPolygon(corners, accent with { A = 0.4f });
        Vector2[] outline = [.. corners, corners[0]];
        DrawPolyline(outline, _ink, 5, true);
        DrawPolyline(outline, accent, 2.5f, true);
    }

    private string WaveFront => (_waveDirection, _camera.Projection.Isometric) switch
    {
        (0, true) => "右上", (1, true) => "右下", (2, true) => "左下", (4, true) => "右上、左下",
        (0, false) => "上方", (1, false) => "右侧", (2, false) => "下方", (4, false) => "上下两侧",
        (3, true) => "左上", (3, false) => "左侧",
        (6, true) => "右下、左上", (6, false) => "左右两侧",
        _ => "四面"
    };

    private void DrawResult(Vector2 size)
    {
        var center = size / 2;
        bool won = _phase == DefensePhase.Victory;
        var color = won ? _lime : Warning;
        DrawRect(new Rect2(Vector2.Zero, size), new Color("060e12a0"));
        DrawRect(new Rect2(center - new Vector2(200, 94), 400, 188), _ink);
        DrawRect(new Rect2(center - new Vector2(200, 94), 400, 4), color);
        Text(center.X - 159, center.Y - 33, won ? (_survivalMode ? "成功守住百日尸潮" : "成功抵御短局尸潮") : "指挥中心已陷落", color, 28);
        Text(center.X - 158, center.Y + 6, $"第 {_wave}/{_waveCount} 波      尸潮击杀 {Math.Max(0, _spawned - _actualAlive)}      存活守军 {_unitCount}", _white);
        Text(center.X - 158, center.Y + 55, LocalPlayer == 0 ? "按 R 返回开局设置" : "按 F2 返回房间", _lime, 18);
    }
}
