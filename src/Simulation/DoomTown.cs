using Godot;
using System;
using System.Collections.Generic;

internal enum DoomKind { House, Shop, WaterTower, Factory, TownHall, Hospital }

internal static class DoomRules
{
    internal readonly record struct Plan(string Name, int Size, int Health, int Capacity, int Batch,
        int Executives, int Chubbies, int Vaulters, int Spitters)
    {
        internal UnitType TypeAt(int index)
        {
            // 37 is coprime to every capacity. A blocked door never consumes a slot.
            int slot = (index * 37 + Capacity / 2) % Capacity;
            if (slot < Executives) return UnitType.Executive;
            if (slot < Executives + Chubbies) return UnitType.Chubby;
            if (slot < Executives + Chubbies + Vaulters) return UnitType.Vaulter;
            if (slot < Executives + Chubbies + Vaulters + Spitters) return UnitType.Spitter;
            return UnitType.Runner;
        }
    }

    private static Plan Standard(DoomKind kind) => kind switch
    {
        DoomKind.House => new("废弃民居", 2, 400, 52, 4, 4, 0, 0, 0),
        DoomKind.Shop => new("街角杂货铺", 3, 800, 104, 8, 14, 2, 0, 0),
        DoomKind.WaterTower => new("腐蚀水塔", 2, 300, 26, 2, 2, 0, 0, 0),
        DoomKind.Factory => new("废弃工厂", 4, 1600, 182, 14, 26, 8, 4, 0),
        DoomKind.TownHall => new("感染镇公所", 5, 2400, 260, 20, 44, 8, 6, 4),
        DoomKind.Hospital => new("隔离医院", 3, 1100, 130, 10, 20, 4, 4, 6),
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    internal static Plan For(DoomKind kind, int maximumSide = 0)
    {
        var plan = Standard(kind);
        if (maximumSide == 0) return plan;
        ReadOnlySpan<int> capacities = maximumSide switch
        {
            < 160 => [180, 360, 120, 600, 960, 440],
            < 240 => [160, 320, 80, 600, 960, 440],
            _ => [180, 360, 120, 700, 1040, 500]
        };
        int capacity = capacities[(int)kind];
        int Scale(int count) => (count * capacity + plan.Capacity / 2) / plan.Capacity;
        return plan with
        {
            Capacity = capacity,
            Batch = plan.Batch * 4,
            Executives = Scale(plan.Executives),
            Chubbies = Scale(plan.Chubbies),
            Vaulters = Scale(plan.Vaulters),
            Spitters = Scale(plan.Spitters)
        };
    }

    internal static int Size(DoomKind kind) => For(kind).Size;
    internal static int Capacity(DoomKind kind, int maximumSide = 0) => For(kind, maximumSide).Capacity;
    internal static string Name(DoomKind kind) => For(kind).Name;
}

internal sealed class DoomBuilding(int id, DoomLot lot, DoomRules.Plan plan)
{
    internal int Id { get; } = id;
    internal DoomKind Kind => lot.Kind;
    internal Vector2I Origin => lot.Origin;
    internal DoomRules.Plan Plan { get; } = plan;
    internal int Size => Plan.Size;
    internal int MaxHealth => Plan.Health;
    internal int Capacity => Plan.Capacity;
    internal Vector2 Center => (Vector2)Origin + Vector2.One * (Size / 2f);
    internal int Health { get; set; } = plan.Health;
    internal int Remaining { get; set; } = plan.Capacity;
    internal int Discarded { get; set; }
    internal int Pending, NextRelease;
    internal Vector2 Stimulus;
    internal Vector2 Edge(Vector2 point) => point.Clamp(Origin, Origin + Vector2I.One * Size);
}

public sealed partial class TestMap
{
    private DoomBuilding[,] _doomCells;
    internal DoomBuilding DoomAt(Vector2I cell) =>
        _doomCells != null && InBounds(cell) ? _doomCells[cell.X, cell.Y] : null;

    // Unlike player walls these are solid to the attacking side and cannot be
    // broken by it. The terrain-only assault field must route around them too.
    internal void SetDoomBuilding(DoomBuilding site, int tick)
    {
        RestoreDoomSite(site);
        bool destroyed = site.Health == 0;
        Version++;
        TerrainVersion++;
        BuildingChanged?.Invoke(new(tick, Version, site.Origin, site.Size, destroyed ? site.Id : 0, destroyed ? 0 : site.Id));
    }

