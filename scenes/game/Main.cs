using Godot;

public enum CommandMode { Normal, ForceMove, Build, Edit, AttackMove }

public partial class Main : Node2D
{
    private TestMap _map;
    private MapCamera _camera;
    private MapHud _hud;
    private UnitView _view;
    private BattleAudio _audio;
    [Export] public bool Sandbox { get; set; }
    public bool Muted => _audio.Muted;
    private int PlayerId => _hud.LocalPlayer == 2 ? 2 : 1;
    private LanMenu _menu;
    private LanSession _session;
    internal LanSession Session => _session;
    private int _renderedVersion;
    private BuildingView _buildings;
    private BuildingDefinition _tool;
    private CommandMode _mode;
    public UnitWorld World { get; private set; }
    public UnitOrders Orders { get; private set; }

    public override void _Ready()
    {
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
        BeginSinglePlayer();
        // Sample the canvas after the camera has handled continuous movement.
        ProcessPriority = 1;
        GD.Print("ZD_BOOT_OK");
    }

    private void BeginSinglePlayer(bool heavyTrial = false)
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        world.SpawnSingleDefenders(heavyTrial);
        if (!Sandbox)
        {
            world.StartDefense();
            world.SpawnRoamers();
        }
        Bind(world, map, 0);
        _hud.HeavyTrial = heavyTrial;
    }

    private void Bind(UnitWorld world, TestMap map, int player)
    {
        if (Orders != null) GetWindow().FocusExited -= Orders.CancelDrag;
        _audio.Stop();
        _map = map;
        World = world;
        _view.LocalPlayer = _buildings.LocalPlayer = _hud.LocalPlayer = player;
        Orders = new UnitOrders(World, _camera, PlayerId, player == 0 ? null : _session.Submit);
        GetWindow().FocusExited += Orders.CancelDrag;
        _view.Setup(World, _camera, Orders);
        _buildings.Setup(World, _camera);
        World.BuildResolved += (command, result) =>
        {
            if (command.PlayerId == PlayerId) _hud.OnBuild(command, result);
        };
        World.EditResolved += _hud.OnEdit;
        SetMode(CommandMode.Normal);
        _camera.CenterOn(_camera.Projection.ToWorld(new Vector2(64, 64)));
        RebuildTerrain();
    }

    public override void _ExitTree()
    {
        _session?.Dispose();
        GetWindow().FocusExited -= Orders.CancelDrag;
        _audio.Stop();
    }

    private void ConnectRoom(string address, int port)
    {
        try
        {
            _session = address == null ? LanSession.Host(port) : LanSession.Join(address, port);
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
        if (input is not InputEventKey { Pressed: true, Echo: false } key ||
            (key.Keycode != Key.F2 && !(_menu.Opened && key.Keycode == Key.Escape))) return;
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
        if (_menu.Opened) return;
        if (_session == null && !Sandbox && input is InputEventKey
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
            if (click.ButtonIndex == MouseButton.Right && _mode != CommandMode.Normal)
            {
                SetMode(CommandMode.Normal);
                return;
            }
            if (_hud.InCommandBar(click.Position))
            {
                if (click.ButtonIndex != MouseButton.Left) return;
                int group = _hud.GroupAt(click.Position);
                if (group > 0 && _mode == CommandMode.Normal) Orders.RecallGroup(group);
                else HandleBar(_hud.BarSlot(click.Position, _mode));
                return;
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
                        Orders.Place(_tool.Kind, cell);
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
        Orders.CancelDrag();
        _tool = null;
        _mode = mode;
    }

    private void HandleBar(int slot)
    {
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
                if (!World.MatchFinished || _hud.LocalPlayer == 0) LeaveRoom(_session.Error);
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
        if (_menu.Opened || World.MatchFinished) return;
        World.Step();
        PresentStep();
    }

    private void PresentStep()
    {
        _view.CaptureEvents();
        _audio.Play(World);
        if (_map.TerrainVersion != _renderedVersion) RebuildTerrain();
        Orders.RemoveDestroyed();
        if (World.MatchFinished || (_mode is CommandMode.ForceMove or CommandMode.AttackMove && Orders.Selected.Count == 0))
            SetMode(CommandMode.Normal);
    }

    private Vector2I? HoverCell => _camera.Pointer is Vector2 mouse && !_hud.InCommandBar(mouse) ? Pick(mouse) : null;

    private Building BuildingUnder(Vector2I? cell) =>
        cell.HasValue && World.Buildings.TryGetValue(_map.BuildingAt(cell.Value), out var building) ? building : null;

    private void HandleKey(InputEventKey key)
    {
        if (key.AltPressed || key.MetaPressed) return;
        for (int n = 1; n <= 9; n++)
        {
            if (!key.IsActionPressed($"slot_{n}")) continue;
            if (_mode == CommandMode.Build)
            {
                if (!key.CtrlPressed) HandleBar(n);
            }
            else if (_mode == CommandMode.Normal)
            {
                if (key.CtrlPressed) Orders.StoreGroup(n);
                else Orders.RecallGroup(n);
            }
            return;
        }
        if (key.CtrlPressed) return;
        if (key.IsActionPressed("cancel_mode"))
        {
            if (_mode == CommandMode.Normal) Orders.ClearSelection();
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
        else if (PlayerId == 1 && key.IsActionPressed("debug_terrain"))
            SetMode(_mode == CommandMode.Edit ? CommandMode.Normal : CommandMode.Edit);
        else if (key.IsActionPressed("debug_paths")) _view.ShowPaths = !_view.ShowPaths;
        else if (key.IsActionPressed("toggle_projection"))
        {
            Orders.CancelDrag();
            _camera.ToggleProjection();
            RebuildTerrain();
        }
        else if (_mode != CommandMode.Build && key.IsActionPressed("force_move"))
            HandleBar(1);
        else if (_mode != CommandMode.Build && key.IsActionPressed("stop_units"))
            HandleBar(2);
        else if (_mode != CommandMode.Build && key.IsActionPressed("attack_move"))
            HandleBar(4);
        else if (_mode != CommandMode.Build && key.IsActionPressed("hold_position"))
            HandleBar(5);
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
        GetNode<MeshInstance2D>("Terrain").Mesh = TerrainMesh.Build(_map, _camera.Projection);
    }

    public override void _Process(double delta)
    {
        var cell = HoverCell;
        var placement = _tool != null && cell.HasValue
            ? World.CheckPlacement(PlayerId, _tool.Kind, cell.Value) : CommandResult.Outside;
        _buildings.Preview(_tool, _tool == null ? null : cell, placement == CommandResult.Success);
        _hud.UpdateBuild(World.Points(PlayerId), _tool, placement, BuildingUnder(cell));
        _hud.UpdateDefense(World, Muted);
        _hud.UpdateCommands(_mode, World, Orders);
        _hud.UpdateMap(_camera, cell, cell.HasValue ? _map[cell.Value] : null,
            World.Units.Count - World.ZombieCount, Orders.Selected.Count, Orders.SelectionBox,
            _view.ShowPaths, _map.Version);
    }
}
