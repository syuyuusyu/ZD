using Godot;

public sealed record GarrisonCommand(int PlayerId, int Sequence, int[] UnitIds, int BuildingId) : IWorldCommand;

public sealed partial class UnitWorld
{
    internal const int GarrisonCapacity = 4;

    internal static int TowerBonus(BuildingKind kind) => kind switch
    {
        BuildingKind.WoodWatchtower => 2,
        BuildingKind.StoneWatchtower => 3,
        _ => 0
    };

    internal int GarrisonBonus(Unit unit) =>
        unit.Garrisoned ? TowerBonus(_buildings[unit.GarrisonId].Definition.Kind) : 0;

    public void Enqueue(GarrisonCommand command) =>
        _commands.Enqueue(command with { UnitIds = CopyUnitIds(command.UnitIds) });

    internal static bool CanGarrison(Unit unit) =>
        unit.Definition.Type is UnitType.Ranger or UnitType.Soldier or UnitType.Sniper or UnitType.RocketTrooper;

    internal int GarrisonSlot(Unit unit)
    {
        var occupants = _index.At((Vector2I)unit.Position);
        int slot = 0;
        for (int i = 0; i < occupants.Count; i++)
        {
            var other = occupants[i];
            if (other.Garrisoned && other.GarrisonId == unit.GarrisonId && other.Id < unit.Id) slot++;
        }
        return slot;
    }

    internal int GarrisonCount(Building tower)
    {
        var occupants = _index.At(tower.Origin);
        int count = 0;
        for (int i = 0; i < occupants.Count; i++)
        {
            var unit = occupants[i];
            if (unit.Garrisoned && unit.GarrisonId == tower.Id) count++;
        }
        return count;
    }

    private CommandResult ApplyGarrison(GarrisonCommand command)
    {
        if (!_buildings.TryGetValue(command.BuildingId, out var tower) ||
            !tower.Definition.IsWatchtower || !tower.Complete || tower.Health <= 0)
            return CommandResult.Invalid;
        if (tower.OwnerId != command.PlayerId) return CommandResult.Forbidden;
        if (tower.Infected) return CommandResult.Infected;

        var units = ControlledUnits(command.PlayerId, command.UnitIds);
        if (units.Count == 0) return CommandResult.Forbidden;
        units.Sort(static (left, right) => left.Id.CompareTo(right.Id));

        int available = GarrisonCapacity;
        foreach (var occupant in _units.Values)
            if (occupant.GarrisonId == tower.Id) available--;

        var grid = _planner.FriendlyGrid;
        bool accepted = false;
        bool alreadyAssigned = false;
        bool full = false;
        foreach (var unit in units)
        {
            if (!CanGarrison(unit) || _exits.ContainsKey(unit.Id)) continue;
            if (unit.GarrisonId == tower.Id)
            {
                alreadyAssigned = true;
                continue;
            }
            if (available <= 0)
            {
                full = true;
                break;
            }
            if (!grid.Clear(unit.Position, tower.Center))
            {
                int region = grid.Region(tower.Origin);
                if (region == 0 || region != grid.Region((Vector2I)unit.Position)) continue;
            }

            var order = new UnitOrder(UnitOrderKind.Move, tower.Center, [unit.Id]);
            unit.MoveTo(order, append: false);
            unit.GarrisonId = tower.Id;
            unit.Garrisoned = false;
            available--;
            accepted = true;
        }
        if (accepted) return CommandResult.Success;
        if (full) return CommandResult.Limit;
        return alreadyAssigned ? CommandResult.Success : CommandResult.Invalid;
    }

    private void FinishGarrisonOrder(Unit unit)
    {
        if (!_buildings.TryGetValue(unit.GarrisonId, out var tower) || unit.Position != tower.Center)
        {
            LeaveGarrison(unit);
            return;
        }

        unit.Garrisoned = true;
        unit.MeleeMode = false;
    }

    private static void DetachGarrison(Unit unit)
    {
        unit.GarrisonId = 0;
        unit.Garrisoned = false;
    }

    private static void LeaveGarrison(Unit unit)
    {
        DetachGarrison(unit);
        unit.Stop();
    }

    private static void StopWithoutLeavingTower(Unit unit)
    {
        if (!unit.Garrisoned) unit.GarrisonId = 0;
        unit.Stop();
    }

    internal void ReleaseGarrison(int buildingId)
    {
        foreach (var unit in _units.Values)
        {
            if (unit.GarrisonId != buildingId) continue;
            if (unit.Garrisoned && unit.CurrentOrder == UnitOrderKind.AttackUnit) DetachGarrison(unit);
            else LeaveGarrison(unit);
        }
    }
}
