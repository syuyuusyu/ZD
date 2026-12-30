using Godot;

public partial class MapHud
{
    // Cell order in cursors.svg. The OS tracks the pointer independently of the render loop.
    internal enum CursorIcon { Select, Building, Move, Attack, Place, Blocked }
    private ImageTexture[] _cursors;
    private CursorIcon? _cursor;

    internal CursorIcon CursorFor(bool overMap, bool selecting)
    {
        if (!overMap || selecting) return CursorIcon.Select;
        return _mode switch
        {
            CommandMode.ForceMove => CursorIcon.Move,
            CommandMode.AttackMove => CursorIcon.Attack,
            CommandMode.Patrol => CursorIcon.Move,
            CommandMode.Normal when HoveredDoom != null => CursorIcon.Attack,
            CommandMode.Build when _tool != null => _placement == CommandResult.Success ? CursorIcon.Place : CursorIcon.Blocked,
            CommandMode.Normal when _building != null => CursorIcon.Building,
            _ => CursorIcon.Select
        };
    }

    private void SetCursor(CursorIcon? icon)
    {
        if (_cursor == icon) return;
        _cursor = icon;
        if (!icon.HasValue)
        {
            Input.SetCustomMouseCursor(null);
            return;
        }

        if (_cursors == null)
        {
            using var atlas = GD.Load<Texture2D>("res://assets/hud/cursors.svg").GetImage();
            const int side = 40;
            _cursors = new ImageTexture[atlas.GetWidth() / side];
            for (int i = 0; i < _cursors.Length; i++)
            {
                using var cell = atlas.GetRegion(new Rect2I(i * side, 0, side, side));
                _cursors[i] = ImageTexture.CreateFromImage(cell);
            }
        }
        var hotspot = icon is CursorIcon.Move or CursorIcon.Attack ? new Vector2(20, 20) : new Vector2(2, 2);
        Input.SetCustomMouseCursor(_cursors[(int)icon.Value], Input.CursorShape.Arrow, hotspot);
    }

    public override void _ExitTree() => SetCursor(null);
}
