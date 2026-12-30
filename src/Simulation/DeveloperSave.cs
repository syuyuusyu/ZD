using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

public sealed partial class UnitWorld
{
    // Local developer saves are separate from the LAN protocol. Only a new world
    // can load one, including its own locked roster and electricity settings.
    private const int LegacySaveFormat = 0x5A445301;
    private const int DeveloperSaveFormat = 0x5A445302;
    private const int DeveloperSaveWithPausedOrders = 0x5A445303;
    internal const int DeveloperSaveLimit = 32 * 1024 * 1024;
    internal int DeveloperSequence => Math.Max(_lastSequence.GetValueOrDefault(1),
        _commands.Count == 0 ? 0 : _commands.Max(c => c.Sequence));

    internal byte[] SaveDeveloperState()
    {
        if (!DeveloperEnabled || MatchFinished || SecondBaseId != 0)
            throw new InvalidOperationException("仅支持进行中的单人开发者试玩。");
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(_pausedUnitOrders.Count == 0 ? DeveloperSaveFormat : DeveloperSaveWithPausedOrders);
        writer.Write(InstantProduction);
        writer.Write(FreeBuild);
        writer.Write(Rules.ToJson());
        _map.WriteTerrain(writer, null);
        WriteSnapshot(writer);
        WriteFormations(writer);
        WritePendingOrders(writer);
        if (buffer.Length + SHA256.HashSizeInBytes > DeveloperSaveLimit)
            throw new InvalidDataException("试玩存档超过容量限制。");
        writer.Write(SHA256.HashData(buffer.GetBuffer().AsSpan(0, (int)buffer.Length)));
        return buffer.ToArray();
    }

    internal static UnitWorld LoadDeveloperState(byte[] bytes, out TestMap map, bool buildingTrial = false)
    {
        if (bytes == null || bytes.Length <= SHA256.HashSizeInBytes || bytes.Length > DeveloperSaveLimit)
            throw new InvalidDataException("试玩存档长度错误。");
        int size = bytes.Length - SHA256.HashSizeInBytes;
        if (!SHA256.HashData(bytes.AsSpan(0, size)).AsSpan().SequenceEqual(bytes.AsSpan(size)))
            throw new InvalidDataException("试玩存档损坏。");
        using var buffer = new MemoryStream(bytes, 0, size, writable: false);
        using var reader = new BinaryReader(buffer, new UTF8Encoding(false, true));
        int format = reader.ReadInt32();
        if (format is not (DeveloperSaveFormat or DeveloperSaveWithPausedOrders or LegacySaveFormat))
            throw new InvalidDataException("试玩存档版本不兼容。");
        bool instant = reader.ReadBoolean();
        bool free = reader.ReadBoolean();
        var rules = UnitRules.Parse(reader.ReadString());
        long terrainStart = buffer.Position;
        try { return RestoreTrial(reader, rules, instant, free, buildingTrial, false, out map, format == DeveloperSaveWithPausedOrders); }
        catch (Exception e) when (format == LegacySaveFormat &&
            e is InvalidDataException or EndOfStreamException or FormatException or ArgumentException)
        {
            // Two v1 writers used 0x20 for different fields. Retry the complete
            // fortification layout in a fresh world, never on a partially loaded map.
            buffer.Position = terrainStart;
            return RestoreTrial(reader, rules, instant, free, buildingTrial, true, out map);
        }
    }

    private static UnitWorld RestoreTrial(BinaryReader reader, UnitRules rules, bool instant, bool free,
        bool buildingTrial, bool legacyRepair, out TestMap map, bool hasPausedOrders = false)
    {
        var restored = new TestMap { BuildingTrial = buildingTrial };
        if (!restored.ReadTerrain(reader, out bool full) || !full)
            throw new InvalidDataException("试玩存档缺少完整地图。");
        var world = new UnitWorld(restored, rules: rules) { DeveloperEnabled = true };
        world.ReadSnapshot(reader, legacyRepair);
        if (!world.EconomyEnabled || world.SecondBaseId != 0 ||
            world.Phase is not (DefensePhase.Preparing or DefensePhase.Fighting) ||
            !world.Buildings.TryGetValue(world.BaseId, out var hq) || hq.Definition.Kind != BuildingKind.Headquarters ||
            world.Buildings.Values.Any(b => b.OwnerId != 1) || world.Units.Values.Any(u => u.OwnerId > 1))
            throw new InvalidDataException("存档不属于单人经济试玩。");
        world.ReadFormations(reader);
        world.ReadPendingOrders(reader, hasPausedOrders);
        if (reader.BaseStream.Position != reader.BaseStream.Length) throw new InvalidDataException("试玩存档存在多余数据。");
        world.FreeBuild = free;
        world.InstantProduction = instant;
        map = restored;
        return world;
    }

