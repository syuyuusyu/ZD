using Godot;
using System;

public partial class MapHud
{
    private TestMap _overviewMap;
    private int _miniVersion = -1, _miniTick, _miniFogVersion;
    private ImageTexture _miniTexture;
    private byte[] _land, _miniPixels;
    private Image _overview;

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
        if (changed || _miniTexture == null || _economyWorld.Tick / 5 != _miniTick ||
            fog != null && _miniFogVersion != fog.Version)
        {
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
