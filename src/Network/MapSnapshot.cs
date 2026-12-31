using Godot;
using System;
using System.Collections.Generic;
using System.IO;

public sealed partial class TestMap
{
    // Occupancy is reconstructed from the same authoritative frame as the buildings.
    internal void ResetOccupancy()
    {
        Array.Clear(_buildings);
        Array.Clear(_buildingPassage);
        _trapCells = 0;
    }

    internal void RestoreBuilding(Building building) =>
        StampBuilding(building.Origin, building.Definition, building.Id);

    internal void WriteTerrain(BinaryWriter writer, List<TerrainChange> changes)
    {
        writer.Write(Version);
        writer.Write(TerrainVersion);
        if (changes == null)
        {
            writer.Write(-1);
            for (int y = 0; y < Extent; y++)
            for (int x = 0; x < Extent; x++)
                writer.Write((byte)this[new Vector2I(x, y)]);
            return;
        }
        writer.Write(TerrainVersion - changes.Count);
        foreach (var change in changes)
        {
            if (Extent > 256)
            {
                writer.Write((ushort)change.Cell.X);
                writer.Write((ushort)change.Cell.Y);
            }
            else
            {
                writer.Write((byte)change.Cell.X);
                writer.Write((byte)change.Cell.Y);
            }
            writer.Write((byte)change.After);
        }
    }

    // No partial application across a missing baseline. The entire enclosing frame
    // is discarded and the host sends its current terrain and world again.
    internal bool ReadTerrain(BinaryReader reader, out bool full)
    {
        int version = reader.ReadInt32(), terrain = reader.ReadInt32(), from = reader.ReadInt32();
        full = from == -1;
        if (version < 0 || terrain < 0 || terrain > version || from < -1 || from > terrain)
            throw new InvalidDataException("Invalid terrain version");
        if (!full && from != TerrainVersion) return false;
        int count = full ? Extent * Extent : terrain - from;
        for (int i = 0; i < count; i++)
        {
            var cell = full ? new Vector2I(i % Extent, i / Extent) : Extent > 256
                ? new Vector2I(reader.ReadUInt16(), reader.ReadUInt16())
                : new Vector2I(reader.ReadByte(), reader.ReadByte());
            var tile = (Terrain)reader.ReadByte();
            if (!InBounds(cell) || tile > Terrain.Oil) throw new InvalidDataException("Invalid terrain");
            _cells[cell.X, cell.Y] = tile == Terrain.Bridge ? Terrain.Water : tile;
            _bridges[cell.X, cell.Y] = tile == Terrain.Bridge;
        }
        TerrainVersion = terrain;
        Version = version;
        return true;
    }
}
