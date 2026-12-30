using Godot;
using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

public partial class Main
{
    internal string SaveDirectory { get; set; }
    private const int LocalSaveVersion = 0x5A444C01;
    private const int ViewLimit = 5 * 1024 * 1024;
    private static bool _checkedLaunchSave;

    private void SetupSavedGames()
    {
        SaveDirectory ??= ProjectSettings.GlobalizePath("user://saves");
        _tuning.LoadRequested += LoadGame;
        try { _tuning.SetSaveFiles(SaveFiles()); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _tuning.ShowError("无法读取存档目录，请检查访问权限。");
        }
        // Only at launch. Shift+R must still return to setup after a reproduction run.
        if (_checkedLaunchSave || GetTree().CurrentScene != this) return;
        _checkedLaunchSave = true;
        const string prefix = "--load-save=";
        string option = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith(prefix, StringComparison.Ordinal));
        if (option != null)
        {
            string name = option[prefix.Length..];
            LoadGame(name == "latest" ? null : name);
        }
    }

    private string[] SaveFiles()
    {
        if (!Directory.Exists(SaveDirectory)) return [];
        return new DirectoryInfo(SaveDirectory).EnumerateFiles("*.zds")
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .ThenByDescending(file => file.Name, StringComparer.Ordinal)
            .Select(file => file.Name).ToArray();
    }

    private bool SavedGameKey(InputEventKey key)
    {
        if (key.Keycode is not (Key.F5 or Key.F9) || key.AltPressed || key.MetaPressed ||
            key.CtrlPressed || key.ShiftPressed || Sandbox || _session != null || _menu.Opened || _developer != null)
            return false;
        if (_tuning != null)
        {
            if (key.Keycode != Key.F9 || !_tuning.CanQuickLoad) return false;
        }
        else if (_map?.RandomEconomy != true) return false;
        if (key.Keycode == Key.F5) SaveGame();
        else LoadGame(null);
        return true;
    }

    // Local presentation and controls stay outside the authoritative world format.
    private byte[] SaveView()
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(_formalGame);
        writer.Write((byte)(_trialTheme == MapTheme.City ? 1 : _trialTheme == MapTheme.LastLights ? 2 : 0));
        writer.Write(_elapsedMs);
        writer.Write(_camera.Projection.Isometric);
        writer.Write(_camera.GlobalPosition.X);
        writer.Write(_camera.GlobalPosition.Y);
        writer.Write(_camera.Zoom.X);
        writer.Write((byte)Orders.ActiveGroup);
        for (int group = 0; group <= 9; group++)
        {
            writer.Write(group == 0 ? Orders.Selected.Count : Orders.GroupCount(group));
            foreach (int id in group == 0 ? Orders.Selected : Orders.GroupMembers(group)) writer.Write(id);
        }
        writer.Write(_selectedBuildings.Count);
        foreach (int id in _selectedBuildings) writer.Write(id);
        return buffer.ToArray();
    }

    private void SaveGame()
    {
        try
        {
            UpdateMatchClock();
            byte[] view = SaveView();
            byte[] state = World.SaveGameState();
            Directory.CreateDirectory(SaveDirectory);
            int day = Math.Min(MapHud.DisplayedDay(World.Tick), UnitWorld.SurvivalDays);
            string stem = FormattableString.Invariant($"ZD-{DateTime.Now:yyyyMMdd-HHmmss-fff}-第{day}天-步{World.Tick}");
            string path = Path.Combine(SaveDirectory, stem + ".zds");
            for (int i = 1; File.Exists(path); i++)
                path = Path.Combine(SaveDirectory, $"{stem}-{i:D3}.zds");
            string temp = Path.Combine(SaveDirectory, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                using (var file = new FileStream(temp, FileMode.CreateNew, System.IO.FileAccess.Write, FileShare.None))
                using (var writer = new BinaryWriter(file))
                {
                    writer.Write(LocalSaveVersion);
                    writer.Write(view.Length);
                    writer.Write(view);
                    writer.Write(SHA256.HashData(view));
                    writer.Write(state);
                    file.Flush(flushToDisk: true);
                }
                File.Move(temp, path);
            }
            finally { File.Delete(temp); }
            GD.Print($"ZD_SAVED {path}");
            _hud.ShowSaveNotice($"已保存   {Path.GetFileName(path)}");
        }
        catch (Exception e) when (SaveError(e))
        {
            GD.Print($"ZD_SAVE_FAILED {e.Message}");
            _hud.ShowSaveNotice("保存失败，原有存档已保留。请检查磁盘空间和目录权限。", true);
        }
    }

    private static bool SaveError(Exception e) => e is IOException or UnauthorizedAccessException
        or InvalidDataException or ArgumentException or FormatException or OverflowException or InvalidOperationException;

    private void LoadGame(string name)
    {
        UnitWorld restored;
        TestMap map;
        bool formal, isometric;
        ulong elapsed;
        MapTheme theme;
        Vector2 center;
        float zoom;
        int activeGroup;
        int[][] groups = new int[10][];
        int[] buildings;
        try
        {
            name ??= SaveFiles().FirstOrDefault();
            if (name == null) throw new FileNotFoundException();
            if (Path.GetFileName(name) != name || !name.EndsWith(".zds", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException();
            using var file = File.OpenRead(Path.Combine(SaveDirectory, name));
            using var reader = new BinaryReader(file);
            if (reader.ReadInt32() != LocalSaveVersion) throw new InvalidDataException("存档版本不兼容");
            int length = reader.ReadInt32();
            if (length is <= 0 or > ViewLimit) throw new InvalidDataException();
            var view = reader.ReadBytes(length);
            if (!SHA256.HashData(view).AsSpan().SequenceEqual(reader.ReadBytes(SHA256.HashSizeInBytes)))
                throw new InvalidDataException("镜头或编队数据损坏");
            long remaining = file.Length - file.Position;
            if (remaining is <= 0 or > UnitWorld.GameSaveLimit) throw new InvalidDataException();
            restored = UnitWorld.LoadGameState(reader.ReadBytes((int)remaining), out map);

            using var input = new BinaryReader(new MemoryStream(view, writable: false));
            formal = input.ReadBoolean();
            theme = input.ReadByte() switch
            {
                0 => MapTheme.Default, 1 => MapTheme.City, 2 => MapTheme.LastLights,
                _ => throw new InvalidDataException()
            };
            elapsed = input.ReadUInt64();
            isometric = input.ReadBoolean();
            center = new Vector2(input.ReadSingle(), input.ReadSingle());
            zoom = input.ReadSingle();
            activeGroup = input.ReadByte();
            if (elapsed / 1000 > int.MaxValue || !center.IsFinite() || !float.IsFinite(zoom) ||
                zoom < _camera.MinZoom || zoom > 2.5f || activeGroup > 9) throw new InvalidDataException();

            int[] ReadIds(int limit)
            {
                int count = input.ReadInt32();
                if (count < 0 || count > limit) throw new InvalidDataException();
                int[] ids = new int[count];
                for (int i = 0; i < count; i++) ids[i] = input.ReadInt32();
                return ids;
            }
            for (int i = 0; i < groups.Length; i++)
            {
                groups[i] = ReadIds(restored.Units.Count);
                foreach (int id in groups[i])
                    if (!restored.Units.TryGetValue(id, out var unit) || !unit.CanControl(1))
                        throw new InvalidDataException("编队成员无效");
            }
            buildings = ReadIds(restored.Buildings.Count);
            if (buildings.Any(id => !restored.Buildings.ContainsKey(id)) || input.BaseStream.Position != length)
                throw new InvalidDataException();
        }
        catch (Exception e) when (SaveError(e))
        {
            string message = e is FileNotFoundException or DirectoryNotFoundException
                ? "未找到存档。进入单人百日生存后按 F5 保存。"
                : "无法读取存档，请检查文件是否损坏或版本不兼容。";
            GD.Print($"ZD_LOAD_FAILED {name} {e.Message}");
            if (_tuning != null) _tuning.ShowError(message);
            else _hud.ShowSaveNotice(message + " 当前局未改变。", true);
            return;
        }

        // Do not tear down a running game until both parts have passed validation.
        _formalGame = formal;
        _trialTheme = theme;
        _localRules = restored.Rules;
        _camera.ResetPointer();
        if (_camera.Projection.Isometric != isometric) _camera.ToggleProjection();
        _view.ShowPaths = false;
        Bind(restored, map, 0);
        _camera.Zoom = Vector2.One * zoom;
        _camera.CenterOn(center);
        Orders.RestoreSelection(groups, activeGroup);
        _selectedBuildings.UnionWith(buildings);
        RefreshSelection(reset: true);
        SetDeveloperSpeed(0);
        _elapsedMs = elapsed;
        UpdateMatchClock();
        _hud.ShowSaveNotice($"已读取第 {World.Tick} 步" + (World.MatchFinished ? "   ·   本局已结束" : "   ·   按空格继续"));
        GD.Print($"ZD_LOADED {name} tick={World.Tick} seed={map.BattleLayout.Seed} units={World.Units.Count}");
    }
}
