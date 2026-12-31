using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class RandomMapTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Contains("--capture")) await Capture();
            else
            {
                if (!args.Contains("--coop")) CheckGenerator();
                CheckCooperativeLayouts();
            }
            GD.Print("ZD_RANDOM_MAP_OK");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr($"ZD_RANDOM_MAP_FAILED {error}");
            GetTree().Quit(1);
        }
    }

    private async Task Capture()
    {
        async Task Shot(string name)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            if (name.EndsWith("edge") || name.EndsWith("top"))
                Check(image.GetPixel(image.GetWidth() / 2, image.GetHeight() / 2).V == 0, "Unexplored map edge leaked terrain");
            Check(image.SavePng($"/tmp/zd-random-{name}.png") == Error.Ok, "Capture failed");
        }
        foreach (var (theme, name) in new[] { (0, "wasteland"), (1, "city"), (2, "last-lights") })
        {
            var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            game.RulesPath = ProjectSettings.GlobalizePath($"user://random-map-{Guid.NewGuid():N}.json");
            AddChild(game);
            void Click(string name) => ((Button)game.FindChild(name, true, false)).EmitSignal(Button.SignalName.Pressed);
            Click("Economy");
            ((LineEdit)game.FindChild("MapSeed", true, false)).Text = "731";
            ((OptionButton)game.FindChild("MapTheme", true, false)).Select(theme);
            if (theme == 0) await Shot("setup");
            Click("StartRandom");
            var camera = game.GetNode<MapCamera>("Camera");
            camera.SetProcess(false);
            Check(game.World.Fog != null && game.GetNodeOrNull<FogLayer>("Fog") != null, "Missing survival fog");
            await Shot(name);
            if (theme == 0)
            {
                game.SetPhysicsProcess(false);
                var world = game.World;
                var scout = world.Units.Values.First(u => u.CanControl(1));
                var home = scout.Position;
                var target = world.Buildings[world.BaseId].Center + new Vector2(-13.5f, 13.5f);
                void Move(int sequence, Vector2 point)
                {
                    world.Enqueue(new MoveCommand(1, sequence, [scout.Id], point));
                    for (int i = 0; i < 160; i++) world.Step();
                }
                Move(1, target);
                Check(world.Fog.IsVisible((Vector2I)target), "Scout did not reach unexplored terrain");
                Move(2, home);
                Check(world.Fog.IsExplored((Vector2I)target) && !world.Fog.IsVisible((Vector2I)target),
                    "Returning scout did not leave dim map memory");
                await Shot("memory");
            }
            camera.Zoom = Vector2.One * 0.44f;
            camera.CenterOn(camera.Projection.ToWorld(new Vector2(185, 193)));
            await Shot(theme == 0 ? "edge" : name + "-edge");
            if (theme == 2)
            {
                game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
                Check(!camera.Projection.Isometric && game.GetNodeOrNull<TerrainLayer>("Terrain/LastLights") != null,
                    "Random map lost the night theme in top-down view");
                await Shot(name + "-top");
            }
            game.QueueFree();
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
    }

    private static void CheckGenerator()
    {
        int[] sides = [RandomMapGenerator.MinSide, 129, RandomMapGenerator.DefaultSide,
            RandomMapGenerator.MaxSide];
        int[] seeds = [0, 1, 10, 19, 731, -1, int.MinValue, int.MaxValue,
            36857, 96109, 77745, 77563];
        var openingDiversity = new OpeningDiversity();
        foreach (int side in sides)
        foreach (int seed in seeds)
        {
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var first = RandomMapGenerator.GenerateEconomy(seed, side);
            if (seed == 731) GD.Print($"Generation {side} took {timer.Elapsed.TotalMilliseconds:F1} ms");
            var repeat = RandomMapGenerator.GenerateEconomy(seed, side);
            Check(first.Extent == side + 2 * RandomMapGenerator.Margin,
                $"Unexpected extent for side={side}, seed={seed}");
            Check(first.Seed == repeat.Seed && first.Extent == repeat.Extent,
                "Repeated generation changed layout metadata");
            Check(first.WildZombies.SequenceEqual(repeat.WildZombies),
                $"Seed {seed} changed wild zombie positions or types on repeat");
            Check(first.DoomTown.Outskirts.SequenceEqual(repeat.DoomTown.Outskirts),
                $"Seed {seed} changed the town perimeter horde on repeat");
            for (int y = 0; y < first.Extent; y++)
            for (int x = 0; x < first.Extent; x++)
                if (first[x, y] != repeat[x, y]) throw new Exception($"Seed did not reproduce cell {x},{y}");

            CheckScenario(first, seed, side);
            CheckResourceProportions(first, side, seed);
            if (side == RandomMapGenerator.DefaultSide) openingDiversity.Add(first);
            if (side == RandomMapGenerator.DefaultSide &&
                seed is 36857 or 96109 or 77745 or 77563)
                CheckConnectivity(first);
        }

        openingDiversity.Verify(seeds.Length);
        CheckPass(0, 0);
        CheckPass(77745, 1);
        CheckPass(5, 2);
        CheckPass(18, 3);
        CheckPass(731, 1, pocket: false);
        foreach (int side in new[] { RandomMapGenerator.MinSide - 1, RandomMapGenerator.MaxSide + 1, 0, -1 })
        {
            bool rejected = false;
            try { _ = RandomMapGenerator.GenerateEconomy(1, side); }
            catch (ArgumentOutOfRangeException) { rejected = true; }
            Check(rejected, $"Invalid map side {side} was accepted");
        }
    }

    private sealed class OpeningDiversity
    {
        private static readonly Terrain[] Kinds =
            [Terrain.Forest, Terrain.Water, Terrain.Stone, Terrain.Iron, Terrain.Grass];
        private readonly HashSet<int>[] _counts = Kinds.Select(_ => new HashSet<int>()).ToArray();
        private readonly HashSet<Vector2I> _distances = new();
        private int _maps;

        internal void Add(MapLayout layout)
        {
            int center = layout.Extent / 2;
            var totals = new int[Kinds.Length];
            var sums = new Vector2[Kinds.Length];
            for (int y = -14; y < 14; y++)
            for (int x = -14; x < 14; x++)
            {
                int kind = Array.IndexOf(Kinds, layout[center + x, center + y]);
                if (kind < 0) continue;
                totals[kind]++;
                sums[kind] += new Vector2(x, y);
            }
            for (int i = 0; i < Kinds.Length; i++)
            {
                Check(totals[i] > 0, $"Seed {layout.Seed} lacks opening {Kinds[i]}");
                _counts[i].Add(totals[i]);
            }

            // Distances between patch centers do not change if the whole camp rotates.
            var forest = sums[0] / totals[0];
            var pond = sums[1] / totals[1];
            var mine = (sums[2] + sums[3]) / (totals[2] + totals[3]);
            _distances.Add(new(Mathf.RoundToInt(forest.DistanceTo(pond)), Mathf.RoundToInt(pond.DistanceTo(mine))));
            _maps++;
        }

        internal void Verify(int expected)
        {
            Check(_maps == expected, $"Expected {expected} default-size opening samples, got {_maps}");
            for (int i = 0; i < Kinds.Length; i++)
                Check(_counts[i].Count >= 3, $"Opening {Kinds[i]} counts lack variation");
            Check(_distances.Count >= 5, "Opening positions look like a rotated fixed template");
            GD.Print($"ZD_OPENING_DIVERSITY_SUMMARY maps={_maps} " +
                $"countVariants={string.Join(",", _counts.Select(set => set.Count))} relativeVariants={_distances.Count}");
        }
    }

    private static void CheckPass(int seed, int direction, bool pocket = true)
    {
        var map = new TestMap(RandomMapGenerator.GenerateEconomy(seed));
        var navigation = new GridNavigation(map);
        int center = map.Extent / 2;
        bool Connected() => navigation.Region(new(center, center + 3)) == navigation.Region(Vector2I.Zero);
        Check(Connected(), $"Seed {seed} starts sealed");
        for (int across = -2; across < 2; across++)
        {
            int x = 22, y = across;
            for (int i = 0; i < direction; i++) (x, y) = (-y - 1, x);
            var cell = new Vector2I(center + x, center + y);
            Check(TestMap.IsBuildable(map[cell]), $"Seed {seed} blocked at {cell}");
            map.SetBuilding(cell, BuildingDefinition.Wall, across + 3, 0);
            Check(Connected() == (!pocket || across < 1), $"Seed {seed} wrong exit count at {cell}");
            if (across < 1) continue;
            map.SetBuilding(cell, BuildingDefinition.Wall, 0, 1);
            Check(Connected(), $"Seed {seed} failed to reopen");
        }
    }

    private static void CheckConnectivity(MapLayout layout)
    {
        (int Count, int Largest) Components(Func<Terrain, bool> matches)
        {
            var seen = new bool[layout.Extent, layout.Extent];
            var queue = new Queue<Vector2I>();
            void Visit(int x, int y)
            {
                if (seen[x, y] || !matches(layout[x, y]) || layout.Sites.IsBlocked(x, y)) return;
                seen[x, y] = true;
                queue.Enqueue(new(x, y));
            }
            // The surrounding dirt margin cannot be part of any of these components.
            int count = 0, largest = 0;
            for (int y = 0; y < layout.Extent; y++)
            for (int x = 0; x < layout.Extent; x++)
            {
                Visit(x, y);
                if (queue.Count == 0) continue;
                count++;
                int area = 0;
                while (queue.TryDequeue(out var cell))
                {
                    area++;
                    Visit(cell.X - 1, cell.Y);
                    Visit(cell.X + 1, cell.Y);
                    Visit(cell.X, cell.Y - 1);
                    Visit(cell.X, cell.Y + 1);
                }
                largest = Math.Max(largest, area);
            }
            return (count, largest);
        }

        var terrain = Components(t => t is Terrain.Rock or Terrain.Water or Terrain.Forest);
        var forest = Components(t => t == Terrain.Forest);
        var ore = Components(t => t is Terrain.Stone or Terrain.Iron or Terrain.Gold);
        GD.Print($"ZD_MAP_CONNECTED seed={layout.Seed} terrain={terrain} forest={forest} ore={ore}");
        // Original four 200x200 maps averaged 161 natural barriers, 119 groves and 131 seams.
        Check(terrain.Count <= 105 && forest.Count <= 77 && ore.Count <= 85,
            $"Seed {layout.Seed} has too many isolated patches");
        Check(forest.Largest >= 50 && ore.Largest >= 25, $"Seed {layout.Seed} lacks large groves or seams");
    }

    private static void CheckResourceProportions(MapLayout layout, int side, int seed)
    {
        int[] counts = new int[Enum.GetValues<Terrain>().Length];
        int start = RandomMapGenerator.Margin;
        for (int y = start; y < start + side; y++)
        for (int x = start; x < start + side; x++) counts[(int)layout[x, y]]++;
        if (seed == 731) GD.Print($"side={side} seed={seed} " + string.Join(" ", Enum.GetValues<Terrain>().Select(t => $"{t}={counts[(int)t]}")));
        double cells = (double)side * side;
        void Within(Terrain terrain, double low, double high)
        {
            double share = counts[(int)terrain] / cells;
            Check(share >= low && share <= high,
                $"Seed {seed} side {side}: {terrain} share {share:P2}, expected {low:P2}–{high:P2}");
        }

        Within(Terrain.Grass, 0.319, 0.321);
        Within(Terrain.Water, 0.069, 0.072);
        Within(Terrain.Rock, 0.12, 0.16);
        Within(Terrain.Forest, 0.049, 0.052);
        Within(Terrain.Stone, 0.0109, 0.012);
        Within(Terrain.Iron, 0.0079, 0.009);
        Within(Terrain.Gold, 0.0044, 0.0053);
        Within(Terrain.Oil, 0.0013, 0.0017);
    }

    private static void CheckScenario(MapLayout layout, int seed, int side)
    {
        var map = new TestMap(layout);
        var world = new UnitWorld(map);
        world.StartEconomy();
        int extent = map.Extent;
        var area = map.BuildArea;
        var hq = new Vector2I(extent / 2 - 2, extent / 2 - 2);
        Check(area.Size == new Vector2I(side, side), "Build area did not match requested side");
        Check(world.BaseId != 0 && world.Buildings[world.BaseId].Origin == hq,
            "Headquarters did not spawn at map center");
        Check(world.Units.Values.Count(unit => unit.OwnerId == 1 && !unit.IsZombie) == 5,
            "Economy opening must include four rangers and one soldier");

        var navigation = new GridNavigation(map);
        int region = navigation.Region((Vector2I)world.Units.Values.First().Position);
        Check(region != 0, "Headquarters opening has no walkable region");
        for (int y = 0; y < extent; y++)
        for (int x = 0; x < extent; x++)
        {
            var cell = new Vector2I(x, y);
            bool inside = area.HasPoint(cell);
            if (inside) continue;
            Check(map[cell] == Terrain.Dirt, $"Unexpected terrain in margin at {cell}");
            Check(navigation.Region(cell) == region, $"Outer margin is disconnected at {cell}");
        }

        var edge = new Vector2I(area.Position.X - 1, hq.Y);
        Check(world.CheckPlacement(1, BuildingKind.Tent, edge) == CommandResult.Outside,
            "Building on the outer margin must be rejected");
        var crossing = new Vector2I(area.End.X - 1, hq.Y);
        Check(world.CheckPlacement(1, BuildingKind.Tent, crossing) == CommandResult.Outside,
            "Building that crosses the build boundary must be rejected");

        Check(world.CheckPlacement(1, BuildingKind.WoodGate, crossing, GateDirection.AlongX) == CommandResult.Outside,
            "A gate cannot extend into the margin");
        CheckAllResourcesReachable(world, map, area, navigation, region, seed);
        CheckWildZombies(layout, world, map, area, navigation, region, side, seed);

        var stock = world.Economy(1);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, edge));
        world.Step();
        Check(map.BuildingAt(edge) == 0 && world.Economy(1) == stock, "Margin order changed state");
        // Keep the legacy five-wave regression isolated from the newly added town.
        // Dedicated DoomTownTests exercises resident activation during the final wave.
        var waveLayout = new MapLayout(layout.Seed, layout.CopyCells(), layout.Sites,
            buildMargin: layout.BuildMargin);
        CheckCooperativeOpening(waveLayout);
        var waveWorld = new UnitWorld(new TestMap(waveLayout));
        waveWorld.StartEconomy(difficulty: HordeDifficulty.Trial);
        foreach (int count in new[] { 50, 100, 200, 500, 1000 })
        {
            waveWorld.RequestWave();
            waveWorld.Step();
            var attackers = waveWorld.Units.Values.Where(u => u.Assailant).ToArray();
            Check(waveWorld.Phase == DefensePhase.Fighting && attackers.Length == count &&
                attackers.All(u => !area.HasPoint((Vector2I)u.Position)),
                $"Incorrect wave {waveWorld.Wave} on seed={seed}, side={side}");
            // Exercise every spawn front without depending on combat balance.
            foreach (var unit in attackers) waveWorld.Destroy(unit.Id);
            waveWorld.Step();
        }
        Check(waveWorld.Phase == DefensePhase.Victory && waveWorld.TotalSpawned == 1850,
            "Incomplete five waves on the town-free regression layout");
    }

    private static void CheckCooperativeLayouts()
    {
        int cases = 0;
        foreach (int side in new[] { 128, 129, 159, 160, 200, 239, 240, 300 })
        foreach (int seed in new[] { 0, 1, -1, 731, int.MinValue, int.MaxValue })
        foreach (var mode in new[] { CoopLayout.Shared, CoopLayout.Separate })
        {
            string context = $"side={side} seed={seed} layout={mode}";
            var layout = RandomMapGenerator.GenerateCooperative(seed, side, mode);
            var first = layout.FirstCenter;
            var second = layout.SecondCenter;
            var midpoint = (first + second) / 2;
            float distance = first.DistanceTo(second);
            Check(layout.Layout == mode && (mode == CoopLayout.Shared
                ? distance is >= 12 and <= 26 : distance >= side / 2), $"Base separation {distance} for {context}");
            bool Safe(Vector2I cell) => ((cell - first) * 2 + Vector2I.One).LengthSquared() < 4 * 26 * 26 ||
                ((cell - second) * 2 + Vector2I.One).LengthSquared() < 4 * 26 * 26;
            Check(!layout.WildZombies.Any(z => Safe(z.Cell)) && !layout.DoomTown.Outskirts.Any(Safe) &&
                !layout.DoomTown.Streets.Any(Safe), $"Infected camp on {context}");
            if (mode == CoopLayout.Separate)
                Check(layout.WildZombies.Any(z => z.InStandard && z.Cell.DistanceSquaredTo(midpoint) < 16 * 16),
                    $"No wild zombies between camps on {context}");
            if (seed == 731)
            {
                var repeat = RandomMapGenerator.GenerateCooperative(seed, side, mode);
                Check(repeat.FirstCenter == first && repeat.SecondCenter == second &&
                    repeat.WildZombies.SequenceEqual(layout.WildZombies) &&
                    repeat.DoomTown.Lots.SequenceEqual(layout.DoomTown.Lots) &&
                    repeat.CopyCells().Cast<Terrain>().SequenceEqual(layout.CopyCells().Cast<Terrain>()),
                    $"Unstable cooperative generation on {context}");
            }
            CheckCooperativeOpening(layout);
            if (side == RandomMapGenerator.DefaultSide && seed == 731)
            {
                var map = new TestMap(layout);
                var maximum = new UnitWorld(map);
                maximum.StartEconomy(cooperative: true, difficulty: HordeDifficulty.Maximum);
                CheckLeaperDistribution(layout, maximum, side, $"{context} maximum");
            }
            cases++;
        }
        GD.Print($"ZD_COOP_MAPS_OK cases={cases}");
    }

    private static void CheckCooperativeOpening(MapLayout layout)
    {
        var map = new TestMap(layout);
        var world = new UnitWorld(map);
        world.StartEconomy(cooperative: true, difficulty: HordeDifficulty.Standard);
        var grid = new GridNavigation(map);
        int outside = grid.Region(Vector2I.Zero);
        var occupied = new HashSet<Vector2I>();
        foreach (int player in new[] { 1, 2 })
        {
            var hq = world.Buildings[player == 1 ? world.BaseId : world.SecondBaseId];
            Check(hq.OwnerId == player && map.BuildingAt(hq.Origin) == hq.Id, "Overlapping cooperative bases");
            if (layout.Layout.HasValue)
            {
                Check((Vector2I)hq.Center == (player == 1 ? layout.FirstCenter : layout.SecondCenter),
                    "Headquarters was not placed at the generated opening");
                CheckCampResources(world, map, hq);
            }
            foreach (var guard in world.Units.Values.Where(u => u.CanControl(player)))
            {
                var cell = (Vector2I)guard.Position;
                Check(occupied.Add(cell) && grid.Region(cell) == outside && outside != 0,
                    $"Blocked P{player} opening at {cell}, seed={layout.Seed} extent={map.Extent}");
            }
        }
        Check(occupied.Count == 10, "Missing starting guards on a cooperative random map");
        if (layout.Layout.HasValue)
            CheckLeaperDistribution(layout, world, map.BuildArea.Size.X,
                $"side={map.BuildArea.Size.X} seed={layout.Seed} layout={layout.Layout} standard");
        if (layout.Layout.HasValue)
        {
            var path = grid.FindPath(layout.FirstCenter + Vector2I.Down * 2, layout.SecondCenter + Vector2I.Down * 2);
            Check(path != null && path.All(map.BuildArea.HasPoint),
                $"Support route left the playable area, {layout.Layout} seed={layout.Seed} extent={map.Extent}");
        }
    }

    private static void CheckCampResources(UnitWorld world, TestMap map, Building hq)
    {
        var grid = world.Rules.PowerGrid;
        var center = (Vector2I)hq.Center;
        bool wood = false, ore = false, water = false, farm = false;
        for (int y = -grid.HeadquartersRadius; y < grid.HeadquartersRadius; y++)
        for (int x = -grid.HeadquartersRadius; x < grid.HeadquartersRadius; x++)
        {
            var p = center + new Vector2I(x, y);
            if (!grid.Covers(BuildingKind.Headquarters, hq.Origin, p, map.Extent) || !map.IsWalkable(p)) continue;
            bool CanCollect(BuildingKind kind) => world.CheckPlacement(hq.OwnerId, kind, p) is
                CommandResult.Success or CommandResult.InsufficientResources or CommandResult.Locked;
            if (!water && CanCollect(BuildingKind.Fisher)) water = true;
            if (!wood && CanCollect(BuildingKind.Sawmill) && world.HarvestAt(BuildingKind.Sawmill, p).Wood > 0) wood = true;
            if (!ore && CanCollect(BuildingKind.Quarry) &&
                world.HarvestAt(BuildingKind.Quarry, p) is { Stone: > 0, Iron: > 0 }) ore = true;
            if (!farm && CanCollect(BuildingKind.Farm) && world.HarvestAt(BuildingKind.Farm, p).Food >= 64) farm = true;
            if (wood && ore && water && farm) return;
        }
        throw new Exception($"P{hq.OwnerId} side={map.BuildArea.Size.X} seed={map.BattleLayout.Seed} " +
            $"layout={map.BattleLayout.Layout} wood={wood} ore={ore} water={water} farm={farm}");
    }

    private static void CheckWildZombies(MapLayout layout, UnitWorld world, TestMap map, Rect2I area,
        GridNavigation navigation, int region, int side, int seed)
    {
        Check(world.Difficulty == HordeDifficulty.Maximum,
            $"Seed {seed}: wild opening density must use the maximum tier");
        var town = layout.DoomTown.Area;
        int Zone(Vector2I cell)
        {
            float distance = ((Vector2)cell + Vector2.One * 0.5f).DistanceTo(area.GetCenter());
            if (distance < 26) return -1;
            if (distance < Math.Max(38, side / 4)) return 0;
            return distance < side * 2 / 5 ? 1 : 2;
        }

        var available = new int[3];
        var counts = new int[3];
        var reached = new bool[layout.Extent, layout.Extent];
        var wild = world.Units.Values.Where(u => u.IsZombie && !town.HasPoint((Vector2I)u.Position))
            .ToDictionary(u => (Vector2I)u.Position);
        var outskirts = layout.DoomTown.Outskirts.ToHashSet();
        Check(outskirts.Count == (side < 160 ? 150 : side < 240 ? 600 : 1200),
            $"Seed {seed}: wrong town perimeter population");
        foreach (var cell in outskirts)
        {
            Check(area.HasPoint(cell) && Zone(cell) >= 0 && navigation.Region(cell) == region &&
                TestMap.IsBuildable(map[cell]) && !layout.Sites.IsReserved(cell.X, cell.Y) &&
                wild.Remove(cell, out var roamer) && !roamer.Assailant,
                $"Seed {seed}: invalid town perimeter spawn at {cell}");
        }
        Check(wild.Count == layout.WildZombies.Length, $"Seed {seed}: wrong wild population");
        bool single = false, cluster = false, special = false;
        for (int y = area.Position.Y; y < area.End.Y; y++)
        for (int x = area.Position.X; x < area.End.X; x++)
        {
            var cell = new Vector2I(x, y);
            int zone = Zone(cell);
            if (zone < 0 || town.HasPoint(cell) || map[cell] is not (Terrain.Grass or Terrain.Dirt) ||
                navigation.Region(cell) != region) continue;
            reached[x, y] = true;
            available[zone]++;
            if (!wild.TryGetValue(cell, out var unit)) continue;
            Check(!unit.Assailant && unit.AssaultBaseId == 0, $"Seed {seed}: wild unit assigned to assault");
            int tier = unit.Definition.Type switch
            {
                UnitType.Walker => 0,
                UnitType.Runner or UnitType.Executive => 1,
                UnitType.Chubby or UnitType.Vaulter or UnitType.Spitter => 2,
                _ => 3
            };
            Check(tier <= zone || unit.Definition.Type == UnitType.Vaulter &&
                LeaperBand(world, cell, side) > 0,
                $"Seed {seed}: {unit.Definition.Type} in zone {zone}");
            special |= tier == 2;
            counts[zone]++;
            int neighbors = 0;
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
                if ((dx != 0 || dy != 0) && wild.ContainsKey(new(x + dx, y + dy))) neighbors++;
            single |= neighbors == 0;
            cluster |= neighbors >= 5;
        }

        Check(counts.Sum() == wild.Count, $"Seed {seed}: wild zombie on unsafe or unreachable ground");
        // The town replaces only those maximum-tier wild spawns that would
        // occupy the same cell. Verify density against the original quotas.
        var original = RandomMapGenerator.PlaceWildZombies(seed, area, layout.CopyCells(), reached, town);
        var unoccupiedOriginal = original.Where(s => !outskirts.Contains(s.Cell)).ToDictionary(s => s.Cell);
        Check(layout.WildZombies.Length == unoccupiedOriginal.Count && layout.WildZombies.All(spawn =>
            unoccupiedOriginal.TryGetValue(spawn.Cell, out var before) && before.InStandard == spawn.InStandard &&
            (before.Type == spawn.Type || spawn.Type == UnitType.Vaulter &&
                before.Type is UnitType.Walker or UnitType.Runner)),
            $"Seed {seed}: leaper substitution changed wild spawn positions, tier flags or unrelated types");
        foreach (var spawn in original)
            if (outskirts.Contains(spawn.Cell)) counts[Zone(spawn.Cell)]++;
        Check(single && cluster && special, $"Seed {seed}: missing singles, dense packs or outer specialists");
        int[] percent = [16, 64, 94];
        int[] standardPercent = [1, 3, 6];
        var standardMap = new TestMap(layout);
        var standard = new UnitWorld(standardMap);
        standard.StartEconomy(difficulty: HordeDifficulty.Standard);
        CheckLeaperDistribution(layout, world, side,
            $"seed={seed} side={side} maximum", print: seed == 731 && side == RandomMapGenerator.DefaultSide);
        CheckLeaperDistribution(layout, standard, side,
            $"seed={seed} side={side} standard");
        var sparse = standard.Units.Values.Where(u => u.IsZombie && !town.HasPoint((Vector2I)u.Position))
            .ToDictionary(u => (Vector2I)u.Position);
        Check(sparse.All(pair => wild.TryGetValue(pair.Key, out var full) &&
            full.Definition.Type == pair.Value.Definition.Type), $"Seed {seed}: difficulty changed a shared spawn");
        for (int zone = 0; zone < 3; zone++)
        {
            int expected = (int)Math.Round(available[zone] * percent[zone] / 100.0, MidpointRounding.AwayFromZero);
            Check(counts[zone] == expected, $"Seed {seed}: zone {zone} has {counts[zone]}, expected {expected}");
            int sparseExpected = (available[zone] * standardPercent[zone] + 50) / 100;
            Check(sparse.Keys.Count(p => Zone(p) == zone) == sparseExpected,
                $"Seed {seed}: standard density changed in zone {zone}");
        }
        if (side == 200)
            Check(wild.Count is >= 18000 and <= 22000,
                $"Seed {seed}: 200x200 maximum opening has {wild.Count} wild zombies, expected about 20,000");
        if (side == 300)
            Check(wild.Count is >= 40000 and <= 50000,
                $"Seed {seed}: 300x300 maximum opening has {wild.Count} wild zombies, expected about 45,000");
    }

    private static int LeaperBand(UnitWorld world, Vector2I cell, int side)
    {
        var point = (Vector2)cell + Vector2.One * 0.5f;
        var first = world.Buildings[world.BaseId].Center;
        float distanceSquared = point.DistanceSquaredTo(first);
        if (world.SecondBaseId != 0)
        {
            float secondDistance = point.DistanceSquaredTo(world.Buildings[world.SecondBaseId].Center);
            if (secondDistance < distanceSquared) distanceSquared = secondDistance;
        }
        if (distanceSquared <= 50 * 50) return 0;
        int middleLimit = side * 2 / 5;
        return distanceSquared < middleLimit * middleLimit ? 1 : 2;
    }

    private static void CheckLeaperDistribution(MapLayout layout, UnitWorld world,
        int side, string context, bool print = false)
    {
        var town = layout.DoomTown.Area;
        var outskirts = layout.DoomTown.Outskirts.ToHashSet();
        bool standard = world.Difficulty == HordeDifficulty.Standard;
        var denominators = new int[3];
        var layoutCounts = new int[3];
        foreach (var spawn in layout.WildZombies)
        {
            if (standard && !spawn.InStandard) continue;
            int band = LeaperBand(world, spawn.Cell, side);
            denominators[band]++;
            if (spawn.Type == UnitType.Vaulter) layoutCounts[band]++;
        }
        var actual = new int[3];
        foreach (var unit in world.Units.Values.Where(u => u.IsZombie &&
            !town.HasPoint((Vector2I)u.Position) && !outskirts.Contains((Vector2I)u.Position)))
        {
            if (unit.Definition.Type != UnitType.Vaulter) continue;
            int band = LeaperBand(world, (Vector2I)unit.Position, side);
            actual[band]++;
            Check(!unit.Assailant && unit.AssaultBaseId == 0, $"{context}: a wild vaulter was assigned to assault");
        }

        int[] percents = [0, 2, 15];
        var expected = denominators.Select((count, band) => (count * percents[band] + 50) / 100).ToArray();
        Check(actual.SequenceEqual(expected),
            $"{context}: wild vaulters near/middle/outer={string.Join(",", actual)}, expected {string.Join(",", expected)} " +
            $"from wild population {string.Join(",", denominators)}");

        Check(layoutCounts.SequenceEqual(expected),
            $"{context}: layout vaulters differ from spawned units, got {string.Join(",", layoutCounts)}");
        if (print)
            GD.Print($"ZD_WILD_VAULTERS seed={layout.Seed} side={side} population={string.Join(",", denominators)} " +
                $"near/middle/outer={string.Join(",", actual)}");
    }

    private static void CheckAllResourcesReachable(UnitWorld world, TestMap map, Rect2I area,
        GridNavigation navigation, int region, int seed)
    {
        var covered = new bool[map.Extent, map.Extent];
        bool wood = false, mixedMine = false, farm = false, water = false;
        int oilSites = 0;
        for (int y = area.Position.Y; y < area.End.Y; y++)
        for (int x = area.Position.X; x < area.End.X; x++)
        {
            var p = new Vector2I(x, y);
            if (map.IsWalkable(p) && navigation.Region(p) != region)
                throw new Exception($"Seed {seed}: isolated {map[p]} at {p}");
            if (map[p] == Terrain.Oil && world.HarvestAt(BuildingKind.OilPlatform, p).Oil > 0)
            {
                oilSites++;
                covered[x, y] = covered[x + 1, y] = covered[x, y + 1] = covered[x + 1, y + 1] = true;
            }
            if (!TestMap.IsBuildable(map[p]) || navigation.Region(p) != region) continue;
            if (map[p] == Terrain.Grass && world.IsPowered(p) &&
                world.CheckPlacement(1, BuildingKind.Fisher, p) == CommandResult.Success) water = true;
            if (x + 1 >= area.End.X || y + 1 >= area.End.Y) continue;
            bool Clear(Vector2I cell) => TestMap.IsBuildable(map[cell]) && navigation.Region(cell) == region;
            if (!Clear(p + Vector2I.Right) || !Clear(p + Vector2I.Down) || !Clear(p + Vector2I.One)) continue;
            // CheckPlacement validates the whole footprint, power and collection
            // before checking the opening inventory and locked technologies.
            bool OpeningSite(BuildingKind kind) => world.CheckPlacement(1, kind, p) is
                CommandResult.Success or CommandResult.InsufficientResources or CommandResult.Locked;
            if (!farm && map[p] == Terrain.Grass && world.IsPowered(p) && OpeningSite(BuildingKind.Farm))
                farm = world.HarvestAt(BuildingKind.Farm, p).Food == 64; // 6x6 minus the 2x2 foundation
            bool forest = false, ore = false;
            void Inspect(Vector2I cell)
            {
                forest |= map[cell] == Terrain.Forest;
                ore |= map[cell] is Terrain.Stone or Terrain.Iron or Terrain.Gold;
            }
            for (int i = 0; i < 2; i++)
            {
                Inspect(p + new Vector2I(i, -1));
                Inspect(p + new Vector2I(i, 2));
                Inspect(p + new Vector2I(-1, i));
                Inspect(p + new Vector2I(2, i));
            }
            void Mark(BuildingKind kind)
            {
                var field = ResourceCollection.Bounds(kind, p, map.Extent);
                for (int j = field.Position.Y; j < field.End.Y; j++)
                for (int i = field.Position.X; i < field.End.X; i++)
                {
                    Terrain tile = map[new(i, j)];
                    if (kind == BuildingKind.Sawmill ? tile == Terrain.Forest :
                        tile is Terrain.Stone or Terrain.Iron or Terrain.Gold) covered[i, j] = true;
                }
                var harvest = world.HarvestAt(kind, p);
                Check(harvest != default, "Reachable collector produced nothing");
                if (!world.IsPowered(p) || !OpeningSite(kind)) return;
                wood |= harvest.Wood > 0;
                mixedMine |= harvest.Stone > 0 && harvest.Iron > 0;
            }
            if (forest) Mark(BuildingKind.Sawmill);
            if (ore) Mark(BuildingKind.Quarry);
        }
        int oil = 0;
        for (int y = area.Position.Y; y < area.End.Y; y++)
        for (int x = area.Position.X; x < area.End.X; x++)
        {
            var tile = map[new(x, y)];
            if (tile == Terrain.Oil) oil++;
            if (!covered[x, y] && tile is Terrain.Forest or Terrain.Stone or Terrain.Iron or Terrain.Gold or Terrain.Oil)
                throw new Exception($"Seed {seed}: no reachable collector for {tile} at {x},{y}");
        }
        Check(oilSites * 4 == oil, "Invalid oil footprint");
        Check(wood && mixedMine && water && farm,
            $"Seed {seed} side {area.Size.X}: opening wood={wood} mixedMine={mixedMine} water={water} farm={farm}");
    }
}
