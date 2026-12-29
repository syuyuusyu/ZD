using Godot;

public enum CommandMode { Normal, ForceMove, Build, Edit, AttackMove }

public partial class Main : Node2D
{
    private static bool _windowInitialized;
    private TestMap _map;
    private MapCamera _camera;
    private MapHud _hud;
    private UnitView _view;
    private BattleAudio _audio;
    [Export] public bool Sandbox { get; set; }
    public bool Muted => _audio.Muted;
    private int PlayerId => _hud.LocalPlayer == 2 ? 2 : 1;
    private LanMenu _menu;
    private UnitTuningMenu _tuning;
    private UnitRules _localRules = UnitRules.Default;
    private bool _unreadableFile;
    internal string RulesPath { get; set; }
    private LanSession _session;
    internal LanSession Session => _session;
    private int _renderedVersion;
    private MapLayout _trialLayout;
    private TerrainLayer _terrainLayer;
    private BuildingView _buildings;
    private BuildingDefinition _tool;
    private CommandMode _mode;
    public UnitWorld World { get; private set; }
    public UnitOrders Orders { get; private set; }

    public override void _Ready()
    {
        // Keep the player's F11 choice across restarts and leave test scenes alone.
        if (!_windowInitialized && !Sandbox && GetTree().CurrentScene == this && DisplayServer.GetName() != "headless")
        {
            _windowInitialized = true;
            // Godot removes window options from OS.GetCmdlineArgs() during startup.
            if (GetWindow().Mode == Window.ModeEnum.Windowed &&
                !System.Array.Exists(System.Environment.GetCommandLineArgs(),
                    arg => arg is "--windowed" or "-w" or "--resolution" or "--wid"))
                GetWindow().Mode = Window.ModeEnum.Fullscreen;
        }
        _camera = GetNode<MapCamera>("Camera");
        _hud = GetNode<MapHud>("Overlay/Hud");
        _audio = new BattleAudio(this);
        _view = GetNode<UnitView>("Units");
        _buildings = GetNode<BuildingView>("Buildings");
        _menu = new LanMenu();
        AddChild(_menu);
        _menu.HostRequested += port => ConnectRoom(null, port);
        _menu.JoinRequested += ConnectRoom;
        _menu.Cancelled += CancelMenu;
        _menu.LeaveRequested += () => LeaveRoom("已退出联机对局。");
        if (!Sandbox && (GetTree().CurrentScene == this || RulesPath != null))
        {
            RulesPath ??= ProjectSettings.GlobalizePath("user://units.json");
            _localRules = UnitRuleFile.Load(RulesPath, out string warning);
            _unreadableFile = warning.Length > 0;
            _camera.SetProcess(false);
            _camera.SetProcessInput(false);
            _hud.Hide();
            _tuning = new UnitTuningMenu();
            AddChild(_tuning);
            _tuning.Requested += StartWithRules;
            _tuning.Open(_localRules, warning);
        }
        else BeginSinglePlayer();
        // Sample the canvas after the camera has handled continuous movement.
        ProcessPriority = 1;
        GD.Print("ZD_BOOT_OK");
    }

    private void StartWithRules(UnitRules rules, int mode)
    {
        if (_tuning == null || World != null || _session != null || _menu.Opened) return;
        bool changed = rules.ToJson() != _localRules.ToJson();
        if (mode != 0 && _unreadableFile && changed)
        {
            _tuning.ShowError("原配置无法读取。请先备份原文件，再点保存配置以替换它。");
            return;
        }
        if (mode == 0 || changed)
        {
            try { UnitRuleFile.Save(RulesPath, rules); }
            catch (System.Exception e) when (e is System.IO.IOException or System.UnauthorizedAccessException)
            {
                _tuning.ShowError("写入失败，请检查用户目录权限或磁盘空间。原配置未更改。");
                return;
            }
        }
        _localRules = rules;
        if (mode == 0)
        {
            _unreadableFile = false;
            _tuning.Saved(rules);
            return;
        }
        if (mode == 3)
        {
            _tuning.Saved(rules);
            _tuning.Hide();
            _menu.ShowMenu();
            return;
        }
        if (mode is 6 or 7)
        {
            StartBuildingTrial(rules, economy: mode == 7);
            return;
        }
        if (mode == 5)
        {
            var map = new TestMap();
            var world = new UnitWorld(map, rules: rules);
            world.StartDeveloperTrial();
            Bind(world, map, 0);
            OpenDeveloperTools();
            return;
        }
        BeginSinglePlayer(mode == 2, mode == 4);
    }

