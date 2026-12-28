using Godot;

public partial class MapCamera : Camera2D
{
    internal float MinZoom { get; set; } = 0.45f;
    private const float MaxZoom = 2.5f;
    private const float PanSpeed = 600f;
    private const float EdgeWidth = 16f;

    public MapProjection Projection { get; private set; } = new(true);
    public Vector2? Pointer { get; private set; }

    private bool _dragging;
    internal System.Func<Vector2, bool> OverDeveloperPanel { get; set; }

    public override void _Ready()
    {
        Zoom = Vector2.One;
        GlobalPosition = Projection.ToWorld(Vector2.One * (TestMap.Size / 2f));
        GetWindow().MouseExited += ResetPointer;
        GetWindow().FocusExited += ResetPointer;
        GetViewport().SizeChanged += OnResize;
        ConstrainPosition();
    }

    public override void _ExitTree()
    {
        GetWindow().MouseExited -= ResetPointer;
        GetWindow().FocusExited -= ResetPointer;
        GetViewport().SizeChanged -= OnResize;
    }

    public override void _Input(InputEvent input)
    {
        if (!GetWindow().HasFocus())
            return;

        if (input is InputEventMouse over && !_dragging && OverDeveloperPanel?.Invoke(over.Position) == true)
        {
            Pointer = null;
            return;
        }

        if (input is InputEventMouse mouse)
            Pointer = GetViewportRect().HasPoint(mouse.Position) ? mouse.Position : null;

        if (input is InputEventMouseMotion motion)
        {
            if (_dragging)
                PanBy(-motion.Relative);
        }
        else if (input is InputEventMouseButton button)
        {
            if (button.ButtonIndex == MouseButton.Middle)
                _dragging = button.Pressed;
            else if (button.Pressed && button.ButtonIndex == MouseButton.WheelUp)
                ZoomAt(button.Position, 1.15f);
            else if (button.Pressed && button.ButtonIndex == MouseButton.WheelDown)
                ZoomAt(button.Position, 1f / 1.15f);
        }
        else if (input is InputEventMagnifyGesture magnify)
        {
            ZoomAt(magnify.Position, magnify.Factor);
        }
    }

    public override void _Process(double delta)
    {
        if (!GetWindow().HasFocus())
            return;

        Vector2 direction = Vector2.Zero;
        if (Input.IsActionPressed("camera_left")) direction.X--;
        if (Input.IsActionPressed("camera_right")) direction.X++;
        if (Input.IsActionPressed("camera_up")) direction.Y--;
        if (Input.IsActionPressed("camera_down")) direction.Y++;

        if (Pointer is Vector2 mouse && !_dragging)
        {
            Vector2 size = GetViewportRect().Size;
            if (mouse.X < EdgeWidth) direction.X--;
            if (mouse.X > size.X - EdgeWidth) direction.X++;
            if (mouse.Y < EdgeWidth) direction.Y--;
            if (mouse.Y > size.Y - EdgeWidth) direction.Y++;
        }

        if (direction != Vector2.Zero)
            PanBy(direction.Normalized() * PanSpeed * (float)delta);
    }

    public void ToggleProjection()
    {
        Vector2 logicalCenter = Projection.ToLogical(GlobalPosition);
        Projection = new MapProjection(!Projection.Isometric);
        GlobalPosition = Projection.ToWorld(logicalCenter);
        ConstrainPosition();
    }

    public void PanBy(Vector2 screenDelta)
    {
        GlobalPosition += screenDelta / Zoom;
        ConstrainPosition();
    }

    public void CenterOn(Vector2 worldPosition)
    {
        GlobalPosition = worldPosition;
        ConstrainPosition();
    }

    public void ZoomAt(Vector2 screenPoint, float factor)
    {
        if (factor <= 0)
            return;

        float oldZoom = Zoom.X;
        float newZoom = Mathf.Clamp(oldZoom * factor, MinZoom, MaxZoom);
        Vector2 offset = screenPoint - GetViewportRect().Size / 2;
        GlobalPosition += offset / oldZoom - offset / newZoom;
        Zoom = Vector2.One * newZoom;
        ConstrainPosition();
    }

    private void ConstrainPosition()
    {
        // Leave enough room to point at corner cells without going under the HUD.
        Vector2 halfView = (GetViewportRect().Size / 2 - new Vector2(42, 138)).Max(Vector2.Zero) / Zoom;
        if (Projection.Isometric)
        {
            Vector2 logical = Projection.ToLogical(GlobalPosition);
            Vector2 reach = Projection.ToLogical(new Vector2(halfView.X, 0)).Abs()
                .Min(Projection.ToLogical(new Vector2(0, halfView.Y)));
            reach = reach.Min(Vector2.One * (TestMap.Size / 2f));
            logical = logical.Clamp(reach, Vector2.One * TestMap.Size - reach);
            GlobalPosition = Projection.ToWorld(logical);
        }
        else
        {
            float extent = Projection.ToWorld(Vector2.Right * TestMap.Size).X;
            GlobalPosition = new Vector2(
                ClampCenter(GlobalPosition.X, halfView.X, extent),
                ClampCenter(GlobalPosition.Y, halfView.Y, extent));
        }
        ForceUpdateScroll();
    }

    private static float ClampCenter(float center, float halfView, float extent)
    {
        return halfView * 2 >= extent
            ? extent / 2
            : Mathf.Clamp(center, halfView, extent - halfView);
    }

    private void OnResize()
    {
        ResetPointer();
        ConstrainPosition();
    }

    internal void ResetPointer()
    {
        Pointer = null;
        _dragging = false;
    }
}
