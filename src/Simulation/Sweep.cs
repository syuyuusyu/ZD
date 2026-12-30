using Godot;
using System.Collections.Generic;

public sealed partial class UnitWorld
{
    private readonly List<int> _sweepHits = new();

    // Strike has already checked the primary target's range and line of attack.
    // As with defender melee, a shortened custom splash radius never drops that target.
    private void Sweep(Unit attacker, Vector2 aim, WeaponDefinition weapon)
    {
        var from = attacker.Position;
        var direction = from == aim ? Vector2.Right : (aim - from).Normalized();
        float cosine = Mathf.Cos(Mathf.DegToRad(weapon.ArcDegrees * 0.5f));
        float radiusSquared = weapon.Radius * weapon.Radius;
        bool InArc(Vector2 point)
        {
            var offset = point - from;
            return offset.LengthSquared() <= radiusSquared &&
                offset.Dot(direction) >= cosine * offset.Length() &&
                CanFireThrough(from, point.MoveToward(from, 0.01f), attacker.Id, weapon.BlocksOnWalls);
        }

        // Low walls transmit the swing. Test all higher obstacles before applying
        // any damage so a destroyed building cannot expose another victim mid-swing.
        _sweepHits.Clear();
        _sweepHits.Add(attacker.TargetId);
        _index.Query(from, weapon.Radius, _combatNearby, soldiersOnly: !weapon.FriendlyFire);
        foreach (var victim in _combatNearby)
            if (victim != attacker && victim.Id != attacker.TargetId && !victim.Garrisoned && InArc(victim.Position))
                _sweepHits.Add(victim.Id);
        if (_buildings.Count != 0)
            foreach (var building in NearbyBuildings((Vector2I)from))
                if (building.Id != attacker.TargetId && InArc(BuildingEdge(from, building)))
                    _sweepHits.Add(building.Id);

        EmitCombat(CombatEventKind.Sweep, attacker.Id, attacker.TargetId, from, aim, attacker.Definition.Id);
        _sweepHits.Sort();
        foreach (int id in _sweepHits)
        {
            if (_units.TryGetValue(id, out var unit))
                DamageUnit(attacker.Id, from, unit, weapon.Damage, weapon.DamageType);
            else if (_buildings.TryGetValue(id, out var building))
                DamageBuilding(attacker.Id, from, building, weapon.Damage);
        }
    }
}
