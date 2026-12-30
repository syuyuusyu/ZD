using Godot;
using System;
using System.IO;

public partial class Main
{
    private DeveloperPanel _developer;
    private BuildingMapGuide _buildingGuide;
    private MapTheme _trialTheme = MapTheme.Default;
    private DeveloperOverlay _debugView;
    private int _simulationSpeed = 1;
    private int _resumeSpeed = 1;
    private int _spawnCount;
    private UnitType _spawnType;
    internal string DeveloperSavePath { get; set; }

    private void StartBuildingTrial(UnitRules rules, bool economy)
    {
        var world = economy
            ? BuildingTestMap.CreateEconomy(rules, out var map)
            : BuildingTestMap.Create(rules, out map);
        DeveloperSavePath ??= ProjectSettings.GlobalizePath(economy
            ? "user://building-economy.zds" : "user://building-trial.zds");
        _buildingGuide = new BuildingMapGuide { Visible = !economy };
        AddChild(_buildingGuide);
        MoveChild(_buildingGuide, _buildings.GetIndex());
        _buildings.OilSites = BuildingTestMap.OilSites;
        Bind(world, map, 0);
        OpenDeveloperTools();
        _developer.AddBuildingTools(ToggleBuildingGuide, BuildPlannedSites, economy);
        _developer.TogglePanel();
        _camera.MinZoom = 0.22f;
        if (economy) return;
        // Fit the 58-tile forest perimeter horizontally and the 48-tile clearing between HUD bars.
        var view = GetViewportRect().Size;
        float fit = Mathf.Min(view.X / (58 * 64), (view.Y - 245) / (48 * 32));
        _camera.Zoom = Vector2.One * Mathf.Clamp(fit, _camera.MinZoom, 0.45f);
        _camera.CenterOn(_camera.Projection.ToWorld(new Vector2(64, 64)));
    }

    private void ToggleBuildingGuide() => _buildingGuide.Visible = !_buildingGuide.Visible;

    private void BuildPlannedSites()
    {
        if (World.MatchFinished || !World.FreeBuild || !World.InstantProduction)
        {
            _developer.Notice("需要进行中的对局，并开启自由建造和瞬时生产");
            return;
        }
        int count = 0;
        foreach (var (kind, origin) in BuildingTestMap.Sites)
        {
            if (World.CheckPlacement(1, kind, origin) != CommandResult.Success) continue;
            Orders.Place(kind, origin);
            count++;
        }
        _developer.Notice($"已提交 {count} 处空位" + (_simulationSpeed == 0 ? " · 按句点推进施工" : ""));
    }

    private void OpenDeveloperTools()
    {
        DeveloperSavePath ??= ProjectSettings.GlobalizePath("user://developer-quick.zds");
        _developer = new DeveloperPanel { Name = "TrialTools" };
        AddChild(_developer);
        _debugView = new DeveloperOverlay();
        AddChild(_debugView);
        _camera.OverDeveloperPanel = _developer.Contains;
        _developer.SpeedRequested += SetDeveloperSpeed;
        _developer.StepRequested += StepDeveloperTrial;
        _developer.FillRequested += () => UseTool(World.FillDeveloperStock, "金、木、石、铁、油已补至上限");
        _developer.UnlockRequested += () => UseTool(World.UnlockDeveloperTech, "所有科技已解锁");
        _developer.FreeRequested += value => UseTool(() => World.SetFreeBuild(value),
            value ? "免费建造与训练 · 保留地形、间距、电网" : "已恢复费用及生产条件");
        _developer.InstantRequested += value => UseTool(() => World.SetInstantProduction(value),
            value ? "建造、升级、训练和研究加速完成" : "已恢复正常工期");
        _developer.SaveRequested += QuickSave;
        _developer.LoadRequested += QuickLoad;
        _developer.SpawnRequested += (type, count) =>
        {
            if (World.MatchFinished) return;
            SetMode(CommandMode.Normal);
            _spawnType = type;
            _spawnCount = count;
            _developer.Notice($"左键放置 {count} 只，右键或 Esc 取消");
            SyncDeveloperPanel();
        };
        SyncDeveloperPanel();
    }

    private void SyncDeveloperPanel() =>
        _developer.Sync(_simulationSpeed, World.InstantProduction, _spawnCount > 0, World.FreeBuild);

    private void UseTool(Action apply, string message)
    {
        if (!World.MatchFinished)
        {
            apply();
            _hud.InvalidateEconomy();
        }
        SyncDeveloperPanel();
        _developer.Notice(World.MatchFinished ? "本局已结束，可按 F9 读档" : message);
    }

