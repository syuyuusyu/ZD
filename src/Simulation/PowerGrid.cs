using Godot;
using System;
using System.Collections.Generic;

public sealed record PowerGridRules(int HeadquartersRadius, int RelayRadius)
{
    public int Radius(BuildingKind kind) => kind switch
    {
        BuildingKind.Headquarters => HeadquartersRadius,
        BuildingKind.Relay => RelayRadius,
        BuildingKind.SolarAirship => EconomyRules.AirshipRadius,
        _ => 0
    };

    public bool Covers(BuildingKind kind, Vector2I origin, Vector2I cell, int extent = TestMap.Size)
    {
        var bounds = new Rect2I(0, 0, extent, extent);
        if (!IsSource(kind) || !bounds.HasPoint(origin) || !bounds.HasPoint(cell)) return false;
        return CoversCell(origin, EconomyRules.Building(kind).Definition.Size, cell, Radius(kind), extent);
    }

    internal static bool IsSource(BuildingKind kind) =>
        kind is BuildingKind.Headquarters or BuildingKind.Relay or BuildingKind.SolarAirship;

    internal static bool CoversCell(Vector2I origin, int size, Vector2I cell, int radius, int extent)
    {
        if (radius < 0) return false;
        // Double each distance so even-width footprints have exact centers between cells.
        var delta = (cell - origin) * 2 + Vector2I.One * (1 - size);
        int diameter = 2 * Math.Min(radius, extent * 2);
        return delta.X * delta.X + delta.Y * delta.Y <= diameter * diameter;
    }
}

public sealed partial class UnitWorld
{
    private bool[,] _poweredCells;
    private readonly List<Building> _powerSources = new();

    public bool IsPowered(Vector2I cell) => EconomyEnabled && _poweredCells != null &&
        _map.InBounds(cell) && _poweredCells[cell.X, cell.Y];

    private bool HasPower(BuildingDefinition definition, Vector2I origin)
    {
        if (!EconomyEnabled || definition.Kind == BuildingKind.Headquarters ||
            definition.IsWall || definition.IsGate || definition.IsWatchtower) return true;
        if (_poweredCells == null) return false;

        for (int y = origin.Y; y < origin.Y + definition.Size; y++)
        for (int x = origin.X; x < origin.X + definition.Size; x++)
            if (!_poweredCells[x, y]) return false;
        return true;
    }

    internal void RebuildPowerGrid(bool promoteAcademy = true)
    {
        if (!EconomyEnabled) return;
        bool academyWasOperating = promoteAcademy && AcademyOperating;
        _poweredCells ??= new bool[_map.Extent, _map.Extent];
        Array.Clear(_poweredCells);
        _powerSources.Clear();

        foreach (var building in _buildings.Values)
            if (building.Definition.Kind == BuildingKind.Headquarters && building.Complete &&
                !building.Infected && building.Health > 0)
                _powerSources.Add(building);

        // Each newly covered cell can complete coverage of a relay or the airship.
        for (int source = 0; source < _powerSources.Count; source++)
            CoverFrom(_powerSources[source]);
        _powerSources.Clear();

        foreach (var building in _buildings.Values)
            building.Powered = HasPower(building.Definition, building.Origin);
        if (promoteAcademy && !academyWasOperating) PromoteAcademyVeterans();
    }

    private void CoverFrom(Building source)
    {
        int radius = Rules.PowerGrid.Radius(source.Definition.Kind);
        if (radius < 0) return;
        radius = Math.Min(radius, _map.Extent * 2);
        int size = source.Definition.Size;
        var min = (source.Origin - Vector2I.One * radius).Max(Vector2I.Zero);
        var max = (source.Origin + Vector2I.One * (size + radius - 1)).Min(Vector2I.One * (_map.Extent - 1));
        for (int y = min.Y; y <= max.Y; y++)
        for (int x = min.X; x <= max.X; x++)
        {
            if (_poweredCells[x, y]) continue;
            var cell = new Vector2I(x, y);
            if (!PowerGridRules.CoversCell(source.Origin, size, cell, radius, _map.Extent)) continue;

            _poweredCells[x, y] = true;
            int id = _map.BuildingAt(cell);
            // Once a relay's entire footprint is covered, its cells will not be visited again.
            if (id != 0 && _buildings.TryGetValue(id, out var relay) &&
                relay.Definition.Kind is BuildingKind.Relay or BuildingKind.SolarAirship &&
                relay.Complete && !relay.Infected && relay.Health > 0 && HasPower(relay.Definition, relay.Origin))
                _powerSources.Add(relay);
        }
    }
}
