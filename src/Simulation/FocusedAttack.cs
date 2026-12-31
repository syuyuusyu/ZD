using Godot;
using System.Collections.Generic;

public sealed partial class UnitWorld
{
    private readonly List<(Unit Unit, UnitOrder Chase)> _focusedAttackers = new();

    private Unit FocusedTarget(int id) =>
        _units.TryGetValue(id, out var target) && target.IsZombie && target.HealthHundredths > 0 &&
        (Fog == null || Fog.IsVisible((Vector2I)target.Position)) ? target : null;

    private WeaponDefinition FocusedWeapon(Unit unit, Unit target)
    {
        if (!unit.Garrisoned && unit.Definition.SecondaryWeapon is { } melee && CanShoot(unit, target, melee))
            return melee;

        var primary = unit.PrimaryWeapon;
        return CanShoot(unit, target, primary, GarrisonBonus(unit)) ? primary : null;
    }

    private bool AdvanceFocusedAttacks()
    {
        if (_focusedAttackers.Count == 0) return false;
        // Chase after zombie movement and vault landings, with the updated allied sight.
        if (_focusedAttackers.Count > 1)
            _focusedAttackers.Sort(static (left, right) => left.Unit.Id.CompareTo(right.Unit.Id));
        bool changedSight = false;
        foreach (var (unit, chase) in _focusedAttackers)
        {
            if (chase == null) continue;
            AdvanceUnit(unit, MoveFocusedAttack(unit, chase));
            changedSight |= (Vector2I)unit.Position != (Vector2I)unit.PreviousPosition;
        }
        return changedSight;
    }

    private Vector2 MoveFocusedAttack(Unit unit, UnitOrder order)
    {
        var target = FocusedTarget(order.TargetUnitId);
        if (target == null || FocusedWeapon(unit, target) != null) return unit.Position;
        if (unit.Garrisoned) DetachGarrison(unit);

        Vector2 aim = target.Position;
        // FormationCenter records the last planned enemy position, including at a blocked shore.
        bool staleStop = unit.Route.Count == 0 && ((Vector2I)aim != (Vector2I)unit.FormationCenter ||
            unit.Position == unit.FormationCenter && aim != unit.FormationCenter);
        if (unit.RouteVersion != _map.Version || aim.DistanceSquaredTo(unit.FormationCenter) >= 1 || staleStop)
        {
            unit.FormationCenter = aim;
            var grid = _planner.FriendlyGrid;
            if (grid.Clear(unit.Position, aim, grassOnly: true))
            {
                unit.RouteVersion = _map.Version;
                unit.Slot = aim;
                unit.Route.Clear();
                unit.Route.Enqueue(aim);
            }
            else
            {
                unit.Slot = grid.ClosestReachable(unit.Position, aim);
                _planner.Plan(unit, null);
            }
        }

        return unit.Route.TryPeek(out var waypoint) ? Steer(unit, waypoint) : unit.Position;
    }

    private void ResolveFocusedAttack(Unit unit, UnitOrder order)
    {
        var target = FocusedTarget(order.TargetUnitId);
        var weapon = target == null ? null : FocusedWeapon(unit, target);
        unit.MeleeMode = weapon != null && weapon == unit.Definition.SecondaryWeapon;
        unit.TargetId = weapon == null ? 0 : target.Id;
        if (weapon == null || Tick < unit.NextAttackTick) return;

        unit.NextAttackTick = Tick + weapon.AttackTicks;
        Shoot(unit.Id, unit.OwnerId, unit.Position, target, weapon);
    }

    private void FinishLostFocusedAttacks()
    {
        foreach (var (unit, _) in _focusedAttackers)
        {
            if (unit.HealthHundredths == 0) continue;
            while (unit.Orders.TryPeek(out var order) && order.Kind == UnitOrderKind.AttackUnit &&
                FocusedTarget(order.TargetUnitId) == null)
            {
                unit.FinishFocus();
                unit.MeleeMode = false;
            }
            if (unit.Garrisoned && unit.CurrentOrder is not (null or UnitOrderKind.AttackUnit)) DetachGarrison(unit);
        }
        _focusedAttackers.Clear();
    }
}
