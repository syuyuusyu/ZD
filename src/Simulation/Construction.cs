using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public sealed partial class UnitWorld
{
    // The local prototype has two independent player accounts.
    private readonly Dictionary<int, int> _points = new() { [1] = 500, [2] = 500 };
    private readonly Dictionary<int, Building> _buildings = new();
    private readonly record struct Exit(Building Site, Vector2I Inside, Vector2 Destination);
    private readonly Dictionary<int, Exit> _exits = new();

    public IReadOnlyDictionary<int, Building> Buildings { get; }
    public event Action<BuildCommand, CommandResult> BuildResolved;
    public int Points(int playerId) => _points.GetValueOrDefault(playerId);
    public void Enqueue(BuildCommand command) => _commands.Enqueue(command);

    public CommandResult CheckPlacement(int playerId, BuildingKind kind, Vector2I origin) =>
        CheckPlacement(playerId, kind, origin, out _, out _);

    private CommandResult CheckPlacement(int playerId, BuildingKind kind, Vector2I origin,
        out List<Unit> occupants, out List<Vector2I> exits)
    {
        occupants = null;
        exits = null;
        if (!_points.ContainsKey(playerId)) return CommandResult.Forbidden;
        if (!CanPlaceInDefense(kind)) return CommandResult.Forbidden;
        var definition = BuildingDefinition.For(kind);
        if (definition == null) return CommandResult.Invalid;
        int limit = TestMap.Size - definition.Size;
        if (origin.X < 0 || origin.Y < 0 || origin.X > limit || origin.Y > limit)
            return CommandResult.Outside;

        for (int y = 0; y < definition.Size; y++)
        for (int x = 0; x < definition.Size; x++)
        {
            var cell = origin + new Vector2I(x, y);
            if (_map[cell] != Terrain.Grass) return CommandResult.BadTerrain;
            if (_map.BuildingAt(cell) != 0) return CommandResult.Occupied;
            if (IsExit(cell)) return CommandResult.NoExit;
            foreach (var unit in _index.At(cell))
            {
                if (unit.IsZombie) return CommandResult.Occupied;
                (occupants ??= new()).Add(unit);
            }
        }
        if (Points(playerId) < definition.Cost) return CommandResult.InsufficientPoints;
        if (occupants == null) return CommandResult.Success;

        // The entire footprint is clear grass, so any open side cell is reachable from within.
        exits = new();
        int size = definition.Size;
        for (int i = 0; i < size; i++)
        {
            exits.Add(origin + new Vector2I(i, -1));
            exits.Add(origin + new Vector2I(i, size));
            exits.Add(origin + new Vector2I(-1, i));
            exits.Add(origin + new Vector2I(size, i));
        }
        exits.RemoveAll(cell => !_map.IsWalkable(cell) || _index.At(cell).Any(u => u.IsZombie));
        return exits.Count == 0 ? CommandResult.NoExit : CommandResult.Success;
    }

    private bool IsExit(Vector2I cell)
    {
        foreach (var exit in _exits.Values)
            if ((Vector2I)exit.Destination == cell) return true;
        return false;
    }

    private void ClearSite(Building site, List<Unit> occupants, List<Vector2I> exits)
    {
        site.Clearing = true;
        var spots = exits.ToDictionary(cell => cell, cell => _index.At(cell).Select(u => u.Position).ToList());
        foreach (var exit in _exits.Values)
            if (spots.TryGetValue((Vector2I)exit.Destination, out var positions)) positions.Add(exit.Destination);
        var last = site.Origin + Vector2I.One * (site.Definition.Size - 1);
        foreach (var unit in occupants.OrderBy(u => u.Id))
        {
            var cell = exits.MinBy(c => (spots[c].Count, unit.Position.DistanceSquaredTo((Vector2)c + Vector2.One / 2)));
            var inside = cell.Clamp(site.Origin, last);
            var center = (Vector2)cell + Vector2.One / 2;
            var side = ((Vector2)(cell - inside)).Orthogonal();
            // Use the widest gap along the edge, including soldiers already standing outside.
            float left = -0.5f, widest = 0, offset = 0;
            foreach (float right in spots[cell].Select(p => (p - center).Dot(side)).Order().Append(0.5f))
            {
                if (right - left > widest)
                    (widest, offset) = (right - left, (left + right) / 2);
                left = right;
            }
            var destination = center + side * offset;
            spots[cell].Add(destination);
            _exits.Add(unit.Id, new Exit(site, inside, destination));
            unit.Route.Clear();
            unit.RouteVersion = -1;
        }
    }

    private Vector2 MoveOffSite(Unit unit, Exit exit)
    {
        // Approach the inside cell before crossing the edge so we never cut a blocked corner.
        var cell = (Vector2I)unit.Position;
        var target = cell == exit.Inside || cell == (Vector2I)exit.Destination
            ? exit.Destination : (Vector2)exit.Inside + Vector2.One / 2;
        var next = unit.Position.MoveToward(target, unit.Definition.MoveSpeed / TicksPerSecond);
        if (next == exit.Destination) _exits.Remove(unit.Id);
        return next;
    }

    private CommandResult ApplyBuild(BuildCommand command)
    {
        int player = command.PlayerId;
        if (command.Action == BuildAction.Place)
        {
            var result = CheckPlacement(player, command.Kind, command.Origin, out var occupants, out var exits);
            if (result != CommandResult.Success) return result;

            var definition = BuildingDefinition.For(command.Kind);
            var site = new Building(checked(++_lastEntityId), player, definition, command.Origin);
            _buildings.Add(site.Id, site);
            _points[player] -= definition.Cost;
            if (occupants != null) ClearSite(site, occupants, exits);
            _map.SetBuilding(site.Origin, definition.Size, site.Id, Tick);
            return CommandResult.Success;
        }

        // Target an instance, so a delayed order cannot affect its replacement.
        if (!_buildings.TryGetValue(command.BuildingId, out var building)) return CommandResult.Invalid;
        if (building.OwnerId != player) return CommandResult.Forbidden;
        if (building.Id == BaseId || building.Id == SecondBaseId) return CommandResult.Forbidden;
        switch (command.Action)
        {
            case BuildAction.Pause when !building.Complete && !building.Paused:
                building.Paused = true;
                break;
            case BuildAction.Resume when building.Paused:
                building.Paused = false;
                building.NoiseOnResume = true;
                break;
            case BuildAction.Cancel when !building.Complete:
            case BuildAction.Demolish when building.Complete:
                if (!building.Complete) _points[player] += building.Definition.Cost;
                RemoveBuilding(building);
                break;
            default:
                return CommandResult.Invalid;
        }
        return CommandResult.Success;
    }

    private void AdvanceConstruction()
    {
        foreach (var site in _buildings.Values)
        {
            if (site.Clearing) site.Clearing = _exits.Values.Any(exit => exit.Site == site);
            if (site.Complete || site.Paused || site.Clearing) continue;
            site.ProgressTicks++;
            if (site.ProgressTicks % TicksPerSecond == 1 || site.NoiseOnResume)
                EmitNoise(site.Id, site.Center, 12);
            site.NoiseOnResume = false;
        }
    }

    internal void RemoveBuilding(Building building)
    {
        if (building.Clearing)
            foreach (var (id, exit) in _exits)
                if (exit.Site == building) _exits.Remove(id);
        _assaultFields.Remove(building.Id);
        if (_buildings.Remove(building.Id))
            _map.SetBuilding(building.Origin, building.Definition.Size, 0, Tick);
    }
}
