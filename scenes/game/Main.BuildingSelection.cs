using Godot;
using System.Collections.Generic;

public partial class Main
{
    private readonly HashSet<int> _selectedBuildings = new();
    private readonly List<int> _removableBuildings = new();
    private readonly List<int> _upgradeBuildings = new();
    private readonly List<Building> _rallyBuildings = new();
    private readonly List<(UnitType? Unit, BuildingKind? Building)> _selectionTypes = new();
    private readonly HashSet<UnitType> _unitTypes = new();
    private readonly HashSet<BuildingKind> _buildingKinds = new();
    private static readonly BuildingKind[] BuildingOrder = System.Enum.GetValues<BuildingKind>();
    private int _lastUnitCount, _activeBuildingCount;
    private int _selectedBuilding; // Single building of the active type, for production and range overlays.
    private ulong _confirmRemovalUntil;
    internal IReadOnlySet<int> SelectedBuildings => _selectedBuildings;
    internal UnitType? ActiveUnitType { get; private set; }
    internal BuildingKind? ActiveBuildingKind { get; private set; }

    private void UseUnitSelection()
    {
        _selectedBuildings.Clear();
        RefreshSelection(reset: true);
    }

    private void HandleSelection(InputEvent input)
    {
        if (input is not InputEventMouseButton button ||
            (button.Pressed ? button.ButtonIndex != MouseButton.Left || !button.DoubleClick
                            : Orders.DragButton != button.ButtonIndex))
        {
            Orders.Handle(input);
            return;
        }

        // A building under the press can still be the starting point of a drag.
        bool inspectingAlly = World.Buildings.TryGetValue(_selectedBuilding, out var selected) && selected.OwnerId != PlayerId;
        bool append = button.ShiftPressed && Orders.InspectedEnemy == null && !inspectingAlly;
        // Only double-click presses and matching releases reach this point.
        if (button.Pressed) Orders.PrimeHit(button.Position);
        if (!button.Pressed && Orders.BoxTo(button.Position) is Rect2 box)
            SelectBox(box, append);
        else if (button.ButtonIndex == MouseButton.Right)
            SetMode(CommandMode.Normal); // A click closes the menu without dispatching an order.
        else if (_mode == CommandMode.Normal && Orders.PressedUnit is { IsZombie: true })
        {
            Orders.Handle(button);
            if (Orders.InspectedEnemy != null)
            {
                _selectedBuildings.Clear();
                RefreshSelection(reset: true);
            }
        }
        else if (_mode == CommandMode.Normal && !button.Pressed && Orders.Selected.Count > 0 &&
            Orders.PressedUnit == null && _buildings.DoomAt(button.Position) is { } doom)
        {
            Orders.CancelDrag();
            Orders.MoveTo(doom.Center, button.ShiftPressed, UnitOrderKind.AttackMove);
        }
        else if (ClickedSite(button.Pressed ? button.Position : Orders.DragStart.Value) is { } site)
            SelectBuilding(site, button.Pressed && button.DoubleClick, append);
        else
        {
            Orders.Handle(button, allowAttack: _mode == CommandMode.Normal);
            if (!append || Orders.InspectedEnemy != null) _selectedBuildings.Clear();
            RefreshSelection(reset: true);
        }
    }

    private void SelectBuilding(Building clicked, bool doubleClick, bool append)
    {
        if (!append || clicked.OwnerId != PlayerId)
        {
            Orders.ClearSelection();
            _selectedBuildings.Clear();
        }
        else Orders.CancelDrag();
        _selectedBuildings.Add(clicked.Id);
        if (doubleClick && clicked.OwnerId == PlayerId)
        {
            var canvas = GetCanvasTransform();
            var viewport = GetViewportRect();
            foreach (var site in World.Buildings.Values)
                if (site.OwnerId == PlayerId && site.Definition.Kind == clicked.Definition.Kind &&
                    InSelection(site, canvas, viewport))
                    _selectedBuildings.Add(site.Id);
        }
        RefreshSelection(reset: true);
    }

    private bool InSelection(Building site, Transform2D canvas, Rect2 area)
    {
        var def = site.Definition;
        if (!def.IsGate) return area.HasPoint(canvas * _camera.Projection.ToWorld(site.Center));
        for (int i = 0; i < def.CellCount; i++)
        {
            var center = (Vector2)def.CellAt(site.Origin, i) + Vector2.One / 2;
            if (area.HasPoint(canvas * _camera.Projection.ToWorld(center))) return true;
        }
        return false;
    }

    private void SelectBox(Rect2 box, bool append)
    {
        Orders.CancelDrag();
        bool combat = Orders.SelectBox(box, append);
        if (!append) _selectedBuildings.Clear();
        var canvas = GetCanvasTransform();
        // Priority applies to this drag only. Shift keeps earlier selections.
        List<int> ordinary = null;
        foreach (var site in World.Buildings.Values)
        {
            if (site.OwnerId != PlayerId || !InSelection(site, canvas, box)) continue;
            var def = site.Definition;
            if (def.IsWall || def.IsGate || def.IsWatchtower || def.IsTrap ||
                def.Kind is BuildingKind.Tower or BuildingKind.LookoutTower or BuildingKind.RadarTower)
            {
                _selectedBuildings.Add(site.Id);
                combat = true;
            }
            else if (!combat) (ordinary ??= new()).Add(site.Id);
        }
        if (!combat && ordinary != null) _selectedBuildings.UnionWith(ordinary);
        RefreshSelection(reset: true);
    }

