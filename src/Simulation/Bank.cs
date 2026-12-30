using Godot;
using System.Collections.Generic;

public sealed partial class UnitWorld
{
    private readonly List<Building> _banks = new();

    public static Rect2I BankBounds(Vector2I origin, int extent = TestMap.Size) =>
        ServiceBounds(origin, EconomyRules.BankSize, EconomyRules.BankRadius, extent);

    public bool BankCoversTent(Vector2I bankOrigin, Building tent, bool onlyNew) =>
        EconomyRules.IsHousing(tent.Definition.Kind) && Operating(tent) &&
        CoversTent(bankOrigin, EconomyRules.BankSize, EconomyRules.BankRadius, tent.Origin) &&
        (!onlyNew || !HasBankBonus(tent.OwnerId, tent.Origin));

    public bool HasBankBonus(int playerId, Vector2I tentOrigin)
    {
        if (_banks.Count == 0 || !HasEconomyAccount(playerId) || !_map.InBounds(tentOrigin)) return false;
        foreach (var bank in _banks)
            if (Operating(bank) && CoversTent(bank.Origin, EconomyRules.BankSize,
                EconomyRules.BankRadius, tentOrigin)) return true;
        return false;
    }

    // A preview counts only incremental income. For an existing bank, show all
    // operating homes in its range even if another bank also covers them.
    public (int Tents, int Gold) BankCoverage(int playerId, Vector2I bankOrigin, bool onlyNew)
    {
        if (!EconomyEnabled || !HasEconomyAccount(playerId) || !_map.InBounds(bankOrigin)) return default;
        int tents = 0, gold = 0;
        foreach (var tent in _buildings.Values)
        {
            if (tent.OwnerId != playerId || !BankCoversTent(bankOrigin, tent, onlyNew)) continue;
            tents++;
            gold += EconomyRules.BankGoldPerHome(tent.Definition.Kind);
        }
        return (tents, gold);
    }
}