    internal void RestoreDoomSite(DoomBuilding site) =>
        StampDoomSite(site, occupied: site.Health != 0);

    internal void ClearDoomSite(DoomBuilding site) => StampDoomSite(site, occupied: false);

    private void StampDoomSite(DoomBuilding site, bool occupied)
    {
        _doomCells ??= new DoomBuilding[Extent, Extent];
        for (int y = site.Origin.Y; y < site.Origin.Y + site.Size; y++)
        for (int x = site.Origin.X; x < site.Origin.X + site.Size; x++)
        {
            _doomCells[x, y] = occupied ? site : null;
            _buildings[x, y] = occupied ? site.Id : 0;
        }
    }
}

public sealed partial class UnitWorld
{
    private readonly List<DoomBuilding> _doomBuildings = new();
    private readonly List<DoomBuilding> _collapsedDoomBuildings = new();
    internal IReadOnlyList<DoomBuilding> DoomBuildings => _doomBuildings;
    internal int DoomAssaultSpawned { get; private set; }
    private bool DoomAssault => Phase == DefensePhase.Fighting && Wave == WaveCount;
    private bool MaximumDoom => Difficulty == HordeDifficulty.Maximum && _map.RandomEconomy;
    internal int PendingDoomSpawns => DoomAssault ? DoomResidents : 0;
    internal int DoomResidents
    {
        get
        {
            int remaining = 0;
            foreach (var site in _doomBuildings) remaining += site.Remaining;
            foreach (var site in _collapsedDoomBuildings) remaining += site.Remaining;
            return remaining;
        }
    }

    private void StartDoomTown(DoomTownLayout town)
    {
        int maximumSide = MaximumDoom ? _map.BuildArea.Size.X : 0;
        foreach (var lot in town.Lots)
        {
            var site = new DoomBuilding(checked(++_lastEntityId), lot, DoomRules.For(lot.Kind, maximumSide));
            _doomBuildings.Add(site);
            _map.SetDoomBuilding(site, Tick);
        }
        SpawnDoomRoamers(town.Streets);
        if (maximumSide > 0) SpawnDoomRoamers(town.Outskirts);
    }

    private void SpawnDoomRoamers(Vector2I[] cells)
    {
        for (int i = 0; i < cells.Length; i++)
        {
            var type = (i % 10) switch
            {
                0 => UnitType.Executive, 1 or 2 or 3 => UnitType.Walker, _ => UnitType.Runner
            };
            SpawnZombie((Vector2)cells[i] + Vector2.One * 0.5f, type: type);
        }
    }

    private DoomBuilding DoomById(int id)
    {
        foreach (var site in _doomBuildings)
            if (site.Id == id) return site;
        return null;
    }

    private bool CanHitDoom(Vector2 from, int source, int ownerId, WeaponDefinition weapon, DoomBuilding site,
        int rangeBonus = 0)
    {
        if (site.Health == 0 || Fog != null && !Fog.IsVisible(site)) return false;
        var edge = site.Edge(from);
        float range = weapon.AttackRange + rangeBonus;
        float distance = from.DistanceSquaredTo(edge);
        return distance >= weapon.MinRange * weapon.MinRange && distance <= range * range &&
            CanFireThrough(from, edge, source, weapon.BlocksOnWalls, ownerId, targetId: site.Id);
    }

    private DoomBuilding FindDoomTarget(Vector2 from, int source, int ownerId, WeaponDefinition weapon, int rangeBonus = 0)
    {
        var town = _map.BattleLayout.DoomTown.Area;
        if (town.HasArea() && !town.Grow(Mathf.CeilToInt(weapon.AttackRange) + rangeBonus + 1).HasPoint((Vector2I)from)) return null;
        DoomBuilding best = null;
        float nearest = float.MaxValue;
        foreach (var site in _doomBuildings)
        {
            float distance = from.DistanceSquaredTo(site.Edge(from));
            if (distance >= nearest || !CanHitDoom(from, source, ownerId, weapon, site, rangeBonus)) continue;
            nearest = distance;
            best = site;
        }
        return best;
    }