    private void BeginSinglePlayer(bool heavyTrial = false, bool economy = false)
    {
        var map = new TestMap();
        var world = new UnitWorld(map, rules: _localRules);
        if (economy) world.StartEconomy();
        else world.SpawnSingleDefenders(heavyTrial);
        if (!Sandbox && !economy)
        {
            world.StartDefense();
            world.SpawnRoamers();
        }
        Bind(world, map, 0);
        _hud.HeavyTrial = heavyTrial;
    }

    private void Bind(UnitWorld world, TestMap map, int player)
    {
        if (_tuning != null)
        {
            _tuning.Requested -= StartWithRules;
            _tuning.Hide();
            _tuning.QueueFree();
            _tuning = null;
            _camera.SetProcess(true);
            _camera.SetProcessInput(true);
            _hud.Show();
        }
        if (Orders != null) GetWindow().FocusExited -= Orders.CancelDrag;
        _audio.Stop();
        _map = map;
        World = world;
        ClearBuildingSelection();
        _view.LocalPlayer = _buildings.LocalPlayer = _hud.LocalPlayer = player;
        Orders = new UnitOrders(World, _camera, PlayerId, player == 0 ? null : _session.Submit);
        GetWindow().FocusExited += Orders.CancelDrag;
        _view.Setup(World, _camera, Orders);
        _buildings.Setup(World, _camera);
        _buildingGuide?.Setup(map, _camera);
        World.BuildResolved += (command, result) =>
        {
            if (command.PlayerId == PlayerId) _hud.OnBuild(command, result);
        };
        World.EditResolved += _hud.OnEdit;
        if (world.EconomyEnabled)
            world.Resolved += (command, result) =>
            {
                if (command is ProductionCommand production && command.PlayerId == PlayerId) _hud.OnProduction(production, result);
                if (command is GarrisonCommand && command.PlayerId == PlayerId) _hud.OnGarrison(result);
            };
        _hud.UpdateEconomy(world, PlayerId, 0);
        SetMode(CommandMode.Normal);
        if (world.EconomyEnabled) _camera.Zoom = Vector2.One * 0.78f;
        _camera.CenterOn(_camera.Projection.ToWorld(new Vector2(64, 64)));
        RebuildTerrain();
    }

    public override void _ExitTree()
    {
        _session?.Dispose();
        if (Orders != null) GetWindow().FocusExited -= Orders.CancelDrag;
        _audio.Stop();
    }

    private void ConnectRoom(string address, int port)
    {
        try
        {
            _session = address == null ? LanSession.Host(port, _localRules, _menu.HostEconomy) : LanSession.Join(address, port);
            _menu.ShowWaiting(address == null ? $"房间已创建，等待队友加入。端口 {port}" : $"正在连接 {address}:{port}");
        }
        catch (System.Exception e) when (e is System.Net.Sockets.SocketException or System.ArgumentException)
        {
            _menu.ShowMenu(address == null ? "创建失败，请检查端口是否可用。" : "加入失败，请检查房主 IPv4 地址。");
        }
    }

    private void CancelMenu()
    {
        if (_hud.LocalPlayer == 0)
        {
            _session?.Dispose();
            _session = null;
        }
        _menu.CloseMenu();
        if (_tuning != null)
        {
            _tuning.Show();
            return;
        }
        _camera.SetProcess(true);
        _camera.SetProcessInput(true);
    }

    private void LeaveRoom(string reason)
    {
        _session?.Dispose();
        _session = null;
        if (_hud.LocalPlayer != 0) BeginSinglePlayer();
        _camera.ResetPointer();
        _camera.SetProcess(false);
        _camera.SetProcessInput(false);
        _menu.ShowMenu(reason);
    }

