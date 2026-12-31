using Godot;
using System;
using System.Collections.Generic;

public sealed class FogOfWar
{
    private const byte Visible = 255, Explored = 128;
    private const int BuildingSight = 4;
    private const float TerrainSightPenalty = 1f;
    private readonly TestMap _map;
    private readonly Dictionary<int, Building> _buildings;
    private readonly int[] _coverage;
    private readonly HashSet<Unit> _guards = new();
    private readonly HashSet<Source> _next = new();
    private readonly Dictionary<Source, List<int>> _active = new();
    private readonly Stack<List<int>> _free = new();
    private readonly List<Source> _removed = new();
    private readonly List<int> _changed = new();
    private int _mapVersion = -1;
    private bool _fullVision, _publishedFullVision;

    private readonly record struct Source(Vector2I Cell, float Radius, int BuildingId = 0, bool Elevated = false);

    internal FogOfWar(TestMap map, Dictionary<int, Building> buildings)
    {
        _map = map;
        _buildings = buildings;
        Pixels = new byte[map.Extent * map.Extent];
        _coverage = new int[Pixels.Length];
    }

    // Row-major values consumed by the world and minimap.
    public byte[] Pixels { get; }
    public int Version { get; private set; }

    private int Index(Vector2I cell) => cell.Y * _map.Extent + cell.X;

    public bool IsVisible(Vector2I cell) => _map.InBounds(cell) && (_fullVision || _coverage[Index(cell)] > 0);
    public bool IsExplored(Vector2I cell) => _map.InBounds(cell) && Pixels[Index(cell)] != 0;

    internal bool IsVisible(DoomBuilding site)
    {
        for (int y = 0; y < site.Size; y++)
        for (int x = 0; x < site.Size; x++)
            if (IsVisible(site.Origin + new Vector2I(x, y))) return true;
        return false;
    }

    internal void ApplyExploration(ReadOnlySpan<byte> pixels)
    {
        if (pixels.Length != Pixels.Length) throw new ArgumentException("Invalid exploration data length.", nameof(pixels));
        bool changed = false;
        for (int i = 0; i < Pixels.Length; i++)
        {
            if (pixels[i] == 0 || Pixels[i] != 0) continue;
            Pixels[i] = Explored;
            changed = true;
        }
        if (changed) Version++;
    }

    // A divergent guest may have explored cells the host has never seen.
    internal void RestoreExploration(ReadOnlySpan<byte> pixels)
    {
        if (pixels.SequenceEqual(Pixels)) return;
        pixels.CopyTo(Pixels);
        Version++;
    }

    internal void Add(Unit unit)
    {
        if (!unit.IsZombie) _guards.Add(unit);
    }

    internal void Remove(Unit unit)
    {
        if (!unit.IsZombie) _guards.Remove(unit);
    }

    internal void InvalidateOccluders() => _mapVersion = -1;

    internal void Update(bool publish = true)
    {
        _next.Clear();
        _fullVision = false;
        foreach (var building in _buildings.Values)
        {
            var def = building.Definition;
            if (building.Health == 0 || def.IsTrap) continue;
            // Every occupied cell can see past the site's own footprint, including both gate ends.
            // Construction and power affect advanced detection, not this local sight.
            float local = building.Infected ? 0 : BuildingSight;
            float centerRange = local;
            bool elevated = false;
            if (UnitWorld.Operating(building))
            {
                if (building.HasObserver)
                {
                    _fullVision = true;
                    if (publish) Publish();
                    return;
                }
                elevated = def.Kind is BuildingKind.LookoutTower or BuildingKind.RadarTower;
                centerRange = def.Kind switch
                {
                    BuildingKind.Headquarters => 12,
                    BuildingKind.LookoutTower or BuildingKind.RadarTower => EconomyRules.VisionRange(def.Kind),
                    BuildingKind.Relay => 8,
                    BuildingKind.WoodWatchtower => 8,
                    BuildingKind.StoneWatchtower => 10,
                    _ => Math.Max(local, def.Weapon?.AttackRange ?? 0)
                };
            }
            var center = (Vector2I)building.Center;
            for (int i = 0; i < def.CellCount; i++)
            {
                var cell = def.CellAt(building.Origin, i);
                _next.Add(new Source(cell, cell == center ? centerRange : local, building.Id, elevated && cell == center));
            }
        }
        foreach (var guard in _guards)
        {
            var cell = (Vector2I)guard.Position;
            _next.Add(new Source(cell, guard.Definition.SightRange, _map.BuildingAt(cell, includeTraps: false)));
        }

        // Reuse rays for each unchanged source, independent of their owning unit.
        // Terrain and footprint edits can change any source's line of sight.
        bool mapChanged = _mapVersion != _map.Version;
        foreach (var source in _active.Keys)
            if (!_next.Contains(source) || mapChanged) _removed.Add(source);
        foreach (var source in _removed)
        {
            _active.Remove(source, out var cells);
            foreach (int i in cells)
                if (--_coverage[i] == 0) _changed.Add(i);
            cells.Clear();
            _free.Push(cells);
        }
        _removed.Clear();
        foreach (var source in _next)
        {
            if (_active.ContainsKey(source)) continue;
            var cells = _free.Count == 0 ? new List<int>() : _free.Pop();
            Collect(source, cells);
            _active.Add(source, cells);
            foreach (int i in cells)
                if (_coverage[i]++ == 0) _changed.Add(i);
        }
        _mapVersion = _map.Version;
        if (publish) Publish();
    }

