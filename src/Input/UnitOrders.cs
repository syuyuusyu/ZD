using Godot;
using System.Collections.Generic;
using System.Linq;

// Local movement and construction orders share a per-player sequence.
public sealed class UnitOrders(UnitWorld world, MapCamera camera, int playerId, System.Action<IWorldCommand> send = null)
{
    private readonly HashSet<int> _selected = new();
    private readonly Dictionary<int, HashSet<int>> _groups = new();
    private Vector2? _start;
    private Vector2 _end;
    private int _sequence = world.DeveloperEnabled ? world.DeveloperSequence : 0;
    private int _lastRecallGroup;
    private ulong _lastRecallTime;

    public IReadOnlySet<int> Selected => _selected;
    public int ActiveGroup { get; private set; }
    public Rect2? SelectionBox => _start is Vector2 origin && origin.DistanceSquaredTo(_end) >= 25
        ? new Rect2(origin, _end - origin).Abs() : null;

    public void CancelDrag() => _start = null;

    private void Submit(IWorldCommand command)
    {
        if (send == null) world.Submit(command);
        else send(command);
    }

    public void ConfirmWave() => Submit(new ReadyCommand(playerId, ++_sequence, world.Wave));
    public void Produce(int building, ProductionAction action, Product product = default) =>
        Submit(new ProductionCommand(playerId, ++_sequence, building, action, product));

    public void ClearSelection()
    {
        CancelDrag();
        _selected.Clear();
        ActiveGroup = 0;
        _lastRecallGroup = 0;
    }

    public void StoreGroup(int number)
    {
        if (number < 1 || number > 9 || _selected.Count == 0) return;
        _groups[number] = new HashSet<int>(_selected);
        ActiveGroup = number;
        _lastRecallGroup = 0;
    }

    public int GroupCount(int number) => _groups.TryGetValue(number, out var group) ? group.Count : 0;

    public void RecallGroup(int number)
    {
        if (!_groups.TryGetValue(number, out var group) || group.Count == 0) return;

        ulong now = Time.GetTicksMsec();
        bool center = _lastRecallGroup == number && now - _lastRecallTime <= 350;
        CancelDrag();
        _selected.Clear();
        _selected.UnionWith(group);
        ActiveGroup = number;
        _lastRecallGroup = number;
        _lastRecallTime = now;

        if (center)
        {
            Vector2 sum = Vector2.Zero;
            int count = 0;
            foreach (int id in _selected)
            {
                if (!world.Units.TryGetValue(id, out var unit) || !unit.CanControl(playerId)) continue;
                sum += unit.Position;
                count++;
            }
            if (count > 0) camera.CenterOn(camera.Projection.ToWorld(sum / count));
        }
    }

    public void Place(BuildingKind kind, Vector2I origin, GateDirection direction = default) =>
        Submit(new BuildCommand(playerId, ++_sequence, BuildAction.Place, kind, origin, Direction: direction));

    public void Manage(BuildAction action, int id) =>
        Submit(new BuildCommand(playerId, ++_sequence, action, BuildingId: id));

    public void Garrison(int towerId)
    {
        CancelDrag();
        foreach (var ids in _selected.Order().Chunk(100))
            Submit(new GarrisonCommand(playerId, ++_sequence, ids, towerId));
    }

    public void SelectGarrison(int towerId)
    {
        ClearSelection();
        foreach (var unit in world.Units.Values)
            if (unit.GarrisonId == towerId && unit.CanControl(playerId)) _selected.Add(unit.Id);
    }

    public void Stop()
    {
        foreach (var ids in _selected.Chunk(100))
            Submit(new StopCommand(playerId, ++_sequence, ids));
    }

    public void Hold()
    {
        foreach (var ids in _selected.Chunk(100))
            Submit(new HoldCommand(playerId, ++_sequence, ids));
    }

    public bool Move(Vector2 screen, bool append, UnitOrderKind kind)
    {
        if (_selected.Count == 0) return false;
        var point = camera.GetCanvasTransform().AffineInverse() * screen;
        if (!camera.Projection.Pick(point).HasValue) return false;
        var target = camera.Projection.ToLogical(point);
        // Training can grow an army beyond the 100 IDs allowed in one LAN command.
        foreach (var ids in _selected.Chunk(100))
            Submit(new MoveCommand(playerId, ++_sequence, ids, target, append, kind));
        return true;
    }

    public void RemoveDestroyed()
    {
        _selected.RemoveWhere(id => !world.Units.ContainsKey(id));
        foreach (var group in _groups.Values)
            group.RemoveWhere(id => !world.Units.ContainsKey(id));
        if (ActiveGroup != 0 && GroupCount(ActiveGroup) == 0) ActiveGroup = 0;
    }

    public void Handle(InputEvent input)
    {
        if (input is InputEventMouseMotion motion && _start.HasValue)
            _end = motion.Position;

        if (input is not InputEventMouseButton button) return;
        if (button.ButtonIndex == MouseButton.Left)
        {
            _end = button.Position;
            if (button.Pressed && button.DoubleClick && SelectMatching(button.ShiftPressed))
                CancelDrag();
            else if (button.Pressed)
                _start = _end;
            else if (_start.HasValue)
            {
                Select(button.ShiftPressed);
                CancelDrag();
            }
        }
        else if (button.ButtonIndex == MouseButton.Right && button.Pressed)
        {
            CancelDrag();
            Move(button.Position, button.ShiftPressed, UnitOrderKind.Move);
        }
    }

    private Unit FindAt(Vector2 screen)
    {
        var canvas = camera.GetCanvasTransform();
        Unit nearest = null;
        float radius = Mathf.Max(6, 11 * camera.Zoom.X);
        foreach (var unit in world.Units.Values)
        {
            if (!unit.CanControl(playerId)) continue;
            var center = canvas * (UnitView.DisplayFeet(world, unit, camera.Projection) + Vector2.Up * 8);
            float distance = center.DistanceTo(screen);
            if (distance <= radius)
            {
                nearest = unit;
                radius = distance;
            }
        }
        return nearest;
    }

    private bool SelectMatching(bool append)
    {
        var clicked = FindAt(_end);
        if (clicked == null) return false;

        if (!append) _selected.Clear();
        ActiveGroup = 0;
        _lastRecallGroup = 0;
        var canvas = camera.GetCanvasTransform();
        var viewport = camera.GetViewportRect();
        foreach (var unit in world.Units.Values)
        {
            if (!unit.CanControl(playerId) || unit.Definition != clicked.Definition) continue;
            var center = canvas * (UnitView.DisplayFeet(world, unit, camera.Projection) + Vector2.Up * 8);
            if (viewport.HasPoint(center)) _selected.Add(unit.Id);
        }
        return true;
    }

    private void Select(bool append)
    {
        ActiveGroup = 0;
        _lastRecallGroup = 0;
        if (!append) _selected.Clear();
        var box = SelectionBox;
        if (!box.HasValue)
        {
            var nearest = FindAt(_end);
            if (nearest != null) _selected.Add(nearest.Id);
            return;
        }

        var canvas = camera.GetCanvasTransform();
        foreach (var unit in world.Units.Values)
        {
            if (!unit.CanControl(playerId)) continue;
            var center = canvas * (UnitView.DisplayFeet(world, unit, camera.Projection) + Vector2.Up * 8);
            if (box.Value.HasPoint(center)) _selected.Add(unit.Id);
        }
    }
}
