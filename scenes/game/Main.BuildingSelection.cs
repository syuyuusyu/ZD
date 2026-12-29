using Godot;
using System.Collections.Generic;

public partial class Main
{
    private readonly HashSet<int> _selectedBuildings = new();
    private readonly List<int> _removableBuildings = new();
    private readonly List<int> _upgradeBuildings = new();
    private BuildingKind _selectionKind;
    private int _selectedBuilding; // Single selection only, for production and range overlays.
    private ulong _confirmRemovalUntil;
    internal IReadOnlySet<int> SelectedBuildings => _selectedBuildings;

    private void ClearBuildingSelection()
    {
        if (_selectedBuildings.Count == 0) return;
        _selectedBuildings.Clear();
        _removableBuildings.Clear();
        _upgradeBuildings.Clear();
        _confirmRemovalUntil = 0;
        _selectedBuilding = 0;
        _buildings.SetGroupSelection(null);
        _hud.UpdateBuildingSelection(0, 0, false);
        _hud.UpdateBuildingUpgrades(null, 0, default, CommandResult.Invalid);
    }

    private void SelectBuilding(Building clicked, bool doubleClick)
    {
        Orders.ClearSelection();
        ClearBuildingSelection();
        _selectionKind = clicked.Definition.Kind;
        _selectedBuildings.Add(clicked.Id);
        if (doubleClick && clicked.OwnerId == PlayerId)
        {
            var canvas = GetCanvasTransform();
            var viewport = GetViewportRect();
            foreach (var site in World.Buildings.Values)
            {
                if (site.OwnerId != PlayerId || site.Definition.Kind != _selectionKind) continue;
                var definition = site.Definition;
                if (definition.IsGate)
                {
                    for (int i = 0; i < definition.CellCount; i++)
                    {
                        var center = (Vector2)definition.CellAt(site.Origin, i) + Vector2.One / 2;
                        if (viewport.HasPoint(canvas * _camera.Projection.ToWorld(center)))
                        {
                            _selectedBuildings.Add(site.Id);
                            break;
                        }
                    }
                }
                else
                {
                    var center = (Vector2)site.Origin + Vector2.One * definition.Size / 2;
                    if (viewport.HasPoint(canvas * _camera.Projection.ToWorld(center)))
                        _selectedBuildings.Add(site.Id);
                }
            }
        }
        RefreshBuildingSelection(true);
    }

    private void RefreshBuildingSelection(bool changed = false)
    {
        if (_selectedBuildings.Count == 0) return;
        int previousCount = _selectedBuildings.Count;
        int previousRemovable = _removableBuildings.Count;
        int lastId = 0;
        _removableBuildings.Clear();
        foreach (int id in _selectedBuildings)
        {
            if (!World.Buildings.TryGetValue(id, out var site) ||
                (previousCount > 1 && site.Definition.Kind != _selectionKind))
            {
                _selectedBuildings.Remove(id);
                continue;
            }
            lastId = id;
            var action = site.Complete ? BuildAction.Demolish : BuildAction.Cancel;
            if (World.CheckManagement(PlayerId, site, action) == CommandResult.Success)
                _removableBuildings.Add(id);
        }
        if (previousRemovable != _removableBuildings.Count) _confirmRemovalUntil = 0;
        if (changed || previousCount != _selectedBuildings.Count)
        {
            _confirmRemovalUntil = 0;
            _selectedBuilding = _selectedBuildings.Count == 1 ? lastId : 0;
            _buildings.SetGroupSelection(_selectedBuildings.Count > 1 ? _selectedBuildings : null);
        }
        _hud.UpdateBuildingSelection(_selectedBuildings.Count, _removableBuildings.Count, _confirmRemovalUntil != 0);
        _upgradeBuildings.Clear();
        BuildingKind? source = _selectedBuildings.Count > 1 ? _selectionKind : null;
        Price total = default;
        CommandResult reason = CommandResult.Invalid;
        if (World.EconomyEnabled && source.HasValue && EconomyRules.UpgradeTarget(_selectionKind).HasValue)
        {
            foreach (int id in _selectedBuildings) _upgradeBuildings.Add(id);
            _upgradeBuildings.Sort();
            reason = World.FilterAffordableUpgrades(PlayerId, _selectionKind, _upgradeBuildings, out total);
        }
        _hud.UpdateBuildingUpgrades(source, _upgradeBuildings.Count, total, reason);
    }

    private void RepairSelectedBuilding()
    {
        if (World.Buildings.TryGetValue(_selectedBuilding, out var building) && building.OwnerId == PlayerId &&
            building.Complete && building.Health < building.Definition.MaxHealth)
            Orders.Manage(BuildAction.Repair, building.Id);
    }

    private void SelectTowerCrew()
    {
        if (!World.Buildings.TryGetValue(_selectedBuilding, out var tower) ||
            !tower.Definition.IsWatchtower || tower.OwnerId != PlayerId) return;
        Orders.SelectGarrison(tower.Id);
        if (Orders.Selected.Count > 0) ClearBuildingSelection();
    }

    private void UpgradeSelectedBuildings()
    {
        RefreshBuildingSelection();
        if (_upgradeBuildings.Count == 0) return;
        foreach (int id in _upgradeBuildings) Orders.Produce(id, ProductionAction.Upgrade);
        ClearBuildingSelection();
    }

    private void RemoveSelectedBuildings()
    {
        RefreshBuildingSelection();
        if (_removableBuildings.Count == 0) return;
        ulong now = Time.GetTicksMsec();
        if (_selectedBuildings.Count > 1 && now >= _confirmRemovalUntil)
        {
            _confirmRemovalUntil = now + 4000;
            _hud.UpdateBuildingSelection(_selectedBuildings.Count, _removableBuildings.Count, true);
            return;
        }
        // Refunds and power changes must follow a stable order, including on a LAN guest.
        _removableBuildings.Sort();
        foreach (int id in _removableBuildings)
            Orders.Manage(World.Buildings[id].Complete ? BuildAction.Demolish : BuildAction.Cancel, id);
        ClearBuildingSelection();
    }
}
