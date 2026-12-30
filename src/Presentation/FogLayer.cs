using Godot;

// One texel per map cell. The camera transforms this quad together with the battlefield.
public partial class FogLayer : Polygon2D
{
    private FogOfWar _fog;
    private MapCamera _camera;
    private Image _mask;
    private ImageTexture _texture;
    private int _version;
    private bool _isometric;

    internal void Setup(FogOfWar fog, MapCamera camera)
    {
        _fog = fog;
        _camera = camera;
        int size = camera.Projection.Extent;
        _mask = Image.CreateFromData(size, size, false, Image.Format.R8, fog.Pixels);
        _version = fog.Version;
        Texture = _texture = ImageTexture.CreateFromImage(_mask);
        Material = new ShaderMaterial { Shader = GD.Load<Shader>("res://assets/terrain/fog.gdshader") };
        Project();
    }

    private void Project()
    {
        var projection = _camera.Projection;
        _isometric = projection.Isometric;
        // Extend into the corners outside the isometric diamond even at minimum zoom.
        float lo = -1024, hi = projection.Extent + 1024;
        Vector2[] cells = [new(lo, lo), new(hi, lo), new(hi, hi), new(lo, hi)];
        Polygon = System.Array.ConvertAll(cells, projection.ToWorld);
        UV = cells;
    }

    public override void _Process(double delta)
    {
        if (_isometric != _camera.Projection.Isometric) Project();
        if (_version == _fog.Version) return;
        _version = _fog.Version;
        int size = _camera.Projection.Extent;
        _mask.SetData(size, size, false, Image.Format.R8, _fog.Pixels);
        _texture.Update(_mask);
    }

    public override void _ExitTree() => _mask.Dispose();
}
