using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class DoomTownTests : Node
{
    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override async void _Ready()
    {
        try
        {
            if (OS.GetCmdlineUserArgs().Contains("--capture"))
                await Capture();
            else
            {
                CheckGeneratedLayouts();
                CheckWorldInitialization();
                CheckNoiseRelease();
                CheckHitAndReleaseCooldown();
                CheckStandardDifficulty();
                CheckDemolitionRelease();
                CheckFocusedDemolition();
                CheckBlockedReleaseRetries();
                CheckFinalWaveActivation();
            }
            GD.Print("ZD_DOOM_TOWN_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_DOOM_TOWN_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void CheckGeneratedLayouts()
    {
        CheckLayout(RandomMapGenerator.GenerateEconomy(731, 128),
            new[] { 4, 1, 1, 0, 0, 0 }, 338, 1200, 150, 150, "small");
        CheckLayout(RandomMapGenerator.GenerateEconomy(731, 160),
            new[] { 8, 2, 1, 1, 1, 1 }, 1222, 4000, 400, 600, "medium");
        CheckLayout(RandomMapGenerator.GenerateEconomy(731, 240),
            new[] { 16, 4, 2, 2, 1, 2 }, 2184, 8000, 800, 1200, "large");
        Check(RandomMapGenerator.GenerateEconomy(731, 159).DoomTown.Lots.Length == 6,
            "Side 159 should remain a small town");
        Check(RandomMapGenerator.GenerateEconomy(731, 239).DoomTown.Lots.Length == 14,
            "Side 239 should remain a medium town");

        var first = RandomMapGenerator.GenerateEconomy(-4191, 200);
        var repeat = RandomMapGenerator.GenerateEconomy(-4191, 200);
        Check(first.DoomTown.Lots.SequenceEqual(repeat.DoomTown.Lots) &&
            first.DoomTown.Streets.SequenceEqual(repeat.DoomTown.Streets) &&
            first.DoomTown.Outskirts.SequenceEqual(repeat.DoomTown.Outskirts) &&
            first.WildZombies.SequenceEqual(repeat.WildZombies),
            "Doom Town or wild horde placement changed for the same seed");

        var ordinary = RandomMapGenerator.GenerateEconomy(732, 200);
        Check(first.DoomTown.Lots.Length == ordinary.DoomTown.Lots.Length,
            "Town size must depend on map side, not the random seed");
    }

    private static void CheckLayout(MapLayout layout, int[] expectedCounts, int expectedCapacity,
        int expectedMaximumCapacity, int expectedStreetZombies, int expectedOutskirts, string label)
    {
        var town = layout.DoomTown;
        Check(town != null, $"Random {label} map has no Doom Town");
        var counts = Enum.GetValues<DoomKind>()
            .Select(kind => town.Lots.Count(lot => lot.Kind == kind)).ToArray();
        Check(counts.SequenceEqual(expectedCounts),
            $"{label} building counts changed: [{string.Join(",", counts)}]");
        Check(town.Lots.Sum(lot => DoomRules.Capacity(lot.Kind)) == expectedCapacity,
            $"{label} internal horde capacity changed");
        var area = new TestMap(layout).BuildArea;
        Check(town.Lots.Sum(lot => DoomRules.Capacity(lot.Kind, area.Size.X)) == expectedMaximumCapacity,
            $"{label} maximum internal horde capacity changed");
        Check(town.Streets.Length == expectedStreetZombies,
            $"{label} street horde size changed");
        Check(town.Outskirts.Length == expectedOutskirts,
            $"{label} maximum outskirts horde size changed");
        Check(!town.Outskirts.Intersect(town.Streets).Any() &&
            !town.Outskirts.Intersect(layout.WildZombies.Select(spawn => spawn.Cell)).Any(),
            $"{label} outskirts overlap other opening zombies");

        var occupied = new System.Collections.Generic.HashSet<Vector2I>();
        foreach (var lot in town.Lots)
        {
            int size = DoomRules.Size(lot.Kind);
            Check(area.HasPoint(lot.Origin) &&
                area.HasPoint(lot.Origin + Vector2I.One * (size - 1)),
                $"{label} town building lies outside the build area");
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var cell = lot.Origin + new Vector2I(x, y);
                Check(occupied.Add(cell), $"{label} buildings overlap at {cell}");
                Check(!layout.Sites.IsReserved(cell.X, cell.Y) && TestMap.IsBuildable(layout[cell.X, cell.Y]),
                    $"{label} town building overlaps a resource site or blocked footprint");
            }
        }

        Check(town.Streets.Distinct().Count() == town.Streets.Length,
            $"{label} street zombie positions repeat");
        foreach (var cell in town.Streets)
        {
            Check(area.HasPoint(cell) && TestMap.IsBuildable(layout[cell.X, cell.Y]) &&
                !occupied.Contains(cell) && !layout.Sites.IsReserved(cell.X, cell.Y),
                $"{label} street zombie cannot spawn on clear reachable terrain at {cell}");
        }
        foreach (var cell in town.Outskirts)
            Check(area.HasPoint(cell) && TestMap.IsBuildable(layout[cell.X, cell.Y]) &&
                !occupied.Contains(cell) && !layout.Sites.IsReserved(cell.X, cell.Y),
                $"{label} outskirts zombie cannot spawn on clear reachable terrain at {cell}");
    }

    private static void CheckWorldInitialization()
    {
        var layout = RandomMapGenerator.GenerateEconomy(731, 128);
        var map = new TestMap(layout);
        var world = new UnitWorld(map);
        world.StartEconomy();
        Check(world.DoomBuildings.Count == layout.DoomTown.Lots.Length,
            "Random economic world did not instantiate all Doom Town buildings");
        foreach (var building in world.DoomBuildings)
        {
            var lot = layout.DoomTown.Lots.Single(site => site.Origin == building.Origin);
            Check(building.Kind == lot.Kind && building.Size == DoomRules.Size(lot.Kind) &&
                building.MaxHealth == building.Health && building.Remaining == building.Capacity &&
                building.Capacity == DoomRules.Capacity(lot.Kind, 128),
                $"Wrong initial state for Doom Town {building.Kind}");
            for (int y = 0; y < building.Size; y++)
            for (int x = 0; x < building.Size; x++)
                Check(map.BuildingAt(building.Origin + new Vector2I(x, y)) == building.Id,
                    $"Town building {building.Id} does not own its footprint");
        }
        var roaming = world.Units.Values.Where(u => u.IsZombie).ToDictionary(u => (Vector2I)u.Position);
        Check(roaming.Count == layout.DoomTown.Streets.Length + layout.DoomTown.Outskirts.Length + layout.WildZombies.Length &&
            layout.DoomTown.Streets.All(cell => !roaming[cell].Assailant) &&
            layout.DoomTown.Outskirts.All(cell => !roaming[cell].Assailant) &&
            layout.WildZombies.All(s => !roaming[s.Cell].Assailant && roaming[s.Cell].Definition.Type == s.Type),
            "Street, outskirts and wild zombies must roam at their own spawn points");
        var wild = roaming[layout.WildZombies[0].Cell];
        world.Step();
        Check(wild.State == ZombieState.Wander, "Wild zombie did not wander before wave one");
        var source = wild.Position + Vector2.Right * 2;
        world.EmitNoise(-1, source, 6);
        world.Step();
        Check(wild.State == ZombieState.Investigate && wild.Investigation == source,
            "Wild zombie ignored nearby noise");

        var fixedWorld = new UnitWorld(new TestMap());
        fixedWorld.StartEconomy();
        Check(fixedWorld.DoomBuildings.Count == 0 && fixedWorld.ZombieCount == 0,
            "Fixed economic maps must not gain a random Doom Town or wild zombies");
    }

    private static void CheckNoiseRelease()
    {
        var layout = RandomMapGenerator.GenerateEconomy(731, 128);
        var world = new UnitWorld(new TestMap(layout));
        world.StartEconomy();
        int beforeUnits = world.Units.Count;
        int beforeStored = world.DoomBuildings.Sum(building => building.Remaining);
        var point = world.DoomBuildings[0].Center;
        world.EmitNoise(-1, point, 96);
        world.Step();
        int afterUnits = world.Units.Count;
        int afterStored = world.DoomBuildings.Sum(building => building.Remaining);
        Check(afterStored < beforeStored, "A loud sound did not release any stored town zombies");
        Check(afterUnits > beforeUnits, "Released town zombies were not added to the world");
        Check(beforeStored - afterStored == afterUnits - beforeUnits,
            "Stored count and spawned count diverged after noise release");
        Check(world.DoomBuildings.All(building => building.Remaining >= 0 &&
            building.Remaining <= building.Capacity),
            "Town building exceeded its zombie storage bounds");
    }

    private static void CheckStandardDifficulty()
    {
        var layout = RandomMapGenerator.GenerateEconomy(731, 200);
        var world = new UnitWorld(new TestMap(layout));
        world.StartEconomy(difficulty: HordeDifficulty.Standard);
        int expected = layout.DoomTown.Streets.Length +
            layout.WildZombies.Count(spawn => spawn.InStandard);
        var positions = world.Units.Values.Where(unit => unit.IsZombie)
            .Select(unit => (Vector2I)unit.Position).ToHashSet();
        Check(world.ZombieCount == expected && layout.DoomTown.Outskirts.All(cell => !positions.Contains(cell)),
            "Standard difficulty spawned maximum-only Doom Town outskirts zombies");
        Check(world.DoomBuildings.Sum(site => site.Remaining) ==
            layout.DoomTown.Lots.Sum(lot => DoomRules.Capacity(lot.Kind)),
            "Standard difficulty changed Doom Town building reserves");

        var houseWorld = MakeHouseTown(out _, HordeDifficulty.Standard);
        var house = houseWorld.DoomBuildings.Single();
        var soldier = houseWorld.Spawn(1, new Vector2(27.5f, 30.5f), UnitType.Soldier);
        int zombiesBefore = houseWorld.ZombieCount;
        houseWorld.Step();
        Check(soldier.TargetId == house.Id && house.Remaining == 48 && houseWorld.ZombieCount == zombiesBefore + 4,
            "Standard difficulty should release exactly four residents on the first building hit");
    }

    private static void CheckFinalWaveActivation()
    {
        var layout = RandomMapGenerator.GenerateEconomy(731, 300);
        var map = new TestMap(layout);
        var world = new UnitWorld(map);
        world.StartEconomy();
        // Keep one unrelated wanderer. Clear streets and perimeter to isolate
        // the town's indoor batches from ambient movement and blocked doors.
        var survivor = layout.WildZombies
            .Where(spawn => spawn.Type == UnitType.Walker)
            .OrderByDescending(spawn => spawn.Cell.DistanceSquaredTo((Vector2I)world.Buildings[world.BaseId].Origin))
            .First();
        var survivorUnit = world.Units.Values.Single(unit => unit.IsZombie && (Vector2I)unit.Position == survivor.Cell);
        int survivorId = survivorUnit.Id;
        int survivorHealth = survivorUnit.Health;
        foreach (var zombie in world.Units.Values.Where(u => u.IsZombie &&
            u.Id != survivorId).ToArray()) world.Destroy(zombie.Id);
        for (int wave = 1; wave < world.WaveCount; wave++)
        {
            world.RequestWave();
            for (int step = 0; step < 50; step++)
            {
                world.Step();
                Check(world.Wave == wave && world.DoomAssaultSpawned == 0, $"Town joined wave {wave} prematurely");
                Check(!survivorUnit.Assailant && survivorUnit.Health == survivorHealth,
                    $"Wild zombie mobilized before the final wave during wave {wave}");
                foreach (var zombie in world.Units.Values.Where(u => u.Assailant).ToArray()) world.Destroy(zombie.Id);
                if (world.PendingSpawns == 0) break;
            }
            world.Step();
        }

        Check(world.Wave == 10 && world.Phase == DefensePhase.Preparing &&
            !survivorUnit.Assailant && survivorUnit.Health == survivorHealth,
            "Wild zombie mobilized during the ninth wave or final preparation");

        world.RequestWave();
        var counts = new int[Enum.GetValues<UnitType>().Max(t => (int)t) + 1];
        int Count(UnitType type) => counts[(int)type];
        for (int step = 0; step < 1300 && !world.MatchFinished; step++)
        {
            world.Step();
            if (step == 0)
                Check(world.AssaultCount == 201 + world.DoomAssaultSpawned && world.PendingSpawns == 9800 &&
                    world.PendingDoomSpawns is > 0 and < 8000 &&
                    world.PendingDoomSpawns + world.DoomAssaultSpawned == 8000 &&
                    survivorUnit.Assailant && survivorUnit.Health == survivorHealth && survivorUnit.Id == survivorId,
                    "The final wave should open with town residents and the preserved wild walker");
            foreach (var unit in world.Units.Values.Where(u => u.Assailant).ToArray())
            {
                Check(unit.AssaultBaseId == world.BaseId, "An attacker has no route to the headquarters");
                if (unit.Id != survivorId && map.BuildArea.HasPoint((Vector2I)unit.Position))
                    counts[(int)unit.Definition.Type]++;
                if (unit.Id == survivorId) continue;
                world.Destroy(unit.Id);
            }
        }
        Check(world.Phase == DefensePhase.Fighting && survivorUnit.Assailant && world.AssaultCount == 1 &&
            world.DoomAssaultSpawned == 8000 && world.TotalSpawned == 17050 &&
            world.DoomBuildings.All(site => site.Remaining == 0),
            "Clearing the town and perimeter should still wait for the surviving wild attacker");
        world.Destroy(survivorId);
        world.Step();
        Check(world.Phase == DefensePhase.Victory && world.DoomAssaultSpawned == 8000 &&
            world.TotalSpawned == 17050 && world.DoomBuildings.All(site => site.Remaining == 0),
            "Final wave lost town residents or ended before all 8,000 residents were released");
        Check(Count(UnitType.Runner) == 6738 && Count(UnitType.Executive) == 964 && Count(UnitType.Chubby) == 152 &&
            Count(UnitType.Vaulter) == 84 && Count(UnitType.Spitter) == 62,
            "Incorrect resident composition in the large town");
    }

    private static UnitWorld MakeHouseTown(out TestMap map, HordeDifficulty difficulty = HordeDifficulty.Maximum)
    {
        var lot = new DoomLot(DoomKind.House, new Vector2I(30, 30));
        var town = new DoomTownLayout([lot], []);
        var layout = new MapLayout(731, new Terrain[144, 144], MapSites.Empty,
            buildMargin: 8, doomTown: town);
        map = new TestMap(layout);
        var world = new UnitWorld(map);
        world.StartEconomy(difficulty: difficulty);
        return world;
    }

    private static void CheckHitAndReleaseCooldown()
    {
        var world = MakeHouseTown(out _);
        var site = world.DoomBuildings.Single();
        var attacker = world.Spawn(1, new Vector2(27.5f, 30.5f), UnitType.Soldier);
        int zombiesBefore = world.ZombieCount;
        world.Step();
        Check(attacker.TargetId == site.Id && site.Health == site.MaxHealth - 16,
            "A nearby guard did not directly hit and target the town building");
        Check(site.Remaining == site.Capacity - 12 && world.ZombieCount == zombiesBefore + 12 && site.Pending == 4,
            "The direct hit did not release its maximum batch through the twelve available perimeter cells");

        world.Destroy(attacker.Id);
        foreach (var zombie in world.Units.Values.Where(unit => unit.IsZombie).ToArray()) world.Destroy(zombie.Id);
        world.Step();
        Check(site.Remaining == site.Capacity - 16 && world.ZombieCount == zombiesBefore + 4 && site.Pending == 0,
            "The remaining four direct-hit residents did not release on the next step");
        foreach (var zombie in world.Units.Values.Where(unit => unit.IsZombie).ToArray()) world.Destroy(zombie.Id);
        int afterHit = site.Remaining;
        for (int i = 0; i < 46; i++) world.Step();
        world.EmitNoise(-10, site.Center, 12);
        world.Step();
        Check(site.Remaining == afterHit, "Town building released on noise at tick 49 before its cooldown");
        world.EmitNoise(-10, site.Center, 12);
        world.Step();
        Check(site.Remaining == afterHit, "Town building released on noise at tick 50 before its cooldown");
        world.EmitNoise(-10, site.Center, 12);
        world.Step();
        Check(site.Remaining == afterHit - 9,
            "Town building did not release exactly nine residents on noise at tick 51");
    }

    private static void CheckBlockedReleaseRetries()
    {
        var world = MakeHouseTown(out var map);
        var site = world.DoomBuildings.Single();
        int nextWallId = 20000;
        for (int y = -1; y <= site.Size; y++)
        for (int x = -1; x <= site.Size; x++)
        {
            if (x >= 0 && y >= 0 && x < site.Size && y < site.Size) continue;
            var cell = site.Origin + new Vector2I(x, y);
            map.SetBuilding(cell, BuildingDefinition.Wall, nextWallId++, world.Tick);
        }
        int before = world.ZombieCount;
        world.EmitNoise(-7, site.Center, 12);
        world.Step();
        Check(site.Remaining == site.Capacity && world.ZombieCount == before,
            "A fully blocked building released zombies into occupied cells");

        for (int y = -1; y <= site.Size; y++)
        for (int x = -1; x <= site.Size; x++)
        {
            if (x >= 0 && y >= 0 && x < site.Size && y < site.Size) continue;
            map.SetBuilding(site.Origin + new Vector2I(x, y), BuildingDefinition.Wall, 0, world.Tick);
        }
        world.Step();
        Check(site.Remaining == site.Capacity - 9 && world.ZombieCount == before + 9,
            "A blocked batch did not retry as soon as a spawn cell opened");
    }

    private static void CheckFocusedDemolition()
    {
        var world = MakeHouseTown(out var map, HordeDifficulty.Standard);
        var house = world.DoomBuildings.Single();
        var sniper = world.Spawn(1, new Vector2(23.5f, 30.5f), UnitType.Sniper);
        var closer = world.SpawnZombie(new Vector2(28.5f, 30.5f));
        world.Enqueue(new MoveCommand(1, 1, [sniper.Id], house.Center, Kind: UnitOrderKind.AttackMove));
        world.Step();
        Check(sniper.TargetId == house.Id && closer.Health == closer.Definition.MaxHealth,
            "Explicit building attack should take priority over a closer roamer");
        int version = map.TerrainVersion;
        for (int tick = 0; tick < 160 && house.Health > 0; tick++)
        {
            foreach (var zombie in world.Units.Values.Where(u => u.IsZombie).ToArray()) world.Destroy(zombie.Id);
            world.Step();
        }
        Check(house.Health == 0 && house.Remaining == 0 && world.DoomResidents == 0 && world.DoomBuildings.Count == 0 &&
            map.IsWalkable(house.Origin) && map.BuildingAt(house.Origin) == 0 && map.TerrainVersion > version,
            "Standard difficulty should discard stored residents when a house is destroyed");
        world.Step();
        Check(sniper.Destination == null && sniper.TargetId == 0, "Dead target left a stale focus order");
    }

    private static void CheckDemolitionRelease()
    {
        var world = MakeHouseTown(out _, HordeDifficulty.Maximum);
        var house = world.DoomBuildings.Single();
        house.Remaining = 65;
        house.Health = 1;
        world.Spawn(1, new Vector2(27.5f, 30.5f), UnitType.Soldier);
        world.Step();
        Check(house.Health == 0 && world.DoomBuildings.Count == 0 &&
            world.ZombieCount == 16 && world.DoomResidents == 17,
            "The rubble and its perimeter should fit 16 of 33 escapees, including the odd survivor");

        // With the last building gone, the final wave must still count and drain the queue.
        world.PrepareFinalForTest();
        world.RequestWave();
        world.Step();
        Check(world.MobilizedCount == 16 && world.PendingDoomSpawns + world.DoomAssaultSpawned == 17,
            "The final wave lost or double-counted the demolition queue");
        for (int tick = 0; tick < 10; tick++)
        {
            foreach (var zombie in world.Units.Values.Where(unit => unit.IsZombie).ToArray()) world.Destroy(zombie.Id);
            world.Step();
        }
        Check(world.DoomResidents == 0 && world.DoomAssaultSpawned == 17,
            "The collapsed house did not release its remaining residents exactly once");
    }

    private async Task Capture()
    {
        var game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
        game.RulesPath = ProjectSettings.GlobalizePath($"user://doom-town-{Guid.NewGuid():N}.json");
        AddChild(game);
        void Click(string name) =>
            ((Button)game.FindChild(name, true, false)).EmitSignal(Button.SignalName.Pressed);
        Click("Economy");
        ((LineEdit)game.FindChild("MapSeed", true, false)).Text = "731";
        Click("StartRandom");
        Check(game.World.DoomBuildings.Count > 0, "Capture map did not create a town");
        // Give the capture scene sight of the entire town in both projections.
        game.World.Buildings[game.World.BaseId].Definition = EconomyRules.ObserverHeadquarters;
        game.World.Fog?.Update();
        var focus = RandomMapGenerator.GenerateEconomy(731).DoomTown.Area.GetCenter();
        var camera = game.GetNode<MapCamera>("Camera");
        camera.SetProcess(false);
        camera.Zoom = Vector2.One * 0.55f;
        camera.CenterOn(camera.Projection.ToWorld(focus) + Vector2.Down * 135);
        GD.Print($"ZD_DOOM_FOCUS {focus}");
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        Check(image.SavePng("res://.godot/zd-doom-town.png") == Error.Ok, "Could not save Doom Town capture");
        var hall = game.World.DoomBuildings.Single(site => site.Kind == DoomKind.TownHall);
        var ranger = game.World.Units.Values.First(u => u.CanControl(1));
        var point = camera.GetCanvasTransform() * camera.Projection.ToWorld(hall.Center);
        camera._Input(new InputEventMouseMotion { Position = point });
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (camera.Pointer == point)
            Check(game.GetNode<MapHud>("Overlay/Hud").HoveredDoom == hall, "Hover missed the clock tower");
        game.Orders.SelectMembers([ranger.Id]);
        game._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Right, Pressed = true, Position = point });
        game.World.Step();
        Check(ranger.Orders.TryPeek(out var order) && order.Focus == hall, "Right click did not focus the town hall");
        game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
        camera.CenterOn(camera.Projection.ToWorld(focus));
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var top = GetViewport().GetTexture().GetImage();
        Check(!camera.Projection.Isometric && top.SavePng("res://.godot/zd-doom-top.png") == Error.Ok, "Top view failed");
        var view = game.GetNode<BuildingView>("Buildings");
        foreach (var site in game.World.DoomBuildings)
        {
            var corner = camera.Projection.ToWorld(site.Origin) + Vector2.One;
            Check(view.DoomAt(camera.GetCanvasTransform() * corner) == site, $"Missed top-down corner of {site.Kind}");
        }
        game.Orders.Stop();
        game.World.Step();
        point = camera.GetCanvasTransform() * camera.Projection.ToWorld(hall.Center);
        foreach (bool pressed in new[] { true, false })
            game._UnhandledInput(new InputEventMouseButton { ButtonIndex = MouseButton.Left, Pressed = pressed, Position = point });
        game.World.Step();
        Check(ranger.Orders.TryPeek(out var leftOrder) && leftOrder.Focus == hall && game.Orders.Selected.Contains(ranger.Id),
            "Left click did not focus the town hall with the current selection");
        GD.Print("ZD_DOOM_TOWN_CAPTURE .godot/zd-doom-town.png .godot/zd-doom-top.png");
    }
}