    private void RefreshSelection(bool reset = false, bool cycle = false)
    {
        // Unit types are fixed. Buildings can change type in place during an upgrade.
        if (reset || cycle || _lastUnitCount != Orders.Selected.Count)
        {
            _lastUnitCount = Orders.Selected.Count;
            _unitTypes.Clear();
            foreach (int id in Orders.Selected)
                if (World.Units.TryGetValue(id, out var unit)) _unitTypes.Add(unit.Definition.Type);
        }
        else if (_selectedBuildings.Count == 0) return;

        _buildingKinds.Clear();
        int previousCount = _selectedBuildings.Count;
        foreach (int id in _selectedBuildings)
        {
            if (World.Buildings.TryGetValue(id, out var site)) _buildingKinds.Add(site.Definition.Kind);
            else _selectedBuildings.Remove(id);
        }
        if (reset || previousCount != _selectedBuildings.Count)
        {
            _buildings.SetGroupSelection(_selectedBuildings.Count > 0 ? _selectedBuildings : null);
            _hud.QueueRedraw();
        }

        _selectionTypes.Clear();
        foreach (var type in MapHud.UnitRank)
            if (_unitTypes.Contains(type)) _selectionTypes.Add((type, null));
        foreach (var kind in BuildingOrder)
            if (_buildingKinds.Contains(kind)) _selectionTypes.Add((null, kind));
        int index = reset ? 0 : _selectionTypes.IndexOf((ActiveUnitType, ActiveBuildingKind));
        if (index < 0) index = 0;
        else if (cycle && _selectionTypes.Count > 1) index = (index + 1) % _selectionTypes.Count;
        var active = _selectionTypes.Count > 0 ? _selectionTypes[index] : default;
        if (reset || ActiveBuildingKind != active.Building) _confirmRemovalUntil = 0;
        (ActiveUnitType, ActiveBuildingKind) = active;
        _hud.UpdateSelectionType(ActiveUnitType, ActiveBuildingKind, index, _selectionTypes.Count);
        RefreshBuildingCommands();
    }

    private void RefreshBuildingCommands()
    {
        int previousRemovable = _removableBuildings.Count;
        int previousCount = _activeBuildingCount;
        _activeBuildingCount = 0;
        _removableBuildings.Clear();
        _upgradeBuildings.Clear();
        _rallyBuildings.Clear();
        int lastId = 0;
        if (ActiveBuildingKind is BuildingKind kind)
        {
            bool upgrade = World.EconomyEnabled && EconomyRules.UpgradeTarget(kind).HasValue;
            foreach (int id in _selectedBuildings)
            {
                var site = World.Buildings[id];
                if (site.Definition.Kind != kind) continue;
                lastId = id;
                _activeBuildingCount++;
                if (upgrade) _upgradeBuildings.Add(id);
                if (site.Definition.SupportsRally && site.OwnerId == PlayerId && site.Complete && !site.Infected)
                    _rallyBuildings.Add(site);
                var action = site.Complete ? BuildAction.Demolish : BuildAction.Cancel;
                if (World.CheckManagement(PlayerId, site, action) == CommandResult.Success)
                    _removableBuildings.Add(id);
            }
        }
        if (previousCount != _activeBuildingCount || previousRemovable != _removableBuildings.Count)
            _confirmRemovalUntil = 0;
        _selectedBuilding = _activeBuildingCount == 1 ? lastId : 0;
        _hud.UpdateEconomy(World, PlayerId, _selectedBuilding);
        _hud.UpdateBuildingSelection(_activeBuildingCount, _removableBuildings.Count, _confirmRemovalUntil != 0);
        BuildingKind? source = _activeBuildingCount > 1 ? ActiveBuildingKind : null;
        Price total = default;
        CommandResult reason = CommandResult.Invalid;
        if (source.HasValue && _upgradeBuildings.Count > 0)
        {
            _upgradeBuildings.Sort();
            reason = World.FilterAffordableUpgrades(PlayerId, source.Value, _upgradeBuildings, out total);
        }
        else _upgradeBuildings.Clear();
        _hud.UpdateBuildingUpgrades(source, _upgradeBuildings.Count, total, reason);
    }

    private void SetRallyPoint(Vector2 screen)
    {
        Orders.CancelDrag();
        var point = GetCanvasTransform().AffineInverse() * screen;
        if (_rallyBuildings.Count == 0 || _camera.Projection.Pick(point) is not Vector2I cell) return;
        Vector2? target = _rallyBuildings.Contains(BuildingUnder(cell)) ? null : _camera.Projection.ToLogical(point);
        _rallyBuildings.Sort(static (a, b) => a.Id.CompareTo(b.Id));
        foreach (var site in _rallyBuildings) Orders.Rally(site.Id, target);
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
        if (Orders.Selected.Count > 0) UseUnitSelection();
    }

    private void UpgradeSelectedBuildings()
    {
        RefreshSelection();
        if (_upgradeBuildings.Count == 0) return;
        foreach (int id in _upgradeBuildings) Orders.Produce(id, ProductionAction.Upgrade);
        _selectedBuildings.ExceptWith(_upgradeBuildings);
        RefreshSelection(reset: true);
    }

    private void RemoveSelectedBuildings()
    {
        RefreshSelection();
        if (_removableBuildings.Count == 0) return;
        ulong now = Time.GetTicksMsec();
        if (_activeBuildingCount > 1 && now >= _confirmRemovalUntil)
        {
            _confirmRemovalUntil = now + 4000;
            _hud.UpdateBuildingSelection(_activeBuildingCount, _removableBuildings.Count, true);
            return;
        }
        // Refunds and power changes must follow a stable order, including on a LAN guest.
        _removableBuildings.Sort();
        foreach (int id in _removableBuildings)
            Orders.Manage(World.Buildings[id].Complete ? BuildAction.Demolish : BuildAction.Cancel, id);
        _selectedBuildings.ExceptWith(_removableBuildings);
        RefreshSelection(reset: true);
    }
}
