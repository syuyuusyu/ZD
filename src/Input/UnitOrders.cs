using Godot;
using System.Collections.Generic;
using System.Linq;

internal enum UnitReply { Select, Move, ForceMove, AttackMove, Stop, Hold }

// Local movement and construction orders share a per-player sequence.
public sealed class UnitOrders(UnitWorld world, MapCamera camera, int playerId, System.Action<IWorldCommand> send = null)
{
	private readonly HashSet<int> _selected = new();
	private readonly Dictionary<int, HashSet<int>> _groups = new();
	private Vector2? _start;
	private Vector2 _end;
	private Unit _pressedUnit;
	private Vector2? _pressedPosition;
	// A single-player save may already contain processed and still queued commands.
	private int _sequence = send == null && playerId == 1 ? world.DeveloperSequence : 0;
	private int _lastRecallGroup;
	private ulong _lastRecallTime;
	private int _inspectedEnemyId;
	private bool _paused;

	public IReadOnlySet<int> Selected => _selected;
	internal event System.Action<UnitType, UnitReply> Reply;

	// Use the group portrait's priority once per gesture, even for multi-packet orders.
	private void Acknowledge(UnitReply reply)
	{
		if (Reply == null) return;
		var types = MapHud.UnitRank;
		int best = types.Length;
		foreach (int id in _selected)
		{
			if (!world.Units.TryGetValue(id, out var unit) || !unit.CanControl(playerId)) continue;
			int rank = System.Array.IndexOf(types, unit.Definition.Type);
			if (rank >= 0 && rank < best) best = rank;
			if (best == 0) break;
		}
		if (best < types.Length) Reply(types[best], reply);
	}

	// Only owned units belong to Selected. Resolve the inspection again after LAN snapshots.
	internal Unit InspectedEnemy => _inspectedEnemyId != 0 &&
		world.Units.TryGetValue(_inspectedEnemyId, out var unit) && unit.IsZombie &&
		world.Fog?.IsVisible((Vector2I)unit.Position) != false ? unit : null;
	internal float DisplayFraction { get; set; } = 1;
	public int ActiveGroup { get; private set; }
	internal Vector2? DragStart => _start;
	internal MouseButton? DragButton { get; private set; }
	public Rect2? SelectionBox => BoxTo(_end);
	internal Rect2? BoxTo(Vector2 end) => _start is Vector2 origin && origin.DistanceSquaredTo(end) >= 25
		? new Rect2(origin, end - origin).Abs() : null;

	internal void BeginDrag(Vector2 position, MouseButton button)
	{
		_start = _end = position;
		DragButton = button;
	}

	public void CancelDrag()
	{
		_start = null;
		DragButton = null;
		_pressedUnit = null;
		_pressedPosition = null;
	}

	internal void SetPaused(bool paused)
	{
		if (send != null) return;
		_paused = paused;
		if (_paused) world.ResolvePausedConstruction();
		else world.EndConstructionPause();
	}

	private void Submit(IWorldCommand command)
	{
		if (send != null)
		{
			send(command);
			return;
		}
		world.Submit(command);
		if (_paused && UnitWorld.IsPausedConstruction(command))
			world.ResolvePausedConstruction();
	}

	public void ConfirmWave() => Submit(new ReadyCommand(playerId, ++_sequence, world.Wave));
	public void Produce(int building, ProductionAction action, Product product = default) =>
		Submit(new ProductionCommand(playerId, ++_sequence, building, action, product));

	public void Rally(int building, Vector2? target) =>
		Submit(new RallyCommand(playerId, ++_sequence, building, target));