    public override void _Input(InputEvent input)
    {
        if (_developer != null && input is InputEventMouseButton { Pressed: false, ButtonIndex: MouseButton.Left } mouse &&
            _developer.Contains(mouse.Position)) Orders.CancelDrag();
        if (input is not InputEventKey { Pressed: true, Echo: false } key) return;
        if (_developer != null && DeveloperKey(key))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (key.Keycode == Key.F11)
        {
            GetViewport().SetInputAsHandled();
            Orders?.CancelDrag();
            _camera.ResetPointer();
            var window = GetWindow();
            window.Mode = window.Mode is Window.ModeEnum.Fullscreen or Window.ModeEnum.ExclusiveFullscreen
                ? Window.ModeEnum.Windowed : Window.ModeEnum.Fullscreen;
            return;
        }
        if (_tuning != null && !_menu.Opened)
        {
            if (key.Keycode == Key.F2)
            {
                GetViewport().SetInputAsHandled();
                _tuning.OpenLan();
            }
            return;
        }
        if (key.Keycode != Key.F2 && !(_menu.Opened && key.Keycode == Key.Escape)) return;
        GetViewport().SetInputAsHandled();
        if (_menu.Opened)
        {
            CancelMenu();
            return;
        }
        SetMode(CommandMode.Normal);
        _camera.ResetPointer();
        _camera.SetProcess(false);
        _camera.SetProcessInput(false);
        if (_session == null) _menu.ShowMenu();
        else if (World.MatchFinished) LeaveRoom("本局已结束，可以重新建房。");
        else _menu.ConfirmLeave();
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_menu.Opened || World == null) return;
        if (_developer != null && DeveloperPointer(input)) return;
        if (_session == null && !Sandbox && !World.EconomyEnabled && input is InputEventKey
            { Keycode: Key.T, ShiftPressed: true, CtrlPressed: false, AltPressed: false, MetaPressed: false, Pressed: true, Echo: false })
        {
            BeginSinglePlayer(!_hud.HeavyTrial);
            return;
        }
        if (World.MatchFinished)
        {
            if (_session == null && input is InputEventKey { Pressed: true, Echo: false } restart && restart.IsActionPressed("restart_match"))
                GetTree().ReloadCurrentScene();
            return;
        }
        if (input is InputEventKey { Pressed: true, Echo: false } key)
        {
            HandleKey(key);
            return;
        }
        if (input is InputEventMouseButton { Pressed: true } click)
        {
            // The first click can open a production panel directly over the second click.
            if (_mode == CommandMode.Normal && click.ButtonIndex == MouseButton.Left && click.DoubleClick &&
                _selectedBuilding != 0 && BuildingUnder(Pick(click.Position)) is { } same && same.Id == _selectedBuilding)
            {
                SelectBuilding(same, true);
                return;
            }
            if (World.EconomyEnabled && _selectedBuilding != 0 && click.ButtonIndex == MouseButton.Left &&
                _hud.EconomyActionAt(click.Position, out var product) is ProductionAction action)
            {
                Orders.Produce(_selectedBuilding, action, product);
                return;
            }
            if (click.ButtonIndex == MouseButton.Right && _mode != CommandMode.Normal)
            {
                SetMode(CommandMode.Normal);
                return;
            }
            if (_hud.InCommandBar(click.Position))
            {
                if (click.ButtonIndex != MouseButton.Left) return;
                int group = _hud.GroupAt(click.Position);
                if (group > 0 && _mode == CommandMode.Normal)
                {
                    ClearBuildingSelection();
                    Orders.RecallGroup(group);
                }
                else HandleBar(_hud.BarSlot(click.Position, _mode));
                return;
            }
            if (_mode == CommandMode.Normal && click.ButtonIndex is MouseButton.Left or MouseButton.Right)
            {
                if (click.ButtonIndex == MouseButton.Right && !click.ShiftPressed && Orders.Selected.Count > 0 &&
                    ClickedSite(click.Position) is { Definition.IsWatchtower: true, Complete: true } tower &&
                    tower.OwnerId == PlayerId)
                {
                    Orders.Garrison(tower.Id);
                    return;
                }
                if (click.ButtonIndex == MouseButton.Left && ClickedSite(click.Position) is { } site)
                {
                    SelectBuilding(site, click.DoubleClick);
                    return;
                }
                ClearBuildingSelection();
            }
            if (click.ButtonIndex == MouseButton.Left && _mode != CommandMode.Normal)
            {
                if (Pick(click.Position) is not Vector2I cell) return;
                switch (_mode)
                {
                    case CommandMode.ForceMove:
                    case CommandMode.AttackMove:
                        Orders.Move(click.Position, click.ShiftPressed, _mode == CommandMode.AttackMove
                            ? UnitOrderKind.AttackMove : UnitOrderKind.ForceMove);
                        if (!click.ShiftPressed) SetMode(CommandMode.Normal);
                        break;
                    case CommandMode.Build when _tool != null:
                        Orders.Place(_tool.Kind, cell, _tool.Direction);
                        break;
                    case CommandMode.Edit:
                        World.EnqueueEdit(cell, _map[cell] switch
                        {
                            Terrain.Rock => TerrainEdit.Dig,
                            Terrain.Water => TerrainEdit.BuildBridge,
                            Terrain.Bridge => TerrainEdit.RemoveBridge,
                            _ => TerrainEdit.PlaceRock
                        });
                        break;
                }
                return;
            }
        }
        if (_mode == CommandMode.Normal) Orders.Handle(input);
    }

    private void SetMode(CommandMode mode)
    {
        if (_spawnCount > 0) CancelSpawn();
        Orders.CancelDrag();
        ClearBuildingSelection();
        _tool = null;
        _hud.ResetBuildPage();
        _mode = mode;
    }

    private void HandleBar(int slot)
    {
        if (_mode == CommandMode.Normal && slot == 102)
        {
            RepairSelectedBuilding();
            return;
        }
        if (_mode == CommandMode.Normal && slot == 103)
        {
            SelectTowerCrew();
            return;
        }
        if (_mode == CommandMode.Normal && slot == 101)
        {
            UpgradeSelectedBuildings();
            return;
        }
        if (_mode == CommandMode.Normal && slot == 100)
        {
            RemoveSelectedBuildings();
            return;
        }
        if (World.EconomyEnabled && _mode == CommandMode.Build)
        {
            if (slot is >= 97 and <= 99)
            {
                _tool = null;
                _hud.SetBuildPage(slot - 97);
            }
            else if (slot is >= 1 and <= 25 or >= 33 and <= 39) _tool = World.DefinitionFor(MapHud.EconomyTool(slot));
            return;
        }
        if (slot < 1 || slot > 5) return;
        if (_mode == CommandMode.Build)
        {
            if (slot > 3 || (slot == 1 && World.BaseId != 0)) return;
            _tool = slot switch
            {
                1 => BuildingDefinition.Headquarters,
                2 => BuildingDefinition.Wall,
                _ => BuildingDefinition.Tower
            };
        }
        else if (slot == 3) SetMode(CommandMode.Build);
        else if (Orders.Selected.Count > 0)
        {
            SetMode(slot switch
            {
                1 => CommandMode.ForceMove,
                4 => CommandMode.AttackMove,
                _ => CommandMode.Normal
            });
            if (slot == 2) Orders.Stop();
            if (slot == 5) Orders.Hold();
        }
    }

    private Vector2I? Pick(Vector2 mouse) => _camera.Projection.Pick(GetCanvasTransform().AffineInverse() * mouse);

    public override void _PhysicsProcess(double delta)
    {
        if (_session != null)
        {
            _session.Pump();
            if (_session.Error != null)
            {
                if (_hud.LocalPlayer == 0 || !World.MatchFinished) LeaveRoom(_session.Error);
                return;
            }
            if (!_session.Connected) return;
            if (_hud.LocalPlayer == 0)
            {
                Bind(_session.World, _session.Map, _session.IsHost ? 1 : 2);
                _session.FrameApplied += PresentStep;
                CancelMenu();
            }
            if (_session.IsHost) _session.StepHost();
            return;
        }
        if (World == null || _menu.Opened || World.MatchFinished) return;
        for (int i = 0; i < _simulationSpeed && !World.MatchFinished; i++)
        {
            World.Step();
            PresentStep();
        }
    }

    private void PresentStep()
    {
        _view.CaptureEvents(_buildings);
        _audio.Play(World);
        if (_map.TerrainVersion != _renderedVersion) RebuildTerrain();
        else _terrainLayer?.SetTime(World.Tick * 0.05f);
        Orders.RemoveDestroyed();
        RefreshBuildingSelection();
        if (World.MatchFinished || (_mode is CommandMode.ForceMove or CommandMode.AttackMove && Orders.Selected.Count == 0))
            SetMode(CommandMode.Normal);
    }

    private Vector2I? HoverCell => _camera.Pointer is Vector2 mouse && !_hud.InCommandBar(mouse) &&
        _developer?.Contains(mouse) != true ? Pick(mouse) : null;

    private Building BuildingUnder(Vector2I? cell) =>
        cell.HasValue && World.Buildings.TryGetValue(_map.BuildingAt(cell.Value), out var building) ? building : null;

    private Building ClickedSite(Vector2 screen)
    {
        var projection = _camera.Projection;
        var point = GetCanvasTransform().AffineInverse() * screen;
        var ground = BuildingUnder(projection.Pick(point));
        if (!World.EconomyEnabled || !projection.Isometric || ground?.Definition.IsWatchtower == true)
            return ground;
        // The lookout deck is well above its ground tile. Probe only the
        // short column below the cursor, never the full list of buildings.
        for (int height = 64; height > 0; height -= 8)
        {
            var candidate = BuildingUnder(projection.Pick(point + Vector2.Down * height));
            if (candidate is not { Definition.IsWatchtower: true, Complete: true }) continue;
            var offset = point - projection.ToWorld(candidate.Center);
            if (Mathf.Abs(offset.X) <= 24 && offset.Y is >= -70 and <= 0) return candidate;
        }
        return ground;
    }

    private void HandleKey(InputEventKey key)
    {
        if (key.AltPressed || key.MetaPressed) return;
        if (_mode == CommandMode.Normal && _selectedBuilding != 0 && !key.CtrlPressed)
        {
            if (key.Keycode == Key.R) { RepairSelectedBuilding(); return; }
            if (key.Keycode == Key.G) { SelectTowerCrew(); return; }
        }
        if (_mode == CommandMode.Build && World.EconomyEnabled && key.Keycode is Key.Pageup or Key.Pagedown)
        {
            HandleBar(97 + (_hud.BuildPage + (key.Keycode == Key.Pagedown ? 1 : 2)) % 3);
            return;
        }
        if (_mode == CommandMode.Build && _tool is { IsGate: true } && !key.CtrlPressed && key.Keycode == Key.R)
        {
            _tool = _tool with { Direction = (GateDirection)(((int)_tool.Direction + 1) % 4) };
            return;
        }
        if (_mode == CommandMode.Build && World.EconomyEnabled && !key.CtrlPressed &&
            key.Keycode is Key.Key0 or Key.Kp0 or Key.E or Key.F or Key.G or Key.M or Key.H or Key.N)
        {
            _hud.ResetBuildPage();
            HandleBar(key.Keycode switch { Key.N => 16, Key.H => 15, Key.M => 14, Key.G => 13, Key.F => 12, Key.E => 11, _ => 10 });
            return;
        }
        for (int n = 1; n <= 9; n++)
        {
            if (!key.IsActionPressed($"slot_{n}")) continue;
            if (_mode == CommandMode.Build)
            {
                if (!key.CtrlPressed) HandleBar(World.EconomyEnabled ? n + 16 * _hud.BuildPage : n);
            }
            else if (_mode == CommandMode.Normal)
            {
                if (key.CtrlPressed) Orders.StoreGroup(n);
                else { ClearBuildingSelection(); Orders.RecallGroup(n); }
            }
            return;
        }
        if (key.CtrlPressed) return;
        if (key.IsActionPressed("cancel_mode"))
        {
            if (_mode == CommandMode.Normal) { ClearBuildingSelection(); Orders.ClearSelection(); }
            else SetMode(CommandMode.Normal);
        }
        else if (key.IsActionPressed("toggle_sound")) _audio.Toggle();
        else if (key.IsActionPressed("start_wave"))
        {
            if (_session == null) World.RequestWave();
            else if (World.Phase == DefensePhase.Preparing) Orders.ConfirmWave();
        }
        else if (key.IsActionPressed("build_menu"))
            SetMode(_mode == CommandMode.Build ? CommandMode.Normal : CommandMode.Build);
        else if (!World.EconomyEnabled && PlayerId == 1 && key.IsActionPressed("debug_terrain"))
            SetMode(_mode == CommandMode.Edit ? CommandMode.Normal : CommandMode.Edit);
        else if (key.IsActionPressed("debug_paths")) _view.ShowPaths = !_view.ShowPaths;
        else if (key.IsActionPressed("toggle_projection"))
        {
            Orders.CancelDrag();
            _camera.ToggleProjection();
            DrawTerrain();
        }
        else if (_mode != CommandMode.Build && key.IsActionPressed("force_move"))
            HandleBar(1);
        else if (_mode != CommandMode.Build && key.IsActionPressed("stop_units"))
            HandleBar(2);
        else if (_mode != CommandMode.Build && key.IsActionPressed("attack_move"))
            HandleBar(4);
        else if (_mode != CommandMode.Build && key.IsActionPressed("hold_position"))
            HandleBar(5);
        else if (_mode == CommandMode.Normal && _selectedBuildings.Count > 0 && key.IsActionPressed("demolish"))
            RemoveSelectedBuildings();
        else if (_mode is CommandMode.Normal or CommandMode.Build && BuildingUnder(HoverCell) is { } building)
        {
            if (key.IsActionPressed("pause_site") && !building.Complete)
                Orders.Manage(building.Paused ? BuildAction.Resume : BuildAction.Pause, building.Id);
            if (key.IsActionPressed("cancel_site") && !building.Complete)
                Orders.Manage(BuildAction.Cancel, building.Id);
            if (key.IsActionPressed("demolish") && building.Complete && building.Id != World.BaseId && building.Id != World.SecondBaseId)
                Orders.Manage(BuildAction.Demolish, building.Id);
        }
    }

    private void RebuildTerrain()
    {
        _renderedVersion = _map.TerrainVersion;
        _trialLayout = _map.BuildingTrial ? BuildingTestMap.Describe(_map) : null;
        DrawTerrain();
    }

    private void DrawTerrain()
    {
        var terrain = GetNode<MeshInstance2D>("Terrain");
        var previous = _terrainLayer;
        _terrainLayer = _trialLayout == null ? null : _trialTheme.Build(_trialLayout, _camera.Projection);
        previous?.Free();
        terrain.Mesh = _terrainLayer == null ? TerrainMesh.Build(_map, _camera.Projection) : null;
        if (_terrainLayer == null) return;
        _terrainLayer.SetTime(World.Tick * 0.05f);
        terrain.AddChild(_terrainLayer);
    }

    public override void _Process(double delta)
    {
        if (World == null) return;
        if (_developer != null) UpdateDeveloperTools();
        if (_confirmRemovalUntil != 0 && Time.GetTicksMsec() >= _confirmRemovalUntil)
        {
            _confirmRemovalUntil = 0;
            _hud.UpdateBuildingSelection(_selectedBuildings.Count, _removableBuildings.Count, false);
        }
        _hud.UpdateEconomy(World, PlayerId, _selectedBuilding);
        var cell = HoverCell;
        var placement = _tool != null && cell.HasValue
            ? World.CheckPlacement(PlayerId, _tool.Kind, cell.Value, _tool.Direction) : CommandResult.Outside;
        _buildings.Preview(_tool, _tool == null ? null : cell, placement == CommandResult.Success, _selectedBuilding);
        _hud.UpdateBuild(World.Points(PlayerId), _tool, placement, BuildingUnder(cell));
        _hud.UpdateDefense(World, Muted);
        _hud.UpdateCommands(_mode, World, Orders);
        _hud.UpdateMap(_camera, cell, cell.HasValue ? _map[cell.Value] : null,
            World.Units.Count - World.ZombieCount, Orders.Selected.Count, Orders.SelectionBox,
            _view.ShowPaths, _map.Version);
    }
}
