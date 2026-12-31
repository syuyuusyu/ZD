using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;

public sealed partial class UnitWorld
{
    private readonly List<Building> _acidBuildings = new();

    private ZombieTarget FindAcidTarget(Unit spitter, WeaponDefinition weapon)
    {
        var from = spitter.Position;
        float range = weapon.AttackRange;
        float reachSquared = range * range;
        ZombieTarget chase = default;
        if (spitter.AggroSourceId != 0 && TryGetAggroSource(spitter, out var defender, out var tower))
        {
            int targetId = defender?.Id ?? tower.Id;
            var point = defender != null ? defender.Position : BuildingEdge(from, tower);
            float distance = from.DistanceSquaredTo(point);
            if (distance <= reachSquared && AcidLineClear(from, point, tower?.Id ?? 0))
                return new ZombieTarget(targetId, point, distance,
                    defender != null ? defender.Definition.Attraction : tower.Definition.Attraction);

            chase = FindAggroTarget(spitter, defender, tower);
            if (chase.Id == targetId && chase.DistanceSquared > reachSquared) return chase;
        }

        ZombieTarget best = default;
        ZombieTarget bestWall = default;
        void Consider(ref ZombieTarget current, int id, Vector2 point, int attraction, int buildingId)
        {
            float distance = from.DistanceSquaredTo(point);
            if (distance > reachSquared) return;
            var candidate = new ZombieTarget(id, point, distance, attraction);
            if (current.Id != 0 && !_preferTarget(candidate, current)) return;
            if (AcidLineClear(from, point, buildingId)) current = candidate;
        }

        if (_units.Count > ZombieCount)
        {
            _index.Query(from, range, _combatNearby, soldiersOnly: true);
            foreach (var unit in _combatNearby)
                if (!unit.Garrisoned) Consider(ref best, unit.Id, unit.Position, unit.Definition.Attraction, 0);
        }
        if (_buildings.Count > 0)
            foreach (var building in NearbyBuildings((Vector2I)from))
            {
                if (building.Infected) continue;
                if (building.Definition.IsWall)
                {
                    if (best.Id == 0)
                        Consider(ref bestWall, building.Id, BuildingEdge(from, building), building.Definition.Attraction, building.Id);
                }
                else Consider(ref best, building.Id, BuildingEdge(from, building), building.Definition.Attraction, building.Id);
            }
        if (best.Id != 0) return best;
        if (bestWall.Id != 0) return bestWall;
        if (chase.Id != 0 && chase.DistanceSquared > reachSquared) return chase;
        // Shooting and walking have different blockers. Only chase targets on a clear walking line.
        return FindLocalTarget(spitter, spitter.Definition.SightRange, reachSquared);
    }

    private bool AcidLineClear(Vector2 from, Vector2 to, int targetBuildingId)
    {
        bool Passable(Vector2I cell)
        {
            if (_map[cell] == Terrain.Rock) return false;
            int id = _map.BuildingAt(cell, includeTraps: false);
            return id == 0 || id == targetBuildingId ||
                (_buildings.TryGetValue(id, out var building) && building.Definition.IsWall);
        }

        var cell = (Vector2I)from;
        var goal = (Vector2I)to;
        if (!Passable(cell)) return false;
        double dx = (double)to.X - from.X;
        double dy = (double)to.Y - from.Y;
        int stepX = Math.Sign(dx);
        int stepY = Math.Sign(dy);
        double absX = Math.Abs(dx);
        double absY = Math.Abs(dy);
        while (cell != goal)
        {
            // Compare boundary crossings without division. Include both side cells at a corner.
            double crossX = cell.X == goal.X ? double.PositiveInfinity :
                Math.Abs((double)cell.X + (stepX > 0 ? 1 : 0) - from.X) * absY;
            double crossY = cell.Y == goal.Y ? double.PositiveInfinity :
                Math.Abs((double)cell.Y + (stepY > 0 ? 1 : 0) - from.Y) * absX;
            int x = crossX <= crossY ? stepX : 0;
            int y = crossY <= crossX ? stepY : 0;
            if (x != 0 && y != 0 && (!Passable(cell + new Vector2I(x, 0)) || !Passable(cell + new Vector2I(0, y))))
                return false;
            cell += new Vector2I(x, y);
            if (!Passable(cell)) return false;
        }
        return true;
    }

    private void LaunchAcid(Unit spitter, ZombieTarget target, WeaponDefinition weapon)
    {
        spitter.State = ZombieState.Attack;
        if (Tick < spitter.NextAttackTick) return;
        spitter.NextAttackTick = Tick + weapon.AttackTicks;
        var from = spitter.Position;
        _acidShots.Add(new AcidShot(spitter.Id, from, target.Point, Tick + AcidFlightTicks));
        EmitCombat(CombatEventKind.AcidLaunch, spitter.Id, target.Id, from, target.Point, weapon.Damage);
        if (weapon.NoiseRadius > 0) EmitNoise(spitter.Id, from, weapon.NoiseRadius);
    }

    private void ResolveAcidShots()
    {
        if (_acidShots.Count == 0 || _acidShots[0].ImpactTick > Tick) return;
        long start = Stopwatch.GetTimestamp();
        long candidates = Candidates;
        var weapon = Rules.For(UnitType.Spitter).Weapon;
        int resolved = 0;
        do
        {
            var shot = _acidShots[resolved++];
            EmitCombat(CombatEventKind.AcidImpact, shot.SourceId, 0, shot.From, shot.To, weapon.Damage);
            _index.Query(shot.To, weapon.Radius, _combatNearby, soldiersOnly: true);
            _combatNearby.Sort((a, b) => a.Id.CompareTo(b.Id));
            foreach (var unit in _combatNearby)
                if (!unit.Garrisoned) DamageUnit(shot.SourceId, shot.To, unit, weapon.Damage, weapon.DamageType);

            CollectAcidBuildings(shot.To, weapon.Radius);
            foreach (var building in _acidBuildings)
                DamageBuilding(shot.SourceId, shot.To, building, weapon.Damage);
        } while (resolved < _acidShots.Count && _acidShots[resolved].ImpactTick <= Tick);

        _acidShots.RemoveRange(0, resolved);
        _combatNearby.Clear();
        _acidBuildings.Clear();
        CombatMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        CombatCandidates += Candidates - candidates;
    }

    private void CollectAcidBuildings(Vector2 center, float radius)
    {
        _acidBuildings.Clear();
        // Include cells whose far edge touches the splash bounds exactly.
        int minX = Math.Max(0, Mathf.CeilToInt(center.X - radius) - 1);
        int minY = Math.Max(0, Mathf.CeilToInt(center.Y - radius) - 1);
        int maxX = Math.Min(_map.Extent - 1, Mathf.FloorToInt(center.X + radius));
        int maxY = Math.Min(_map.Extent - 1, Mathf.FloorToInt(center.Y + radius));
        float rangeSquared = radius * radius;
        for (int y = minY; y <= maxY; y++)
        for (int x = minX; x <= maxX; x++)
        {
            int id = _map.BuildingAt(new Vector2I(x, y));
            if (id != 0 && _buildings.TryGetValue(id, out var building) && !_acidBuildings.Contains(building) &&
                center.DistanceSquaredTo(BuildingEdge(center, building)) <= rangeSquared)
                _acidBuildings.Add(building);
        }
        _acidBuildings.Sort((a, b) => a.Id.CompareTo(b.Id));
    }
}
