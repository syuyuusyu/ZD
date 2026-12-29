using Godot;
using System;
using System.Linq;

public partial class WastelandTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override void _Ready()
    {
        try
        {
            int min = int.MaxValue, max = 0;
            int[] seeds = [731, 18, 947, int.MinValue, int.MaxValue, 0, 1, 2, 3, 4];
            foreach (int seed in seeds)
            {
                var plain = RandomMapGenerator.Generate(seed, extraRuins: 0);
                var rich = RandomMapGenerator.Generate(seed, extraRuins: 6);
                var repeat = RandomMapGenerator.Generate(seed, extraRuins: 6);
                int before = 0, after = 0, ruins = 0;
                for (int x = 0; x < TestMap.Size; x++)
                for (int y = 0; y < TestMap.Size; y++)
                {
                    if (plain[x, y] == Terrain.Rock) before++;
                    if (rich[x, y] == Terrain.Rock) after++;
                    if (rich.Sites.IsBlocked(x, y)) ruins++;
                    Check(rich[x, y] == repeat[x, y] &&
                        rich.Sites.IsBlocked(x, y) == repeat.Sites.IsBlocked(x, y),
                        $"Seed {seed} not reproducible at {x},{y}");
                    if (rich.Sites.IsBlocked(x, y))
                        Check(rich[x, y] == Terrain.Rock, $"Missing obstacle at {x},{y} seed {seed}");
                    if (plain[x, y] != rich[x, y])
                        Check((plain[x, y] is Terrain.Dirt or Terrain.Rock) &&
                            (rich[x, y] is Terrain.Dirt or Terrain.Rock),
                            $"Moved water, forest or resource at {x},{y} seed {seed}");
                }
                Check(ruins == rich.Sites.BlockedCount && ruins > plain.Sites.BlockedCount && before == after,
                    $"Seed {seed} must exchange a rock cell for each new ruin cell");
                Check(after == rich.ObstacleCount && after * 100 <= TestMap.Size * TestMap.Size * 30,
                    $"Seed {seed} exceeded obstacle limit");
                min = Math.Min(min, after);
                max = Math.Max(max, after);
                if (seed == 731)
                {
                    Check(after == 3281 && plain.Sites.BlockedCount == 67 && ruins == 201,
                        "Seed 731 must retain its original terrain budget and occupied area");
                    GD.Print($"ZD_RUIN_TRADE seed={seed} rock={before-plain.Sites.BlockedCount}->{after-ruins} ruin={plain.Sites.BlockedCount}->{ruins}");
                }
            }
            CheckThemeSeparation();
            CheckPreviewSwitch();
            CheckTrial(false);
            CheckTrial(true);
            GD.Print($"ZD_WASTELAND_OK seeds={seeds.Length} blocked={min}..{max} limit={RandomMapGenerator.ObstacleLimit} trials=2");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr($"ZD_WASTELAND_FAILED {error}");
            GetTree().Quit(1);
        }
    }

    private sealed class GridTheme : MapTheme
    {
        internal MapLayout Layout { get; private set; }
        internal override string Title => "Grid";
        internal override string ViewLabels => "";

        internal override TerrainLayer Build(MapLayout layout, MapProjection projection)
        {
            Layout = layout;
            var shader = new Shader { Code = """
                shader_type canvas_item;
                #include "res://assets/terrain/map_grid.gdshaderinc"
                void fragment() { COLOR = vec4(map_grid(vec3(0.5), world), 1.0); }
                """ };
            return TerrainLayer.Create(layout, projection, "Grid", new ShaderMaterial { Shader = shader });
        }
    }

    private void CheckPreviewSwitch()
    {
        var preview = new WastelandPreview();
        AddChild(preview);
        var theme = new GridTheme();
        preview.ApplyTheme(theme);
        var initial = theme.Layout;
        preview._Input(new InputEventKey { Keycode = Key.G, Pressed = true });
        preview._Process(1.25);
        preview.ApplyTheme(MapTheme.Default);
        preview.ApplyTheme(theme);
        var layer = preview.GetChildren().OfType<TerrainLayer>().Single();
        var material = (ShaderMaterial)layer.Material;
        Check(ReferenceEquals(initial, theme.Layout) && material.GetShaderParameter("show_grid").AsBool() &&
            material.GetShaderParameter("motion_time").AsSingle() == 1.25f,
            "Changing themes must reuse the same layout, grid and clock");
        preview._Input(new InputEventKey { Keycode = Key.R, Pressed = true });
        Check(theme.Layout.Seed == unchecked(initial.Seed + 1), "Next seed must rebuild using the selected theme");
        preview.Free();
    }

    private static void CheckThemeSeparation()
    {
        var layout = RandomMapGenerator.Generate(731, extraRuins: 6);
        var saved = new Terrain[TestMap.Size, TestMap.Size];
        for (int x = 0; x < TestMap.Size; x++)
        for (int y = 0; y < TestMap.Size; y++)
            saved[x, y] = layout[x, y];
        var theme = MapTheme.Default;
        var iso = theme.Build(layout, new MapProjection(true));
        var topDown = theme.Build(layout, new MapProjection(false));
        iso.SetTime(1.25f);
        topDown.SetTime(1.25f);
        iso.SetGrid(true);
        topDown.SetGrid(false);
        Check(layout.Seed == 731 && layout.ObstacleCount > 0, "Theme rendering changed layout metadata");
        for (int x = 0; x < TestMap.Size; x++)
        for (int y = 0; y < TestMap.Size; y++)
            Check(layout[x, y] == saved[x, y], $"Theme rendering changed terrain at {x},{y}");
        iso.Free();
        topDown.Free();
    }

    private static void CheckTrial(bool economy)
    {
        UnitWorld world = economy
            ? BuildingTestMap.CreateEconomy(UnitRules.Default, out var map)
            : BuildingTestMap.Create(UnitRules.Default, out map);
        var layout = BuildingTestMap.Describe(map);
        _ = UnitWorld.LoadDeveloperState(world.SaveDeveloperState(), out var restored, buildingTrial: true);
        int rocks = 0;
        for (int y = 0; y < TestMap.Size; y++)
        for (int x = 0; x < TestMap.Size; x++)
        {
            var cell = new Vector2I(x, y);
            Check(map[cell] == restored[cell], $"Terrain changed on load at {cell}");
            if (map[cell] == Terrain.Rock) rocks++;
            bool solid = layout.Sites.IsBlocked(x, y);
            if (solid)
                Check(restored[cell] == Terrain.Rock && !restored.IsWalkable(cell) &&
                    !restored.IsWalkable(cell, friendly: true) && !TestMap.IsBuildable(restored[cell]) &&
                    !restored.TryEdit(cell, TerrainEdit.Dig, 0, false), $"Ruin must block {cell}");
            else if (layout.Sites.IsReserved(x, y))
                Check(restored.IsWalkable(cell), $"Road or shoulder blocked at {cell}");
        }
        Check(rocks == 67 && rocks == layout.ObstacleCount && rocks == layout.Sites.BlockedCount,
            "Unexpected trial ruin area");
        CheckFootprints(layout.Sites);
    }

    private static void CheckFootprints(MapSites sites)
    {
        var areas = sites.Footprints.Select(area => (area.Center, area.Width, area.Height)).ToHashSet();
        Check(areas.Count == 3 && areas.Contains(((44, 14), 3, 3)) &&
            areas.Contains(((56, 13), 5, 5)) && areas.Contains(((51, 30), 11, 3)),
            "Trial footprints must retain their original positions and dimensions");
        Check(sites.RoadStart == (39, 19) && sites.RoadEnd == (61, 19),
            "Trial road endpoints must stay fixed");
    }
}