    // Both single-player formats keep the original layout unless a placement has
    // already consumed sequence numbers belonging to unexecuted unit orders.
    private void WritePendingOrders(BinaryWriter writer)
    {
        if (_pausedUnitOrders.Count > 0)
            writer.Write7BitEncodedInt(_pausedUnitOrders.Count);
        writer.Write7BitEncodedInt(_commands.Count);
        foreach (var command in _pausedUnitOrders.Concat(_commands))
        {
            if (command.PlayerId != 1) throw new InvalidDataException("无法保存其他玩家的指令。");
            LanCommands.Write(writer, command);
        }
    }

    private void ReadPendingOrders(BinaryReader reader, bool hasPausedOrders)
    {
        int paused = hasPausedOrders ? ReadNumber(reader, MaxSnapshotOrders) : 0;
        int pending = ReadNumber(reader, MaxSnapshotOrders - paused);
        int previous = 0;
        for (int i = 0; i < paused; i++)
        {
            var order = LanCommands.ReadForPlayer(reader, 1);
            if (!IsUnitOrder(order) || order.Sequence <= previous || order.Sequence > _lastSequence.GetValueOrDefault(1))
                throw new InvalidDataException("存档中的暂停单位指令无效。");
            _pausedUnitOrders.Enqueue(order);
            previous = order.Sequence;
        }
        for (int i = 0; i < pending; i++) Submit(LanCommands.ReadForPlayer(reader, 1));
    }

    // The display snapshot carries routes, but shared orders also reserve slots
    // for members still on an earlier leg. Restore these before running Step().
    private IEnumerable<UnitOrder> SharedOrders() => _units.Values.Where(u => u.Orders.Count != 0)
        .OrderBy(u => u.Id).SelectMany(u => u.Orders).Where(o => o.Members.Length > 1).Distinct();

    private void WriteFormations(BinaryWriter writer)
    {
        foreach (var order in SharedOrders())
        {
            writer.Write7BitEncodedInt(order.Formation.Count);
            foreach (var (id, assignment) in order.Formation.OrderBy(pair => pair.Key))
            {
                writer.Write7BitEncodedInt(id);
                WritePoint(writer, assignment.Center);
                WritePoint(writer, assignment.Slot);
                writer.Write(assignment.Field != null && (!_map.RandomEconomy || order.Version == _map.Version));
            }
        }
    }

    private void ReadFormations(BinaryReader reader)
    {
        foreach (var order in SharedOrders())
        {
            var fields = new Dictionary<Vector2I, FlowField>();
            int count = ReadNumber(reader, order.Members.Length);
            for (int i = 0; i < count; i++)
            {
                int id = ReadNumber(reader, _lastEntityId);
                var center = ReadPosition(reader);
                var slot = ReadPosition(reader);
                FlowField field = null;
                if (reader.ReadBoolean() && order.Version == _map.Version)
                {
                    var goal = (Vector2I)center;
                    if (!fields.TryGetValue(goal, out field))
                        fields.Add(goal, field = _planner.Field(goal, friendly: true));
                }
                if (!order.Members.Contains(id) || !order.Formation.TryAdd(id, (center, slot, field)))
                    throw new InvalidDataException("试玩存档中的编队位置无效。");
            }
            if (order.Version == _map.Version && order.Members.Any(id => _units.TryGetValue(id, out var unit) &&
                unit.Orders.Contains(order) && !order.Formation.ContainsKey(id)))
                throw new InvalidDataException("试玩存档缺少编队位置。");
        }
    }
}
