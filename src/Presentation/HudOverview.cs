using Godot;
using System;

public partial class MapHud
{
    private TestMap _overviewMap;
    private int _miniVersion = -1, _miniTick, _miniFogVersion;
    private ImageTexture _miniTexture;
    private byte[] _land, _miniPixels;
    private Image _overview;
    private readonly HordeMarkers _horde = new();
    private (DefensePhase Phase, int Wave, bool Warning) _miniWave;

    private void BindOverview(TestMap map)
    {
        _overviewMap = map;
        _miniVersion = -1;
        int size = map.Extent;
        if (_land?.Length == size * size * 4) return;
        _land = new byte[size * size * 4];
        _miniPixels = new byte[_land.Length];
        _overview?.Dispose();
        _overview = Image.CreateEmpty(size, size, false, Image.Format.Rgba8);
        _miniTexture = null;
    }

    private static Rect2 OverviewRect(float y) => new(23, y + 17, 236, 188);

    internal bool NavigateMap(Vector2 screen)
    {
        var p = ToDeck(screen);
        var rect = OverviewRect(DeckTop);
        if (_camera == null || !rect.HasPoint(p)) return false;
        _camera.CenterOn(_camera.Projection.ToWorld((p - rect.Position) / rect.Size * _overviewMap.Extent));
        return true;
    }

    private void Pixel(byte[] pixels, Vector2I cell, uint rgba)
    {
        int offset = (cell.Y * _overviewMap.Extent + cell.X) * 4;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(pixels.AsSpan(offset, 4), rgba);
    }

    private void DrawOverview(float y)
    {
        // Cache the terrain between edits. One small texture update every five ticks for moving units.
        bool changed = _overviewMap.TerrainVersion != _miniVersion;
        if (changed)
        {
            _miniVersion = _overviewMap.TerrainVersion;
            for (int j = 0; j < _overviewMap.Extent; j++)
            for (int i = 0; i < _overviewMap.Extent; i++)
            {
                var cell = new Vector2I(i, j);
                Pixel(_land, cell, !_overviewMap.BuildArea.HasPoint(cell) ? 0x473e35ff : _overviewMap[cell] switch
                {
                    Terrain.Forest => 0x244236ff, Terrain.Water => 0x266683ff,
                    Terrain.Bridge => 0xb18d62ff, Terrain.Rock => 0x364449ff,
                    Terrain.Iron or Terrain.Stone => 0x899492ff, Terrain.Gold => 0xffd572ff,
                    Terrain.Oil => 0x363144ff, Terrain.Dirt => 0x806f51ff,
                    _ => 0x526953ff
                });
            }
        }
        var fog = _economyWorld.Fog;
        var wave = (_phase, _wave, _waveWarning);
        if (changed || _miniTexture == null || _economyWorld.Tick / 5 != _miniTick ||
            _miniWave != wave || fog != null && _miniFogVersion != fog.Version)
        {
            _miniWave = wave;
            _horde.Reset(_overviewMap.Extent, _waveDirection, _phase, _waveWarning);
            _miniTick = _economyWorld.Tick / 5;
            _land.CopyTo(_miniPixels, 0);
            if (fog != null)
            {
                _miniFogVersion = fog.Version;
                for (int i = 0; i < fog.Pixels.Length; i++)
                {
                    int light = fog.Pixels[i];
                    if (light == 255) continue;
                    for (int c = i * 4; c < i * 4 + 3; c++)
                        _miniPixels[c] = light == 0 ? (byte)0 : (byte)(_miniPixels[c] / 2);
                }
            }
            foreach (var site in _economyWorld.DoomBuildings)
            {
                if (fog?.IsVisible(site) == false) continue;
                for (int row = 0; row < site.Size; row++)
                for (int col = 0; col < site.Size; col++)
                    Pixel(_miniPixels, site.Origin + new Vector2I(col, row), site.Remaining > 0 ? 0xff3054ff : 0x74404aff);
            }
            foreach (var b in _economyWorld.Buildings.Values)
            {
                var color = b.Infected ? Warning : b.Definition.Kind == BuildingKind.Headquarters ? MatchGold : MatchMint;
                for (int i = 0; i < b.Definition.CellCount; i++)
                    Pixel(_miniPixels, b.Definition.CellAt(b.Origin, i), color.ToRgba32());
            }
            // Write the horde to one pixel buffer instead of making a native draw call per unit.
            foreach (var unit in _economyWorld.Units.Values)
            {
                // Only the coarse group signal crosses fog. Individual pixels still require sight.
                if (_phase == DefensePhase.Fighting) _horde.Track(unit);
                if (unit.IsZombie && fog?.IsVisible((Vector2I)unit.Position) == false) continue;
                Pixel(_miniPixels, (Vector2I)unit.Position, unit.IsZombie ? 0xff9066ff : 0x7ad5ffff);
            }
            _overview.SetData(_overviewMap.Extent, _overviewMap.Extent, false, Image.Format.Rgba8, _miniPixels);
            if (_miniTexture == null) _miniTexture = ImageTexture.CreateFromImage(_overview);
            else _miniTexture.Update(_overview);
        }
        var rect = OverviewRect(y);
        Panel(rect.Grow(7));
        DrawTextureRect(_miniTexture, rect, false);
        // The full scouting radius rarely fits on the main screen.
        if (_tool != null && _cell is Vector2I origin)
            DrawSightRange(rect, (Vector2)origin + Vector2.One * 0.5f, _tool.Kind);
        else if (_economyBuilding is { } selected && UnitWorld.Operating(selected))
            DrawSightRange(rect, selected.Center, selected.Definition.Kind);
        var inverse = _canvas.AffineInverse();
        var view = GetViewportRect().Size;
        Vector2 Project(float x, float top)
        {
            var cell = _camera.Projection.ToLogical(inverse * new Vector2(x, top)) / _overviewMap.Extent;
            return rect.Position + cell.Clamp(Vector2.Zero, Vector2.One) * rect.Size;
        }
        float bottom = y * ScaleFor(view);
        Vector2 a = Project(0, 0);
        DrawPolyline([a, Project(view.X, 0), Project(view.X, bottom), Project(0, bottom), a], _white, 1.6f, true);
        foreach (var position in _horde.Positions())
        {
            // Keep the whole badge visible when the horde is still at the map edge.
            var inset = Vector2.One * 11;
            var point = (rect.Position + position / _overviewMap.Extent * rect.Size)
                .Clamp(rect.Position + inset, rect.End - inset);
            DrawCircle(point, 11, new Color("280f15"), antialiased: true);
            DrawCircle(point, 10, _waveWarning ? MatchGold : Warning, false, 2, true);
            HudIcon(new Rect2(point - Vector2.One * 8, Vector2.One * 16), "enemy");
        }
    }

