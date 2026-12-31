using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public sealed partial class UnitWorld
{
    // Local random-map saves extend the fixed-map snapshot only on random economy maps.
    private const int GameSaveFormat = 0x5A444701;
    private const int GameSaveWithPausedOrders = 0x5A444702;
    internal const int GameSaveLimit = 64 * 1024 * 1024;
    private readonly List<DoomBuilding> _snapshotDoomRuins = new();
    private readonly Dictionary<int, DoomBuilding> _previousDoomSites = new();

    internal byte[] SaveGameState()
    {
        if (!_map.RandomEconomy || !EconomyEnabled || DeveloperEnabled || BaseId == 0 || SecondBaseId != 0)
            throw new InvalidOperationException("仅支持单人随机经济局存档。");

        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(_pausedUnitOrders.Count == 0 ? GameSaveFormat : GameSaveWithPausedOrders);
        writer.Write(Rules.ToJson());
        writer.Write(_map.BattleLayout.Seed);
        writer.Write7BitEncodedInt(_map.BuildArea.Size.X);
        _map.WriteSavedTerrain(writer);
        WriteSnapshot(writer);
        WriteFormations(writer);
        WriteSavedCommands(writer);
        writer.Write(Fog != null);
        if (Fog != null) writer.Write(Fog.Pixels);
        WriteIterationOrder(writer, _units);
        WriteIterationOrder(writer, _buildings);
        WriteSpatialOrder(writer);
        WriteLocalPaths(writer);

        if (buffer.Length + SHA256.HashSizeInBytes > GameSaveLimit)
            throw new InvalidDataException("存档超过容量限制。");
        writer.Write(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
        return buffer.ToArray();
    }

    internal static UnitWorld LoadGameState(byte[] bytes, out TestMap map)
    {
        if (bytes == null || bytes.Length <= SHA256.HashSizeInBytes || bytes.Length > GameSaveLimit)
            throw new InvalidDataException("存档长度错误。");
        int size = bytes.Length - SHA256.HashSizeInBytes;
        if (!SHA256.HashData(bytes.AsSpan(0, size)).AsSpan().SequenceEqual(bytes.AsSpan(size)))
            throw new InvalidDataException("存档损坏。");

        using var buffer = new MemoryStream(bytes, 0, size, writable: false);
        using var reader = new BinaryReader(buffer, new UTF8Encoding(false, true));
        int format = reader.ReadInt32();
        if (format is not (GameSaveFormat or GameSaveWithPausedOrders))
            throw new InvalidDataException("存档版本不兼容。");
        var rules = UnitRules.Parse(reader.ReadString());
        int seed = reader.ReadInt32();
        int side = ReadNumber(reader, RandomMapGenerator.MaxSide);
        if (side < RandomMapGenerator.MinSide) throw new InvalidDataException("存档地图边长无效。");
        var restored = new TestMap(RandomMapGenerator.GenerateEconomy(seed, side));
        restored.ReadSavedTerrain(reader);

        var world = new UnitWorld(restored, rules: rules);
        world.ReadSnapshot(reader);
        if (!world.EconomyEnabled || world.BaseId == 0 || world.SecondBaseId != 0 ||
            world.Phase == DefensePhase.Sandbox ||
            world.Phase != DefensePhase.Defeat &&
                (!world.Buildings.TryGetValue(world.BaseId, out var headquarters) ||
                 headquarters.Definition.Kind != BuildingKind.Headquarters) ||
            world.Buildings.Values.Any(b => b.OwnerId != 1) || world.Units.Values.Any(u => u.OwnerId > 1))
            throw new InvalidDataException("存档不属于单人随机经济局。");

        world.ReadFormations(reader);
        world.ReadSavedCommands(reader, format == GameSaveWithPausedOrders);
        if (ReadByte(reader, 1) == 1)
        {
            int cells = restored.Extent * restored.Extent;
            var exploration = reader.ReadBytes(cells);
            if (exploration.Length != cells || exploration.Any(pixel => pixel is not (0 or 128 or 255)))
                throw new InvalidDataException("存档探索记录无效。");
            world.EnableFog();
            world.Fog.ApplyExploration(exploration);
        }
        world.ReadIterationOrder(reader, world._units);
        world.ReadIterationOrder(reader, world._buildings);
        world.ReadSpatialOrder(reader);
        world.ReadLocalPaths(reader);

        if (buffer.Position != buffer.Length) throw new InvalidDataException("存档存在多余数据。");
        map = restored;
        return world;
    }

    private void WriteSavedCommands(BinaryWriter writer)
    {
        WritePendingOrders(writer);
        writer.Write7BitEncodedInt(_edits.Count);
        foreach (var (cell, edit) in _edits)
        {
            writer.Write(cell.X);
            writer.Write(cell.Y);
            writer.Write((byte)edit);
        }
    }

    private void ReadSavedCommands(BinaryReader reader, bool hasPausedOrders)
    {
        ReadPendingOrders(reader, hasPausedOrders);
        int edits = ReadNumber(reader, MaxSnapshotOrders);
        for (int i = 0; i < edits; i++)
        {
            var cell = new Vector2I(reader.ReadInt32(), reader.ReadInt32());
            EnqueueEdit(cell, (TerrainEdit)ReadByte(reader, (byte)TerrainEdit.RemoveBridge));
        }
    }

    private void WriteSavedDoomTown(BinaryWriter writer)
    {
        // A queued attack may still refer to a demolished site after its final escape.
        _snapshotDoomRuins.Clear();
        foreach (var order in _snapshotOrders)
            if (order.Focus is { Health: 0 } site && !_collapsedDoomBuildings.Contains(site) &&
                !_snapshotDoomRuins.Contains(site)) _snapshotDoomRuins.Add(site);
        _snapshotDoomRuins.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        writer.Write7BitEncodedInt(DoomAssaultSpawned);
        WriteSites(_doomBuildings);
        WriteSites(_collapsedDoomBuildings);
        WriteSites(_snapshotDoomRuins);
        _snapshotDoomRuins.Clear();

        void WriteSites(IReadOnlyList<DoomBuilding> sites)
        {
            writer.Write7BitEncodedInt(sites.Count);
            foreach (var site in sites)
            {
                writer.Write7BitEncodedInt(site.Id);
                WriteCell(writer, site.Origin);
                writer.Write7BitEncodedInt(site.Health);
                writer.Write7BitEncodedInt(site.Remaining);
                writer.Write7BitEncodedInt(site.Discarded);
                writer.Write7BitEncodedInt(site.Pending);
                writer.Write7BitEncodedInt(site.NextRelease);
                WritePoint(writer, site.Stimulus);
            }
        }
    }

    private Dictionary<int, DoomBuilding> ReadSavedDoomTown(BinaryReader reader)
    {
        // Keep visible sites' identities stable across consecutive LAN frames.
        // Only the old footprints need clearing from the separate terrain mask.
        _previousDoomSites.Clear();
        foreach (var site in _doomBuildings)
        {
            _previousDoomSites.Add(site.Id, site);
            _map.ClearDoomSite(site);
        }
        foreach (var site in _collapsedDoomBuildings) _previousDoomSites.Add(site.Id, site);
        _doomBuildings.Clear();
        _collapsedDoomBuildings.Clear();

        var lots = _map.BattleLayout.DoomTown.Lots.ToDictionary(lot => lot.Origin);
        var sites = new Dictionary<int, DoomBuilding>();
        int maximumSide = MaximumDoom ? _map.BuildArea.Size.X : 0;
        DoomAssaultSpawned = ReadNumber(reader, _lastEntityId);
        ReadSites(_doomBuildings, active: true);
        ReadSites(_collapsedDoomBuildings, active: false);
        ReadSites(null, active: false);
        foreach (var missing in _previousDoomSites.Values) missing.Health = 0;
        _previousDoomSites.Clear();
        return sites;

        void ReadSites(List<DoomBuilding> destination, bool active)
        {
            int count = ReadNumber(reader, lots.Count);
            for (int i = 0; i < count; i++)
            {
                int id = ReadNumber(reader, _lastEntityId);
                if (!lots.Remove(ReadCell(reader), out var lot) || id == 0 || id == BaseId || id == SecondBaseId)
                    throw new InvalidDataException("存档失钟镇建筑无效。");
                var plan = DoomRules.For(lot.Kind, maximumSide);
                if (!_previousDoomSites.Remove(id, out var site)) site = new DoomBuilding(id, lot, plan);
                else if (site.Kind != lot.Kind || site.Origin != lot.Origin || site.Plan != plan)
                    throw new InvalidDataException("失钟镇建筑位置或类型变化。");
                site.Health = ReadNumber(reader, plan.Health);
                site.Remaining = ReadNumber(reader, plan.Capacity);
                site.Discarded = ReadNumber(reader, plan.Capacity);
                site.Pending = ReadNumber(reader, Math.Max(plan.Batch, site.Remaining));
                site.NextRelease = ReadNumber(reader);
                site.Stimulus = ReadPosition(reader);
                bool invalidResidents = active ? site.Discarded != 0 :
                    site.Remaining != site.Pending || (destination == null) != (site.Remaining == 0);
                if (active != (site.Health != 0) || site.Remaining + site.Discarded > plan.Capacity ||
                    invalidResidents || !sites.TryAdd(id, site))
                    throw new InvalidDataException("存档失钟镇出尸进度无效。");
                destination?.Add(site);
                if (active) _map.RestoreDoomSite(site);
            }
        }
    }

    private static void WriteIterationOrder<T>(BinaryWriter writer, Dictionary<int, T> entities)
    {
        foreach (int id in entities.Keys) writer.Write7BitEncodedInt(id);
    }

    private void ReadIterationOrder<T>(BinaryReader reader, Dictionary<int, T> entities)
    {
        var order = new KeyValuePair<int, T>[entities.Count];
        for (int i = 0; i < order.Length; i++)
        {
            int id = ReadNumber(reader, _lastEntityId);
            if (!entities.Remove(id, out var entity))
                throw new InvalidDataException("存档实体顺序无效。");
            order[i] = new(id, entity);
        }
        entities.Clear();
        foreach (var (id, entity) in order) entities.Add(id, entity);
    }

    // Runtime bucket order affects local steering when several units share a cell.
    private void WriteSpatialOrder(BinaryWriter writer, bool includeSorted = false)
    {
        for (int y = 0; y < _map.Extent; y++)
        for (int x = 0; x < _map.Extent; x++)
        {
            var cell = new Vector2I(x, y);
            var units = _index.At(cell);
            if (units.Count < 2) continue;
            bool sorted = !includeSorted;
            for (int i = 1; i < units.Count && sorted; i++) sorted = units[i - 1].Id < units[i].Id;
            if (sorted) continue;
            writer.Write7BitEncodedInt(units.Count);
            WriteCell(writer, cell);
            foreach (var unit in units) writer.Write7BitEncodedInt(unit.Id);
        }
        writer.Write7BitEncodedInt(0);
    }

    private void ReadSpatialOrder(BinaryReader reader)
    {
        int lastCell = -1;
        for (int count = ReadNumber(reader, _units.Count); count != 0; count = ReadNumber(reader, _units.Count))
        {
            var cell = ReadCell(reader);
            int index = GridNavigation.CellIndex(cell, _map.Extent);
            if (count < 2 || index <= lastCell || _index.At(cell).Count != count)
                throw new InvalidDataException("存档格内单位顺序无效。");
            lastCell = index;
            var units = new Unit[count];
            var seen = new HashSet<int>();
            for (int i = 0; i < count; i++)
            {
                int id = ReadNumber(reader, _lastEntityId);
                if (!_units.TryGetValue(id, out var unit) || (Vector2I)unit.Position != cell || !seen.Add(id))
                    throw new InvalidDataException("存档格内单位无效。");
                units[i] = unit;
            }
            _index.RestoreBucketOrder(cell, units);
        }
    }

    // A noise field affects behavior as well as performance, since there is a
    // per-tick limit on building new fields. Regenerate the same cached goals.
    private void WriteLocalPaths(BinaryWriter writer)
    {
        if (_localPathVersion != _map.Version)
        {
            writer.Write7BitEncodedInt(0);
            return;
        }
        writer.Write7BitEncodedInt(_localPaths.Count);
        foreach (var (key, path) in _localPaths)
        {
            writer.Write7BitEncodedInt(key.Region);
            WriteCell(writer, key.Goal);
            WritePoint(writer, path.Stop);
        }
    }

    private void ReadLocalPaths(BinaryReader reader)
    {
        int count = ReadNumber(reader, 32);
        _localPathVersion = _map.Version;
        for (int i = 0; i < count; i++)
        {
            int region = ReadNumber(reader, _map.Extent * _map.Extent);
            var goal = ReadCell(reader);
            var stop = ReadPosition(reader);
            if (region > 0 && _planner.Grid.Region(GridNavigation.IndexCell(region - 1, _map.Extent)) != region ||
                !_localPaths.TryAdd((region, goal), (stop, _planner.Field((Vector2I)stop))))
                throw new InvalidDataException("存档声音寻路记录无效。");
        }
    }
}

public sealed partial class TestMap
{
    internal void WriteSavedTerrain(BinaryWriter writer)
    {
        writer.Write7BitEncodedInt(Version);
        writer.Write7BitEncodedInt(TerrainVersion);
        for (int y = 0; y < Extent; y++)
        for (int x = 0; x < Extent; x++)
            writer.Write((byte)this[new Vector2I(x, y)]);
    }

    internal void ReadSavedTerrain(BinaryReader reader)
    {
        int version = reader.Read7BitEncodedInt();
        int terrainVersion = reader.Read7BitEncodedInt();
        if (terrainVersion < 0 || terrainVersion > version)
            throw new InvalidDataException("存档地形版本无效。");
        for (int y = 0; y < Extent; y++)
        for (int x = 0; x < Extent; x++)
        {
            var tile = (Terrain)reader.ReadByte();
            if (tile > Terrain.Oil) throw new InvalidDataException("存档地形类型无效。");
            _bridges[x, y] = tile == Terrain.Bridge;
            _cells[x, y] = tile == Terrain.Bridge ? Terrain.Water : tile;
        }
        Version = version;
        TerrainVersion = terrainVersion;
    }
}