    private void SetDeveloperSpeed(int speed)
    {
        if (speed is not (0 or 1 or 2 or 4 or 8)) return;
        UpdateMatchClock();
        if (speed > 0) _resumeSpeed = speed;
        _simulationSpeed = speed;
        Orders.SetPaused(speed == 0);
        _view.InterpolateMovement = speed != 0;
        if (_developer != null) SyncDeveloperPanel();
    }

    private bool DeveloperKey(InputEventKey key)
    {
        if (key.Keycode == Key.F2)
        {
            _developer.Notice("开发者试玩仅限单人");
            return true;
        }
        if (key.AltPressed || key.MetaPressed || key.CtrlPressed) return false;
        switch (key.Keycode)
        {
            case Key.F1 when key.ShiftPressed: _developer.TogglePanel(); return true;
            case Key.Period: StepDeveloperTrial(); return true;
            case Key.F5: QuickSave(); return true;
            case Key.F6 when _buildingGuide != null: ToggleBuildingGuide(); return true;
            case Key.F7 when _buildingGuide != null: BuildPlannedSites(); return true;
            case Key.T when _trialLayout != null && !key.ShiftPressed:
                _trialTheme = _trialTheme.Next();
                DrawTerrain();
                _developer.Notice(_trialTheme.Title);
                return true;
            case Key.F9: QuickLoad(); return true;
            case Key.P when Orders.Selected.Count == 0:
                SetDeveloperSpeed(_simulationSpeed == 0 ? _resumeSpeed : 0);
                return true;
            case Key.Escape when _spawnCount > 0: CancelSpawn(); return true;
        }
        if (!key.IsActionPressed("debug_paths")) return false;
        _developer.ToggleRoutes();
        return true;
    }

    private void StepDeveloperTrial()
    {
        if (World.MatchFinished) return;
        SetDeveloperSpeed(0);
        World.Step();
        PresentStep();
    }

    private void CancelSpawn()
    {
        _spawnCount = 0;
        SyncDeveloperPanel();
        _developer.Notice("已退出放置");
    }

    private bool DeveloperPointer(InputEvent input)
    {
        if (input is not InputEventMouse mouse) return false;
        if (_developer.Contains(mouse.Position)) return true;
        if (_spawnCount == 0 || input is not InputEventMouseButton { Pressed: true } click) return false;
        if (click.ButtonIndex == MouseButton.Right)
        {
            CancelSpawn();
            return true;
        }
        if (click.ButtonIndex != MouseButton.Left || _hud.InCommandBar(click.Position)) return false;
        if (Pick(click.Position) is Vector2I cell)
        {
            int placed = World.SpawnDeveloperZombies(_spawnType, _spawnCount, cell);
            _developer.Notice($"已放置 {placed}/{_spawnCount} 只 · 右键退出");
        }
        else _developer.Notice("请在地图内选择生成位置");
        return true;
    }

    private void UpdateDeveloperTools()
    {
        _developer.UpdateStats(World.Tick, World.ZombieCount);
        _view.ShowPaths = _developer.ShowRoutes;
        _debugView.UpdateView(World, Orders, _camera, _developer, _selectedBuilding, HoverCell,
            _spawnCount == 0 ? 0 : _spawnType == UnitType.Giant ? 2 : 1);
    }

    private void QuickSave()
    {
        if (World.MatchFinished)
        {
            _developer.Notice("本局已结束，已保留上次存档");
            return;
        }
        try
        {
            var bytes = World.SaveDeveloperState();
            string temp = DeveloperSavePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                File.Move(temp, DeveloperSavePath, overwrite: true);
            }
            finally { File.Delete(temp); }
            _developer.Notice($"已保存第 {World.Tick} 步 · F9 读取");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _developer.Notice("保存失败，请检查存档路径及权限");
        }
    }

    private void QuickLoad()
    {
        UnitWorld restored;
        TestMap map;
        try
        {
            using var stream = File.OpenRead(DeveloperSavePath);
            if (stream.Length > UnitWorld.DeveloperSaveLimit) throw new InvalidDataException();
            var data = new byte[(int)stream.Length];
            stream.ReadExactly(data);
            restored = UnitWorld.LoadDeveloperState(data, out map, _map.BuildingTrial);
        }
        catch (FileNotFoundException)
        {
            _developer.Notice("尚无存档，按 F5 快存");
            return;
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException
            or FormatException or ArgumentException or OverflowException)
        {
            _developer.Notice("存档损坏或不兼容，当前局未改变");
            return;
        }

        var center = _camera.GlobalPosition;
        var zoom = _camera.Zoom;
        Bind(restored, map, 0);
        _camera.Zoom = zoom;
        _camera.CenterOn(center);
        SetDeveloperSpeed(0);
        _developer.Notice($"已读取第 {World.Tick} 步 · P 继续");
    }
}