	public void ClearSelection()
	{
		CancelDrag();
		_selected.Clear();
		_inspectedEnemyId = 0;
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

	internal IEnumerable<int> GroupMembers(int number) =>
		_groups.TryGetValue(number, out var group) ? group : System.Array.Empty<int>();

	internal void RestoreSelection(int[][] groups, int activeGroup)
	{
		// Restore without issuing selection replies or triggering double-tap centering.
		for (int i = 1; i <= 9; i++)
			if (groups[i].Length > 0) _groups[i] = new HashSet<int>(groups[i]);
		_selected.UnionWith(groups[0]);
		ActiveGroup = activeGroup;
	}

	internal void SelectMembers(IEnumerable<int> ids)
	{
		ClearSelection();
		foreach (int id in ids)
			if (world.Units.TryGetValue(id, out var unit) && unit.CanControl(playerId)) _selected.Add(id);
		Acknowledge(UnitReply.Select);
	}

	public void RecallGroup(int number)
	{
		if (!_groups.TryGetValue(number, out var group) || group.Count == 0) return;

		ulong now = Time.GetTicksMsec();
		bool center = _lastRecallGroup == number && now - _lastRecallTime <= 350;
		ClearSelection();
		_selected.UnionWith(group);
		ActiveGroup = number;
		_lastRecallGroup = number;
		_lastRecallTime = now;
		if (!center) Acknowledge(UnitReply.Select);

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

	public void RepairAll() => Submit(new BuildCommand(playerId, ++_sequence, BuildAction.RepairAll));

	public void Garrison(int towerId)
	{
		CancelDrag();
		foreach (var ids in _selected.Order().Chunk(100))
			Submit(new GarrisonCommand(playerId, ++_sequence, ids, towerId));
		Acknowledge(UnitReply.Move);
	}

	public void SelectGarrison(int towerId)
	{
		ClearSelection();
		foreach (var unit in world.Units.Values)
			if (unit.GarrisonId == towerId && unit.CanControl(playerId)) _selected.Add(unit.Id);
		Acknowledge(UnitReply.Select);
	}

	public void Stop()
	{
		foreach (var ids in _selected.Chunk(100))
			Submit(new StopCommand(playerId, ++_sequence, ids));
		Acknowledge(UnitReply.Stop);
	}

	public void Hold()
	{
		foreach (var ids in _selected.Chunk(100))
			Submit(new HoldCommand(playerId, ++_sequence, ids));
		Acknowledge(UnitReply.Hold);
	}

	public bool Move(Vector2 screen, bool append, UnitOrderKind kind)
	{
		if (_selected.Count == 0) return false;
		var point = camera.GetCanvasTransform().AffineInverse() * screen;
		if (!camera.Projection.Pick(point).HasValue) return false;
		var target = camera.Projection.ToLogical(point);
		MoveTo(target, append, kind);
		return true;
	}

	internal void MoveTo(Vector2 target, bool append, UnitOrderKind kind) => MoveTo(target, append, kind, 0);

	private void MoveTo(Vector2 target, bool append, UnitOrderKind kind, int targetUnitId)
	{
		// Training can grow an army beyond the 100 IDs allowed in one LAN command.
		foreach (var ids in _selected.Chunk(100))
			Submit(new MoveCommand(playerId, ++_sequence, ids, target, append, kind, targetUnitId));
		Acknowledge(kind switch
		{
			UnitOrderKind.ForceMove => UnitReply.ForceMove,
			UnitOrderKind.AttackMove or UnitOrderKind.AttackUnit => UnitReply.AttackMove,
			_ => UnitReply.Move
		});
	}

	internal Unit PressedUnit => _pressedUnit;
	internal void PrimeHit(Vector2 screen)
	{
		_pressedPosition = screen;
		_pressedUnit = FindAt(screen);
	}

	public void RemoveDestroyed()
	{
		if (InspectedEnemy == null) _inspectedEnemyId = 0;
		_selected.RemoveWhere(id => !world.Units.ContainsKey(id));
		foreach (var group in _groups.Values)
			group.RemoveWhere(id => !world.Units.ContainsKey(id));
		if (ActiveGroup != 0 && GroupCount(ActiveGroup) == 0) ActiveGroup = 0;
	}

	public void Handle(InputEvent input, bool allowAttack = true)
	{
		if (input is InputEventMouseMotion motion && _start.HasValue)
			_end = motion.Position;

		if (input is not InputEventMouseButton button) return;
		if (button.ButtonIndex == MouseButton.Left)
		{
			_end = button.Position;
			if (button.Pressed && _pressedPosition != button.Position)
				PrimeHit(button.Position);
			if (button.Pressed && button.DoubleClick && SelectMatching(button.ShiftPressed))
				CancelDrag();
			else if (button.Pressed)
				BeginDrag(_end, MouseButton.Left);
			else if (DragButton == MouseButton.Left)
			{
				if (SelectionBox is Rect2 box) SelectBox(box, button.ShiftPressed);
				else if (_pressedUnit is { IsZombie: true } hit)
				{
					// While the button is held a LAN update may move or remove the target.
					if (world.Units.TryGetValue(hit.Id, out var enemy) && world.Fog?.IsVisible((Vector2I)enemy.Position) != false)
					{
						if (allowAttack && _selected.Count > 0) MoveTo(enemy.Position, button.ShiftPressed, UnitOrderKind.AttackUnit, enemy.Id);
						else Inspect(enemy);
					}
				}
				else SelectAt(button.ShiftPressed);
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
		var projection = camera.Projection;
		float zoom = camera.Zoom.X;
		Unit nearest = null;
		float best = float.PositiveInfinity;
		foreach (var unit in world.Units.Values)
		{
			if (!unit.IsZombie && !unit.CanControl(playerId)) continue;
			if (unit.IsZombie && world.Fog?.IsVisible((Vector2I)unit.Position) == false) continue;
			var feet = UnitView.DisplayFeet(world, unit, projection, DisplayFraction);
			float scale = unit.IsZombie ? UnitArt.Scale(unit.Definition.Type) : 1;
			float lift = unit.State == ZombieState.Vaulting ? UnitView.VaultLift(unit, world.Tick, DisplayFraction) : 0;
			var center = canvas * (feet + Vector2.Up * (lift + (unit.IsZombie ? 12 * scale : 8)));
			float radius = Mathf.Max(6, (unit.IsZombie ? 14 * scale : 11) * zoom);
			float distance = center.DistanceSquaredTo(screen);
			if (distance <= radius * radius && distance <= best)
			{
				nearest = unit;
				best = distance;
			}
		}
		return nearest;
	}

	private void Inspect(Unit enemy)
	{
		ClearSelection();
		_inspectedEnemyId = enemy.Id;
	}

	private bool SelectMatching(bool append)
	{
		var clicked = _pressedUnit;
		if (clicked == null) return false;
		if (clicked.IsZombie)
		{
			if (_selected.Count == 0) Inspect(clicked);
			return _selected.Count == 0;
		}

		BeginSelection(append);
		var canvas = camera.GetCanvasTransform();
		var viewport = camera.GetViewportRect();
		foreach (var unit in world.Units.Values)
		{
			if (!unit.CanControl(playerId) || unit.Definition != clicked.Definition) continue;
			var center = canvas * (UnitView.DisplayFeet(world, unit, camera.Projection, DisplayFraction) + Vector2.Up * 8);
			if (viewport.HasPoint(center)) _selected.Add(unit.Id);
		}
		Acknowledge(UnitReply.Select);
		return true;
	}

	private void BeginSelection(bool append)
	{
		_inspectedEnemyId = 0;
		ActiveGroup = 0;
		_lastRecallGroup = 0;
		if (!append) _selected.Clear();
	}

	private void SelectAt(bool append)
	{
		BeginSelection(append);
		var nearest = _pressedUnit;
		if (nearest == null || !world.Units.ContainsKey(nearest.Id)) return;
		_selected.Add(nearest.Id);
		Acknowledge(UnitReply.Select);
	}

	internal bool SelectBox(Rect2 box, bool append)
	{
		BeginSelection(append);
		bool hit = false;
		var canvas = camera.GetCanvasTransform();
		foreach (var unit in world.Units.Values)
		{
			if (!unit.CanControl(playerId)) continue;
			var center = canvas * (UnitView.DisplayFeet(world, unit, camera.Projection, DisplayFraction) + Vector2.Up * 8);
			if (!box.HasPoint(center)) continue;
			hit = true;
			_selected.Add(unit.Id);
		}
		if (hit) Acknowledge(UnitReply.Select);
		return hit;
	}
}