    private void DrawSightRange(Rect2 rect, Vector2 center, BuildingKind kind)
    {
        int radius = EconomyRules.VisionRange(kind);
        if (radius == 0) return;
        var scale = rect.Size / _overviewMap.Extent;
        for (int i = 0; i < 64; i++)
        {
            var point = rect.Position + (center + Vector2.FromAngle(Mathf.Tau * i / 64) * radius) * scale;
            if (rect.HasPoint(point)) DrawCircle(point, 1.2f, MatchMint);
        }
    }
}

// Use the densest occupied region, so a split horde doesn't point at empty ground between packs.
internal sealed class HordeMarkers
{
    private const int Side = 20;
    private readonly int[] _density = new int[Side * Side];
    private readonly int[] _peak = new int[4];
    private readonly Vector2[] _positions = new Vector2[4];
    private float _cellSize;
    private int _direction, _warnings;
    private bool _fighting;

    internal void Reset(int extent, int direction, DefensePhase phase, bool warning)
    {
        _direction = direction;
        _cellSize = (float)extent / Side;
        _fighting = phase == DefensePhase.Fighting;
        _warnings = 0;
        if (_fighting)
        {
            Array.Clear(_density);
            Array.Fill(_peak, -1);
        }
        if (phase != DefensePhase.Preparing || !warning) return;

        ReadOnlySpan<Vector2> edges = [Vector2.Up, Vector2.Right, Vector2.Down, Vector2.Left];
        for (int i = 0; i < edges.Length; i++)
            if (direction == i || direction == 5 || direction == 4 && i % 2 == 0 ||
                direction == 6 && i % 2 == 1)
                _positions[_warnings++] = Vector2.One * (extent / 2f) + edges[i] * (extent - _cellSize) / 2;
    }

    internal void Track(Unit unit)
    {
        if (!_fighting || !unit.Assailant || !unit.IsZombie || unit.Health <= 0) return;
        var cell = (Vector2I)(unit.Position / _cellSize);
        int index = cell.Y * Side + cell.X;
        if (++_density[index] < 2) return;

        // Two-front and four-front attacks can have a separate peak on each side of the base.
        int sector = 0;
        if (_direction >= 4)
        {
            int x = 2 * cell.X + 1 - Side, y = 2 * cell.Y + 1 - Side;
            bool eastWest = _direction == 6 || _direction == 5 && Math.Abs(x) > Math.Abs(y);
            sector = eastWest ? (x > 0 ? 1 : 3) : (y > 0 ? 2 : 0);
        }
        ref int best = ref _peak[sector];
        if (best < 0 || _density[index] > _density[best]) best = index;
    }

    internal ReadOnlySpan<Vector2> Positions()
    {
        if (!_fighting) return _positions.AsSpan(0, _warnings);
        int count = 0;
        foreach (int index in _peak)
            if (index >= 0)
                _positions[count++] = new Vector2(index % Side + 0.5f, index / Side + 0.5f) * _cellSize;
        return _positions.AsSpan(0, count);
    }
}