    private void ShootDoomBuilding(int source, Vector2 from, DoomBuilding site, WeaponDefinition weapon)
    {
        int damage = Math.Min(site.Health, weapon.DirectDamage > 0 ? weapon.DirectDamage : weapon.Damage);
        var edge = site.Edge(from);
        EmitCombat(CombatEventKind.Shot, source, site.Id, from, edge, damage);
        if (weapon.NoiseRadius > 0) EmitNoise(source, from, weapon.NoiseRadius);
        site.Health -= damage;
        EmitCombat(CombatEventKind.Damage, source, site.Id, from, edge, damage);
        if (site.Health == 0)
        {
            if (MaximumDoom && site.Remaining > 0)
            {
                site.Discarded = site.Remaining / 2;
                site.Remaining -= site.Discarded;
                site.Pending = site.Remaining;
                site.Stimulus = from;
                _collapsedDoomBuildings.Add(site);
            }
            else site.Pending = site.Remaining = 0;
            EmitCombat(CombatEventKind.Death, source, site.Id, site.Center, site.Center, 0);
            _doomBuildings.Remove(site);
            _map.SetDoomBuilding(site, Tick);
        }
        else if (site.Remaining > 0 && site.Pending == 0 && Tick >= site.NextRelease)
        {
            site.Pending = site.Plan.Batch;
            site.Stimulus = from;
        }
    }

    // Resolve after all shots. Direct hits take priority over noise, and
    // demolition replaces the normal batch with an escape from the rubble.
    private void AdvanceDoomTown()
    {
        bool maximum = MaximumDoom, assault = DoomAssault;
        foreach (var site in _doomBuildings)
        {
            if (site.Remaining == 0) continue;
            if (site.Pending == 0)
            {
                if (Tick < site.NextRelease) continue;
                if (assault) site.Pending = site.Plan.Batch;
                else
                {
                    foreach (var noise in _audibleNoise)
                    {
                        if (noise.Amount <= 0 || noise.From.DistanceSquaredTo(site.Edge(noise.From)) >
                            (float)noise.Amount * noise.Amount) continue;
                        int standardBatch = maximum ? site.Plan.Batch / 4 : site.Plan.Batch;
                        int count = noise.Amount <= 6 ? Math.Clamp(standardBatch / 4, 1, 3)
                            : Math.Clamp(standardBatch / 2, 3, 8);
                        if (maximum) count *= 3;
                        if (count <= site.Pending) continue;
                        site.Pending = count;
                        site.Stimulus = noise.From;
                    }
                }
                if (site.Pending == 0) continue;
            }
            if (site.NextRelease <= Tick)
                site.NextRelease = Tick + (maximum ? 5 * TicksPerSecond / 2 : 5 * TicksPerSecond);
            ReleaseDoomBatch(site, assault, maximum);
        }

        for (int i = 0; i < _collapsedDoomBuildings.Count;)
        {
            var site = _collapsedDoomBuildings[i];
            ReleaseDoomBatch(site, assault, maximum);
            if (site.Remaining == 0) _collapsedDoomBuildings.RemoveAt(i);
            else i++;
        }
    }

    private void ReleaseDoomBatch(DoomBuilding site, bool assault, bool maximum)
    {
        int size = site.Size, pendingBefore = site.Pending;
        for (int y = -1; y <= size && site.Pending > 0; y++)
        for (int x = -1; x <= size && site.Pending > 0; x++)
        {
            if (site.Health > 0 && x >= 0 && y >= 0 && x < size && y < size) continue;
            var cell = site.Origin + new Vector2I(x, y);
            if (!_map.IsWalkable(cell) || _index.Occupied(cell)) continue;
            var type = site.Plan.TypeAt(site.Capacity - site.Remaining - site.Discarded);
            var unit = SpawnZombie((Vector2)cell + Vector2.One * 0.5f, assault, type);
            if (assault) DoomAssaultSpawned++;
            else
            {
                unit.Investigation = site.Stimulus;
                unit.State = ZombieState.Investigate;
            }
            site.Pending--;
            if (--site.Remaining == 0) site.Pending = 0;
        }
        if (assault && site.Pending > 0 && (!maximum || site.Pending == pendingBefore)) AssaultBlocked = true;
    }
}