    private void Publish()
    {
        bool changed = false;
        if (_fullVision)
        {
            if (!_publishedFullVision)
            {
                Array.Fill(Pixels, Visible);
                changed = true;
            }
        }
        else if (_publishedFullVision)
        {
            for (int i = 0; i < Pixels.Length; i++)
            {
                if (_coverage[i] != 0) continue;
                Pixels[i] = Explored;
                changed = true;
            }
        }
        else
        {
            foreach (int i in _changed)
            {
                byte value = _coverage[i] > 0 ? Visible : Pixels[i] == 0 ? (byte)0 : Explored;
                if (Pixels[i] == value) continue;
                Pixels[i] = value;
                changed = true;
            }
        }
        _publishedFullVision = _fullVision;
        _changed.Clear();
        if (changed) Version++;
    }

    private void Collect(Source source, List<int> cells)
    {
        var origin = source.Cell;
        int extent = (int)MathF.Ceiling(source.Radius);
        float radiusSquared = source.Radius * source.Radius;
        for (int y = Math.Max(0, origin.Y - extent); y <= Math.Min(_map.Extent - 1, origin.Y + extent); y++)
        for (int x = Math.Max(0, origin.X - extent); x <= Math.Min(_map.Extent - 1, origin.X + extent); x++)
        {
            var cell = new Vector2I(x, y);
            int distanceSquared = (cell - origin).LengthSquared();
            if (distanceSquared > radiusSquared ||
                !source.Elevated && !RayClear(source, cell, distanceSquared)) continue;
            cells.Add(Index(cell));
        }
    }

    private bool RayClear(Source source, Vector2I target, int distanceSquared)
    {
        var cell = source.Cell;
        float range = source.Radius;
        var distance = (target - cell).Abs();
        var horizontal = new Vector2I(Math.Sign(target.X - cell.X), 0);
        var vertical = new Vector2I(0, Math.Sign(target.Y - cell.Y));
        int crossX = distance.Y, crossY = distance.X;
        while (cell != target)
        {
            if (crossX == crossY)
            {
                // Buildings block at corners. Terrain only costs sight when crossed.
                if (BuildingBlocks(cell + horizontal, source.BuildingId) ||
                    BuildingBlocks(cell + vertical, source.BuildingId)) return false;
                cell += horizontal + vertical;
                crossX += 2 * distance.Y;
                crossY += 2 * distance.X;
            }
            else if (crossX < crossY)
            {
                cell += horizontal;
                crossX += 2 * distance.Y;
            }
            else
            {
                cell += vertical;
                crossY += 2 * distance.X;
            }
            if (cell == target) break;
            if (BuildingBlocks(cell, source.BuildingId)) return false;
            if (_map[cell] is Terrain.Rock or Terrain.Forest)
            {
                range -= TerrainSightPenalty;
                if (range <= 0 || distanceSquared > range * range) return false;
            }
        }
        return true;
    }

    private bool BuildingBlocks(Vector2I cell, int sourceBuilding)
    {
        // Ranged defenders can see and shoot over low walls.
        int occupant = _map.BuildingAt(cell, includeTraps: false);
        return occupant != 0 && occupant != sourceBuilding &&
            (!_buildings.TryGetValue(occupant, out var building) || !building.Definition.IsWall);
    }
}

public sealed partial class UnitWorld
{
    public FogOfWar Fog { get; private set; }

    public void EnableFog()
    {
        if (Fog != null) return;
        Fog = new FogOfWar(_map, _buildings);
        foreach (var unit in _units.Values) Fog.Add(unit);
        Fog.Update();
    }
}
