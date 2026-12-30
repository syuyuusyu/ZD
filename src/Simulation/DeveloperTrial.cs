using Godot;
using System;

public sealed partial class UnitWorld
{
    public bool DeveloperEnabled { get; private set; }
    internal bool InstantProduction { get; private set; }
    internal bool FreeBuild { get; private set; }

    private bool CanUseDeveloperTools => DeveloperEnabled && EconomyEnabled && SecondBaseId == 0 && !MatchFinished;

    public void StartDeveloperTrial()
    {
        if (_commands.Count != 0 || _edits.Count != 0)
            throw new InvalidOperationException("Developer trial requires a fresh world.");
        StartEconomy(difficulty: HordeDifficulty.Trial);
        DeveloperEnabled = true;
    }

    internal void SetInstantProduction(bool enabled)
    {
        if (CanUseDeveloperTools) InstantProduction = enabled;
    }

    internal void SetFreeBuild(bool enabled)
    {
        if (CanUseDeveloperTools) FreeBuild = enabled;
    }

    internal void FillDeveloperStock()
    {
        if (!CanUseDeveloperTools) return;
        int capacity = StorageCapacity(1);
        // A whole capacity's worth of deposits fills each stock. ChangeStock
        // keeps any surplus already held after the loss of a warehouse.
        ChangeStock(1, new Price(capacity * EconomyRules.GoldStorageFactor,
            capacity, capacity, capacity, Oil: capacity));
    }

    internal void UnlockDeveloperTech()
    {
        if (!CanUseDeveloperTools) return;
        foreach (var product in Enum.GetValues<Product>())
            if (EconomyRules.Item(product) is { Unit: null })
                _tech[1] |= EconomyRules.ResearchFlag(product);

        // An unlocked research item cannot also be present in a saved queue.
        // Refund those redundant jobs under the normal cancellation limits.
        foreach (var building in _buildings.Values)
        {
            if (building.OwnerId != 1) continue;
            for (int i = building.Jobs.Count - 1; i >= 0; i--)
            {
                if (building.Jobs[i] == Product.Observer ||
                    EconomyRules.Item(building.Jobs[i]) is not { Unit: null } research) continue;
                ChangeStock(1, research.Cost);
                RemoveJob(building, i);
                if (i == 0) building.WorkTicks = 0;
            }
        }
    }

    internal int SpawnDeveloperZombies(UnitType type, int count, Vector2I origin)
    {
        if (!CanUseDeveloperTools || count is < 1 or > 100 || !TestMap.Contains(origin) ||
            Rules.For(type) is not { IsZombie: true } definition)
            return 0;
        count = Math.Min(count, MaxSnapshotUnits - _units.Count);

        int spawned = 0;
        // Visit concentric square perimeters, in row and column order.
        for (int radius = 0; radius < TestMap.Size && spawned < count; radius++)
        {
            int left = origin.X - radius, right = origin.X + radius;
            int top = origin.Y - radius, bottom = origin.Y + radius;
            for (int y = Math.Max(0, top); y <= Math.Min(TestMap.Size - 1, bottom) && spawned < count; y++)
            {
                int stride = y == top || y == bottom ? 1 : radius * 2;
                for (int x = left; x <= right && spawned < count; x += stride)
                {
                    var cell = new Vector2I(x, y);
                    if (!TestMap.Contains(cell)) continue;
                    // A giant starts at the center of a 2×2 footprint anchored here.
                    var position = (Vector2)cell + Vector2.One * (definition.NeedsWidePath ? 1f : 0.5f);
                    if (!CanSpawnDeveloperZombie(definition, cell, position)) continue;
                    var zombie = SpawnUnit(0, position, type, assault: false, developerSpawn: true);
                    zombie.State = ZombieState.Wander;
                    zombie.Approach = position;
                    spawned++;
                }
            }
        }
        return spawned;
    }

    private bool CanSpawnDeveloperZombie(UnitDefinition definition, Vector2I cell, Vector2 position)
    {
        bool Occupied(Vector2I tile) => _index.Occupied(tile) || IsExit(tile) || WideUnitOverlaps(tile);
        if (!definition.NeedsWidePath) return _map.IsWalkable(cell) && !Occupied(cell);
        if (!CanStandWide(position)) return false;
        var min = WideMin(position);
        var max = WideMax(position);
        for (int y = min.Y; y <= max.Y; y++)
        for (int x = min.X; x <= max.X; x++)
            if (Occupied(new(x, y))) return false;
        return true;
    }
}
