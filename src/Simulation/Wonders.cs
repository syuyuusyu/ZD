using Godot;
using System.Collections.Generic;

public sealed partial class UnitWorld
{
    // A construction site reserves its kind for the entire team.
    private readonly Dictionary<BuildingKind, Building> _wonders = new();

    private bool AcademyOperating =>
        _wonders.TryGetValue(BuildingKind.ImmortalsAcademy, out var academy) && Operating(academy);
    private bool AtlasReady =>
        _wonders.TryGetValue(BuildingKind.AtlasConverter, out var atlas) && Operating(atlas) && AtlasHasFeedstock(atlas);

    private void PromoteAcademyVeterans()
    {
        if (!AcademyOperating) return;
        foreach (var unit in _units.Values)
            if (!unit.IsZombie && unit.Definition.VeteranThreshold > 0)
                unit.Experience = unit.Definition.VeteranThreshold;
    }

    public static Rect2I VictoryBounds(Vector2I origin, int extent = TestMap.Size) =>
        ServiceBounds(origin, EconomyRules.Building(BuildingKind.VictoryMemorial).Definition.Size,
            EconomyRules.VictoryRadius, extent);

    public static bool VictoryCoversHome(Vector2I origin, Building home) =>
        EconomyRules.IsHousing(home.Definition.Kind) && Operating(home) &&
        CoversTent(origin, EconomyRules.Building(BuildingKind.VictoryMemorial).Definition.Size,
            EconomyRules.VictoryRadius, home.Origin);

    private static int VictoryGoldPerHome(int gold) => (gold * EconomyRules.VictoryBonusPercent + 50) / 100;

    public (int Tents, int Gold) VictoryCoverage(int playerId, Vector2I origin)
    {
        if (!EconomyEnabled || !HasEconomyAccount(playerId) || !_map.InBounds(origin)) return default;
        int tents = 0, gold = 0;
        foreach (var building in _buildings.Values)
        {
            if (building.OwnerId != playerId || !VictoryCoversHome(origin, building)) continue;
            tents++;
            gold += VictoryGoldPerHome(EconomyRules.Building(building.Definition.Kind).GoldChange);
        }
        return (tents, gold);
    }

    public bool AtlasHasFeedstock(Building building)
    {
        if (building.Definition.Kind != BuildingKind.AtlasConverter) return false;
        var stock = _stock[building.OwnerId];
        var feedstock = EconomyRules.AtlasFeedstock;
        return stock.Wood >= feedstock.Wood && stock.Stone >= feedstock.Stone && stock.Iron >= feedstock.Iron;
    }
}
