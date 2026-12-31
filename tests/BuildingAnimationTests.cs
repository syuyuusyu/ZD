using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class BuildingAnimationTests : Node
{
    private Main _game;

    public override void _Ready() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        Main game = null;
        try
        {
            bool window = DisplayServer.GetName() != "headless";
            game = GD.Load<PackedScene>("res://scenes/game/Main.tscn").Instantiate<Main>();
            _game = game;
            game.RulesPath = $"user://building-animation-{Guid.NewGuid():N}.json";
            AddChild(game);
            ((Button)game.FindChild("BuildingTrial", true, false)).EmitSignal(Button.SignalName.Pressed);
            game._Input(new InputEventKey { Keycode = Key.F7, Pressed = true });
            game._PhysicsProcess(0.05);

            var world = game.World;
            var view = game.GetNode<BuildingView>("Buildings");
            Check(world.Buildings.Count == 149, $"Expected 149 preview buildings, got {world.Buildings.Count}");
            Check(view.AnimationsEnabled, "Building animations should be enabled by default");
            VerifyTopDownAtlasRegions(view);

            var solarPlant = Find(BuildingKind.Mill);
            var advancedSolarPlant = Find(BuildingKind.AdvancedMill);
            var sawmill = Find(BuildingKind.Sawmill);
            var oilWell = Find(BuildingKind.OilPlatform);
            var powerPlant = Find(BuildingKind.PowerPlant);
            var farm = Find(BuildingKind.Farm);
            var tent = Find(BuildingKind.Tent);
            int solarPlants = Count(BuildingKind.Mill);
            int advancedSolarPlants = Count(BuildingKind.AdvancedMill);
            int sawmills = Count(BuildingKind.Sawmill);
            int oilWells = Count(BuildingKind.OilPlatform);
            foreach (var building in new[] { solarPlant, advancedSolarPlant, sawmill, oilWell, powerPlant, farm, tent })
                CheckLifecyclePredicates(building);

            if (!window)
            {
                GD.Print($"ZD_BUILDING_ANIMATION_OK mode=headless buildings={world.Buildings.Count} " +
                    $"solarPlants={solarPlants} advancedSolarPlants={advancedSolarPlants} sawmills={sawmills} oilWells={oilWells} " +
                    $"otherKinds={Count(BuildingKind.PowerPlant) + Count(BuildingKind.Farm) + Count(BuildingKind.Tent)} " +
                    $"animating={view.AnimationsEnabled}");
                GetTree().Quit(0);
                return;
            }
            GD.Print($"ZD_BUILDING_ANIMATION_ENV godot={Engine.GetVersionInfo()["string"]} os={OS.GetName()} " +
                $"display={DisplayServer.GetName()} viewport={GetViewport().GetVisibleRect().Size} " +
                $"processors={System.Environment.ProcessorCount} gpu={RenderingServer.GetVideoAdapterName()}");

            // Stop automatic simulation. Explicit Step calls below isolate animation phase from rendering.
            game._Input(new InputEventKey { Keycode = Key.P, Pressed = true });
            for (int i = 0; i < 5; i++) await Frame();
            int pausedTick = world.Tick;
            await Frames(4);
            Check(world.Tick == pausedTick, "Developer pause did not hold the world tick");
            float overviewZoom = game.GetNode<MapCamera>("Camera").Zoom.X;

            byte[] staticSolar = await Capture(game, solarPlant);
            byte[] sameTickSolar = await Capture(game, solarPlant);
            Check(staticSolar.AsSpan().SequenceEqual(sameTickSolar),
                "Solar panels changed while the world tick was fixed");
            byte[] staticOil = await Capture(game, oilWell);
            byte[] sameTickOil = await Capture(game, oilWell);
            Check(staticOil.AsSpan().SequenceEqual(sameTickOil),
                "Oil well pixels changed while the world tick was fixed");

            byte[] beforeSolar = await Capture(game, solarPlant);
            Advance(world, 7);
            view.QueueRedraw();
            byte[] afterSolar = await Capture(game, solarPlant);
            Check(!beforeSolar.AsSpan().SequenceEqual(afterSolar), "Solar panels did not track the sun as simulation ticks advanced");
            byte[] beforeAdvancedSolar = await Capture(game, advancedSolarPlant);
            Advance(world, 7);
            view.QueueRedraw();
            byte[] afterAdvancedSolar = await Capture(game, advancedSolarPlant);
            Check(!beforeAdvancedSolar.AsSpan().SequenceEqual(afterAdvancedSolar),
                "Advanced solar panels did not track the sun as simulation ticks advanced");

            Check(overviewZoom <= 0.45f, $"Unexpected default map zoom {overviewZoom:F3}");
            await VerifyOverviewAnimations(game, overviewZoom);

            byte[] beforeOil = await Capture(game, oilWell);
            Advance(world, 7);
            view.QueueRedraw();
            byte[] afterOil = await Capture(game, oilWell);
            Check(!beforeOil.AsSpan().SequenceEqual(afterOil), "Oil well pump did not respond to world ticks");

            oilWell.Powered = false;
            view.QueueRedraw();
            byte[] stoppedPump = await Capture(game, oilWell);
            Advance(world, 9);
            view.QueueRedraw();
            byte[] stillStoppedPump = await Capture(game, oilWell);
            Check(!BuildingView.MachineryRunning(oilWell) &&
                stoppedPump.AsSpan().SequenceEqual(stillStoppedPump),
                "Oil well machinery must freeze when power is lost");
            oilWell.Powered = true;
            Advance(world, 7);
            view.QueueRedraw();
            byte[] restartedPump = await Capture(game, oilWell);
            Check(BuildingView.MachineryRunning(oilWell) &&
                !stillStoppedPump.AsSpan().SequenceEqual(restartedPump),
                "Oil well machinery did not resume after power returned");

            world.SetInstantProduction(false);
            game.Orders.Place(BuildingKind.Wall, new Vector2I(65, 25));
            world.Step();
            var worksite = world.Buildings.Values.Single(building => building.Origin == new Vector2I(65, 25));
            Check(!worksite.Complete && !BuildingView.MachineryRunning(worksite),
                "Construction state was not exposed to the visual layer");
            byte[] workingSite = await Capture(game, worksite);
            Advance(world, 7);
            view.QueueRedraw();
            byte[] advancedSite = await Capture(game, worksite);
            Check(!workingSite.AsSpan().SequenceEqual(advancedSite),
                "Construction progress effects or scaffolding did not respond to ticks");
            worksite.Paused = true;
            byte[] pausedSite = await Capture(game, worksite);
            Advance(world, 9);
            view.QueueRedraw();
            byte[] stillPausedSite = await Capture(game, worksite);
            Check(pausedSite.AsSpan().SequenceEqual(stillPausedSite),
                "Paused construction effects changed while its progress was stopped");
            game.Orders.Manage(BuildAction.Cancel, worksite.Id);
            world.SetInstantProduction(true);
            world.Step();
            await VerifyGate(game);
            await VerifyLookouts(game);
            await VerifyTower(game, view);
            await VerifyProduction(game);
            Check(world.Buildings.Count == 149, "Temporary test structures were not removed");

            view.AnimationsEnabled = false;
            view.QueueRedraw();
            byte[] disabled = await Capture(game, solarPlant);
            Advance(world, 13);
            view.QueueRedraw();
            byte[] stillDisabled = await Capture(game, solarPlant);
            Check(disabled.AsSpan().SequenceEqual(stillDisabled),
                "Disabled building animation changed with simulation ticks");
            view.AnimationsEnabled = true;
            Advance(world, 7);
            view.QueueRedraw();
            byte[] enabledAgain = await Capture(game, solarPlant);
            Check(!stillDisabled.AsSpan().SequenceEqual(enabledAgain),
                "Re-enabling building animation did not resume solar tracking");

            // Verify shared life-cycle states used by industrial and household effects.
            var frozen = world.Tick;
            var baseline = Snapshot(world);
            view.QueueRedraw();
            await Frames(5);
            Check(world.Tick == frozen && Snapshot(world).AsSpan().SequenceEqual(baseline),
                "Rendering building effects changed authoritative world state");

            game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
            await Frames(4);
            Check(!game.GetNode<MapCamera>("Camera").Projection.Isometric, "Top-down projection did not activate");
            byte[] overhead = await Capture(game, advancedSolarPlant);
            Advance(world, 21);
            byte[] tilted = await Capture(game, advancedSolarPlant);
            Check(!overhead.AsSpan().SequenceEqual(tilted), "Top-down solar tracking did not advance");
            await VerifyTopDownBuildingAssets(game);
            string shot = OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith("--animation-shot=", StringComparison.Ordinal));
            await VerifyAdjacentHousing(game, shot?["--animation-shot=".Length..]);
            game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
            await Frames(4);

            if (shot != null)
            {
                string basePath = shot["--animation-shot=".Length..];
                await Capture(game, solarPlant, ShotPath(basePath, "solar-standard-a"));
                Advance(world, 19);
                view.QueueRedraw();
                await Capture(game, solarPlant, ShotPath(basePath, "solar-standard-b"));
                await Capture(game, advancedSolarPlant, ShotPath(basePath, "solar-advanced-a"));
                Advance(world, 23);
                view.QueueRedraw();
                await Capture(game, advancedSolarPlant, ShotPath(basePath, "solar-advanced-b"));
                await Capture(game, oilWell, ShotPath(basePath, "oil-well"));
                foreach (var group in world.Buildings.Values.Where(b => b.Complete).GroupBy(b => b.Definition.Kind))
                    if (group.Key is not (BuildingKind.Mill or BuildingKind.AdvancedMill or BuildingKind.OilPlatform))
                        await Capture(game, group.First(), ShotPath(basePath, group.Key.ToString()));
                game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
                await Frames(4);
                foreach (var group in world.Buildings.Values.Where(b => b.Complete).GroupBy(b => b.Definition.Kind))
                    if (view.SpriteFor(group.Key) is not null)
                        await Capture(game, group.First(), ShotPath(basePath, "topdown-" + group.Key));
                await SaveCampShot(game, ShotPath(basePath, "topdown-camp"));
                game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
                await Frames(4);
                await SaveCampShot(game, ShotPath(basePath, "camp"));
            }

            foreach (var zoom in new[] { game.GetNode<MapCamera>("Camera").MinZoom, 0.55f })
            {
                await BenchmarkFrames(view, 100, zoom, enabled: true);
                await BenchmarkFrames(view, 100, zoom, enabled: false);
            }
            var camera = game.GetNode<MapCamera>("Camera");
            camera.ToggleProjection();
            await BenchmarkFrames(view, 100, camera.MinZoom, enabled: true);
            camera.ToggleProjection();
            await VerifyFortControls(game, shot?["--animation-shot=".Length..]);
            GD.Print($"ZD_BUILDING_ANIMATION_OK mode=window buildings={world.Buildings.Count} " +
                    $"solarPlants={solarPlants} advancedSolarPlants={advancedSolarPlants} sawmills={sawmills} oilWells={oilWells} " +
                $"otherKinds={Count(BuildingKind.PowerPlant) + Count(BuildingKind.Farm) + Count(BuildingKind.Tent)} " +
                $"viewport={GetViewport().GetVisibleRect().Size}");
            // Let the audio server release the last garrison selection reply before shutdown.
            game.QueueFree();
            game = null;
            await Frames(4);
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_BUILDING_ANIMATION_FAILED ", error);
            GetTree().Quit(1);
        }
        finally
        {
            game?.QueueFree();
        }
    }

    private async Task VerifyFortControls(Main game, string prefix)
    {
        var world = game.World;
        var camera = game.GetNode<MapCamera>("Camera");
        void Click(Vector2 point, MouseButton button)
        {
            game._UnhandledInput(new InputEventMouseButton { Position = point, ButtonIndex = button, Pressed = true });
            game._UnhandledInput(new InputEventMouseButton { Position = point, ButtonIndex = button });
        }
        void Step() => game._Input(new InputEventKey { Keycode = Key.Period, Pressed = true });
        async Task Shot(string name)
        {
            await Frames(3);
            if (prefix == null) return;
            using var image = GetViewport().GetTexture().GetImage();
            Check(image.SavePng(ShotPath(prefix, name)) == Error.Ok, $"Could not save {name}");
        }

        world.SetInstantProduction(false);
        game.Orders.Place(BuildingKind.Barracks, new Vector2I(68, 28));
        Step();
        var site = world.Buildings.Values.Single(b => b.Origin == new Vector2I(68, 28));
        byte[] foundation = await Capture(game, site, zoom: 1.8f);
        Advance(world, site.Definition.BuildTicks / 2);
        byte[] halfway = await Capture(game, site, zoom: 1.8f);
        Check(!foundation.AsSpan().SequenceEqual(halfway), "Barracks construction did not change the site");
        byte[] paused = await Capture(game, site, zoom: 1.8f);
        Check(halfway.AsSpan().SequenceEqual(paused), "Construction continued at a frozen tick");
        await Shot("construction");
        game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
        camera.CenterOn(camera.Projection.ToWorld(site.Center));
        await Shot("construction-top");
        byte[] overhead = await Capture(game, site, zoom: 1.8f);
        Advance(world, 7);
        byte[] later = await Capture(game, site, zoom: 1.8f);
        Check(!overhead.AsSpan().SequenceEqual(later), "Overhead construction did not animate");
        game._UnhandledInput(new InputEventKey { Keycode = Key.F1, Pressed = true });
        game.Orders.Manage(BuildAction.Cancel, site.Id);
        world.SetInstantProduction(true);
        game.Orders.Place(BuildingKind.WoodWatchtower, new Vector2I(68, 29));
        Step();
        var tower = Find(BuildingKind.WoodWatchtower);
        camera.CenterOn(camera.Projection.ToWorld(tower.Center) - new Vector2(88, 26));
        await Frames(3);
        Vector2 Screen(Vector2 cell) => game.GetCanvasTransform() * camera.Projection.ToWorld(cell);
        var guard = world.Spawn(1, tower.Center + Vector2.Down * 2);
        Click(Screen(guard.Position) + Vector2.Up * 8 * camera.Zoom.X, MouseButton.Left);
        Check(game.Orders.Selected.Contains(guard.Id), "Could not select defender");
        Click(Screen(tower.Center) + Vector2.Up * 50 * camera.Zoom.X, MouseButton.Right);
        Step();
        Check(guard.GarrisonId == tower.Id, "Right-click on tower did not reserve a place");
        for (int i = 0; i < 80 && !guard.Garrisoned; i++) Step();
        Check(guard.Garrisoned, "Defender never reached the tower");
        world.SetFreeBuild(false);
        tower.Health -= 100;
        Click(Screen(tower.Center), MouseButton.Left);
        Check(game.SelectedBuildings.Contains(tower.Id), "Click on tower did not select the building");
        await Shot("garrison");
        var size = GetViewport().GetVisibleRect().Size;
        Press(Key.R);
        Step();
        Check(tower.Health == tower.Definition.MaxHealth, "R did not repair the selected tower");
        tower.Health -= 100;
        Click(HudTests.DeckPoint(size, 1173, 110), MouseButton.Left);
        Step();
        Check(tower.Health == tower.Definition.MaxHealth, "HUD repair slot 107 did not repair the selected tower");
        Click(Screen(tower.Center), MouseButton.Left);
        Click(HudTests.Cell(size, 0), MouseButton.Left);
        Check(game.Orders.Selected.Contains(guard.Id), "HUD garrison slot 108 did not select the tower crew");
        Click(Screen(tower.Center), MouseButton.Left);
        world.SetFreeBuild(true);
        game._UnhandledInput(new InputEventKey { Keycode = Key.G, Pressed = true });
        Check(game.Orders.Selected.Contains(guard.Id), "G did not select tower crew");
        Click(Screen(tower.Center + Vector2.Down * 2), MouseButton.Right);
        Step();
        Check(guard.GarrisonId == 0 && guard.Destination.HasValue, "Right-click did not withdraw the crew");
        world.Destroy(guard.Id);
        game.Orders.Manage(BuildAction.Demolish, tower.Id);
        Step();

        void Press(Key key) => game._UnhandledInput(new InputEventKey { Keycode = key, Pressed = true });
        // Exercise the actual defense menu and build on the now vacant tower tile.
        world.SetFreeBuild(false);
        world.SetInstantProduction(false);
        var before = world.Economy(1);
        Press(Key.B);
        Press(Key.Key6);
        Press(Key.Key6);
        await Shot("stone-menu");
        Press(Key.R);
        Press(Key.R);
        Press(Key.R);
        Click(Screen(tower.Center), MouseButton.Left);
        Step();
        Press(Key.B);
        var gate = Find(BuildingKind.StoneGate);
        var after = world.Economy(1);
        Check(gate.Origin == tower.Origin && gate.Definition.Direction == GateDirection.DiagonalUp &&
            before.Gold - after.Gold == 60 && before.Stone - after.Stone == 9,
            "Stone gate menu, rotation or placement cost failed");
        Advance(world, gate.Definition.BuildTicks / 2 - gate.ProgressTicks);
        await Shot("stone-building");
        Check(!gate.Complete, "Stone gate completed early");
        Advance(world, 20 * UnitWorld.TicksPerSecond - gate.ProgressTicks);
        Check(gate.Complete && gate.Health == 1200, "Stone gate did not finish in 20 seconds");
        await Shot("stone-closed");
        var walker = world.Spawn(1, gate.Center + Vector2.Up);
        Advance(world, 5);
        await Shot("stone-open");
        Click(Screen(walker.Position) + Vector2.Up * 8 * camera.Zoom.X, MouseButton.Left);
        Check(game.Orders.Selected.Contains(walker.Id), "Could not select the soldier beside the gate");
        var goal = gate.Center + Vector2.Down * 2;
        Click(Screen(goal), MouseButton.Right);
        bool crossed = false;
        for (int i = 0; i < 100; i++)
        {
            Step();
            if ((Vector2I)walker.Position == gate.Origin) crossed = true;
            if (!walker.Destination.HasValue) break;
        }
        Check(crossed && walker.Position.DistanceTo(goal) < 0.1f, "Soldier did not walk through stone gate");
        world.Destroy(walker.Id);
        Advance(world, 5);
        Press(Key.F1);
        camera.CenterOn(camera.Projection.ToWorld(gate.Center));
        await Shot("stone-top");
        Press(Key.F1);
        game.Orders.Manage(BuildAction.Demolish, gate.Id);
        Step();
        GD.Print("ZD_STONE_GATE_CONTROLS_OK");
        GD.Print("ZD_FORT_CONTROLS_OK");
    }

    private Building Find(BuildingKind kind) =>
        _game.World.Buildings.Values.First(building => building.Definition.Kind == kind);

    private int Count(BuildingKind kind) =>
        _game.World.Buildings.Values.Count(building => building.Definition.Kind == kind);

    private async Task VerifyOverviewAnimations(Main game, float zoom)
    {
        BuildingKind[] kinds =
        [
            BuildingKind.Headquarters, BuildingKind.Tent, BuildingKind.Cottage, BuildingKind.StoneHouse,
            BuildingKind.Mill, BuildingKind.AdvancedMill, BuildingKind.Sawmill, BuildingKind.Quarry,
            BuildingKind.AdvancedQuarry, BuildingKind.OilPlatform, BuildingKind.PowerPlant, BuildingKind.Foundry,
            BuildingKind.EngineeringCenter, BuildingKind.Workshop, BuildingKind.StoneWorkshop, BuildingKind.Barracks,
            BuildingKind.Market, BuildingKind.Bank, BuildingKind.Warehouse, BuildingKind.Hunter, BuildingKind.Fisher,
            BuildingKind.Farm, BuildingKind.AdvancedFarm, BuildingKind.Relay
        ];
        var camera = game.GetNode<MapCamera>("Camera");
        foreach (var kind in kinds)
        {
            var building = Find(kind);
            byte[] baseline = await Capture(game, building, zoom: zoom);
            bool changed = false;
            foreach (int step in new[] { 7, 11, 13, 17 })
            {
                Advance(game.World, step);
                byte[] next = await Capture(game, building, zoom: zoom);
                if (!baseline.AsSpan().SequenceEqual(next)) changed = true;
                if (changed) break;
            }
            Check(changed, $"{kind} had no visible animation at default map zoom {zoom:F3}");
        }
        GD.Print($"ZD_BUILDING_ANIMATION_OVERVIEW_OK kinds={kinds.Length} zoom={zoom:F3}");
        camera.QueueRedraw();
    }

    private async Task VerifyTopDownBuildingAssets(Main game)
    {
        var camera = game.GetNode<MapCamera>("Camera");
        Check(!camera.Projection.Isometric, "Top-down artwork check requires the overhead projection");
        var sample = Find(BuildingKind.Headquarters);
        byte[] first = await Capture(game, sample);
        byte[] repeated = await Capture(game, sample);
        Check(first.AsSpan().SequenceEqual(repeated), "Top-down building artwork changed at a fixed tick");
        GD.Print($"ZD_BUILDING_ART_TOPDOWN_OK sample={sample.Definition.Kind}");
    }

    private static void VerifyTopDownAtlasRegions(BuildingView view)
    {
        BuildingKind[] kinds =
        [
            BuildingKind.Headquarters, BuildingKind.Tent, BuildingKind.Cottage, BuildingKind.StoneHouse,
            BuildingKind.Mill, BuildingKind.AdvancedMill, BuildingKind.Sawmill, BuildingKind.Quarry,
            BuildingKind.AdvancedQuarry, BuildingKind.OilPlatform, BuildingKind.PowerPlant, BuildingKind.Foundry,
            BuildingKind.EngineeringCenter, BuildingKind.Workshop, BuildingKind.StoneWorkshop, BuildingKind.Barracks,
            BuildingKind.Market, BuildingKind.Bank, BuildingKind.Warehouse, BuildingKind.Hunter, BuildingKind.Fisher,
            BuildingKind.Farm, BuildingKind.AdvancedFarm, BuildingKind.Relay, BuildingKind.Tower,
            BuildingKind.LookoutTower, BuildingKind.RadarTower, BuildingKind.CrystalPalace, BuildingKind.ImmortalsAcademy,
            BuildingKind.VictoryMemorial, BuildingKind.SolarAirship, BuildingKind.AtlasConverter,
            BuildingKind.WoodenTrap, BuildingKind.IronTrap
        ];
        var regions = new System.Collections.Generic.HashSet<(Texture2D, Rect2)>();
        foreach (var kind in kinds)
        {
            var top = view.TopSpriteFor(kind);
            var iso = view.SpriteFor(kind);
            Check(top is AtlasTexture, $"Missing top-down atlas artwork for {kind}");
            var atlas = (AtlasTexture)top;
            Check(atlas.Atlas is not null, $"Top-down atlas texture is missing for {kind}");
            Rect2 region = atlas.Region;
            Vector2 atlasSize = atlas.Atlas.GetSize();
            Check(region.Size.X > 0 && region.Size.Y > 0 && region.Position.X >= 0 && region.Position.Y >= 0 &&
                region.End.X <= atlasSize.X && region.End.Y <= atlasSize.Y,
                $"Invalid top-down atlas region for {kind}: {region}");
            Check(regions.Add((atlas.Atlas, region)), $"Duplicate top-down atlas region for {kind}: {region}");
            Check(iso is not null && !ReferenceEquals(top, iso),
                $"Top-down artwork must differ from isometric artwork for {kind}");
        }
        GD.Print($"ZD_BUILDING_ATLAS_TOPDOWN_OK kinds={kinds.Length}");
    }

    private async Task VerifyAdjacentHousing(Main game, string prefix)
    {
        var homes = game.World.Buildings.Values.Where(building =>
            building.Complete && building.Definition.Kind == BuildingKind.Tent).ToArray();
        var first = homes.FirstOrDefault(building => homes.Any(other =>
            other.Origin == building.Origin + Vector2I.Right * building.Definition.Size));
        Check(first is not null, "Building trial has no horizontally adjacent completed homes");
        var camera = game.GetNode<MapCamera>("Camera");
        var center = first.Center + Vector2.Right * (first.Definition.Size * 0.5f);
        camera.Zoom = Vector2.One * 1.4f;
        camera.CenterOn(camera.Projection.ToWorld(center + new Vector2(4, 1)));
        game.GetNode<BuildingView>("Buildings").QueueRedraw();
        await Frame();
        using var image = GetViewport().GetTexture().GetImage();
        var scale = (Vector2)image.GetSize() / GetViewport().GetVisibleRect().Size;
        float Brightness(Vector2 position)
        {
            var pixel = (game.GetCanvasTransform() * camera.Projection.ToWorld(position)) * scale;
            return image.GetPixelv((Vector2I)pixel).Luminance;
        }
        // Sample the shared edge away from roof ridges and market markers.
        for (int i = -2; i <= 2; i++)
        {
            var seam = center + Vector2.Down * (i * 0.12f);
            float roof = Mathf.Min(Brightness(seam + Vector2.Left * 0.5f), Brightness(seam + Vector2.Right * 0.5f));
            Check(Brightness(seam) + 0.1f < roof, $"Missing boundary between adjacent tents at {seam}");
        }
        if (prefix != null)
            Check(image.SavePng(ShotPath(prefix, "topdown-adjacent-housing")) == Error.Ok, "Could not save adjacent housing");
        GD.Print("ZD_BUILDING_ADJACENT_ROOFS_OK");
    }

    private async Task VerifyGate(Main game)
    {
        var world = game.World;
        game.Orders.Place(BuildingKind.WoodGate, new Vector2I(70, 30));
        world.Step();
        var gate = Find(BuildingKind.WoodGate);
        byte[] closed = await Capture(game, gate);
        var soldier = world.Spawn(1, gate.Center + Vector2.Up);
        Advance(world, 5);
        await Capture(game, gate);
        world.Destroy(soldier.Id);
        // Remove the soldier at the same tick so only the gate's pixels differ.
        byte[] open = await Capture(game, gate);
        Advance(world, 5);
        byte[] closedAgain = await Capture(game, gate);
        Check(!closed.AsSpan().SequenceEqual(open) && closed.AsSpan().SequenceEqual(closedAgain),
            "Gate must open near a defender and close after departure");
        game.Orders.Manage(BuildAction.Demolish, gate.Id);
        world.Step();
        byte[] debris = await Capture(game, gate);
        Advance(world, 10);
        byte[] cleared = await Capture(game, gate);
        Advance(world, 2);
        byte[] stable = await Capture(game, gate);
        Check(!debris.AsSpan().SequenceEqual(cleared) && cleared.AsSpan().SequenceEqual(stable),
            "Demolition debris must fade and clear");
    }

    private async Task VerifyLookouts(Main game)
    {
        var world = game.World;
        var camera = game.GetNode<MapCamera>("Camera");
        foreach (var kind in new[] { BuildingKind.WoodWatchtower, BuildingKind.StoneWatchtower })
        {
            game.Orders.Place(kind, new Vector2I(67, 26));
            world.Step();
            var lookout = Find(kind);
            for (int projection = 0; projection < 2; projection++)
            {
                var first = await Capture(game, lookout);
                var paused = await Capture(game, lookout);
                Advance(world, 9);
                var moving = await Capture(game, lookout);
                Check(first.AsSpan().SequenceEqual(paused) && !first.AsSpan().SequenceEqual(moving),
                    $"{kind} animation should advance only with simulation ticks, projection {projection}");
                camera.ToggleProjection();
            }
            game.Orders.Manage(BuildAction.Demolish, lookout.Id);
            Advance(world, 12);
        }
    }

    private async Task VerifyTower(Main game, BuildingView view)
    {
        var world = game.World;
        var units = game.GetNode<UnitView>("Units");
        var tower = Find(BuildingKind.Tower);
        units.Visible = false;
        byte[] idle = await Capture(game, tower);
        var target = world.SpawnZombie(new Vector2(69.5f, 44.5f));
        world.Step();
        Check(world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == tower.Id),
            "Expected a tower shot in the northern lane");
        units.CaptureEvents(view);
        world.Destroy(target.Id);
        byte[] firing = await Capture(game, tower);
        Advance(world, 4);
        byte[] aimed = await Capture(game, tower);
        Check(!idle.AsSpan().SequenceEqual(aimed) && !firing.AsSpan().SequenceEqual(aimed),
            "Tower should aim at its last target and recover from recoil");
        units.Visible = true;
    }

    private async Task VerifyProduction(Main game)
    {
        var barracks = Find(BuildingKind.Barracks);
        byte[] idle = await Capture(game, barracks);
        barracks.Jobs.Add(Product.Ranger);
        byte[] training = await Capture(game, barracks);
        barracks.Jobs.Clear();
        byte[] done = await Capture(game, barracks);
        Check(!idle.AsSpan().SequenceEqual(training) && idle.AsSpan().SequenceEqual(done),
            "Training effects must track the active queue at the same simulation tick");
    }

    private static void CheckLifecyclePredicates(Building building)
    {
        Check(BuildingView.MachineryRunning(building), $"{building.Definition.Kind} should run in its baseline state");
        building.Powered = false;
        Check(!BuildingView.MachineryRunning(building), $"{building.Definition.Kind} ran while unpowered");
        building.Powered = true;
        building.Paused = true;
        Check(!BuildingView.MachineryRunning(building), $"{building.Definition.Kind} ran while paused");
        building.Paused = false;
        building.Infected = true;
        Check(!BuildingView.MachineryRunning(building), $"{building.Definition.Kind} ran while infected");
        building.Infected = false;
        building.UpgradeTicks = 0;
        Check(!BuildingView.MachineryRunning(building), $"{building.Definition.Kind} ran while upgrading");
        building.UpgradeTicks = -1;
        int completed = building.ProgressTicks;
        building.ProgressTicks = building.Definition.BuildTicks - 1;
        Check(!BuildingView.MachineryRunning(building), $"{building.Definition.Kind} ran before construction completed");
        building.ProgressTicks = completed;
        Check(BuildingView.MachineryRunning(building), $"{building.Definition.Kind} did not resume after construction");
    }

    private async Task<byte[]> Capture(Main game, Building building, string savePath = null, float? zoom = null)
    {
        var camera = game.GetNode<MapCamera>("Camera");
        camera.Zoom = Vector2.One * (zoom ?? (savePath == null ? 0.9f : 1.65f));
        camera.CenterOn(camera.Projection.ToWorld(building.Center) +
            Vector2.Up * (camera.Projection.Isometric && building.Complete ? 66 : 0));
        _game.GetNode<BuildingView>("Buildings").QueueRedraw();
        await Frame();
        using var image = GetViewport().GetTexture().GetImage();
        Vector2 scale = new(image.GetWidth() / GetViewport().GetVisibleRect().Size.X,
            image.GetHeight() / GetViewport().GetVisibleRect().Size.Y);
        var projection = camera.Projection;
        var transform = game.GetCanvasTransform();
        Vector2[] corners =
        [
            projection.ToWorld(building.Origin),
            projection.ToWorld(building.Origin + new Vector2(building.Definition.Size, 0)),
            projection.ToWorld(building.Origin + Vector2.One * building.Definition.Size),
            projection.ToWorld(building.Origin + new Vector2(0, building.Definition.Size))
        ];
        Vector2 topLeft;
        Vector2 bottomRight;
        if (building.Complete && projection.Isometric)
        {
            var kind = building.Definition.Kind;
            var sprite = _game.GetNode<BuildingView>("Buildings").SpriteFor(kind);
            if (sprite != null)
            {
                float scaleFactor = EconomyRules.IsHousing(kind) || kind is BuildingKind.Mill or BuildingKind.AdvancedMill ? 0.8f : 1f;
                Vector2 anchor = corners[2].Lerp(corners[0], (1 - scaleFactor) / 2);
                Vector2 size = BuildingView.SpriteSize(kind, sprite);
                topLeft = transform * (anchor - new Vector2(size.X / 2, size.Y));
                bottomRight = transform * (anchor + new Vector2(size.X / 2, 8));
            }
            else (topLeft, bottomRight) = Bounds(corners.Select(point => transform * point));
        }
        else
        {
            (topLeft, bottomRight) = Bounds(corners.Select(point => transform * point));
            topLeft -= new Vector2(8, 34);
            bottomRight += new Vector2(8, 8);
        }
        Vector2 pad = savePath == null ? new(5, 5) : new(25, 38);
        Vector2 start = (topLeft - pad) * scale;
        Vector2 end = (bottomRight + pad) * scale;
        var rect = new Rect2I((Vector2I)start, (Vector2I)(end - start))
            .Intersection(new Rect2I(0, 0, image.GetWidth(), image.GetHeight()));
        using var crop = image.GetRegion(rect);
        if (savePath != null)
        {
            crop.SavePng(savePath);
            GD.Print($"ZD_BUILDING_ANIMATION_SHOT kind={building.Definition.Kind} path={savePath}");
        }
        return crop.GetData().AsSpan().ToArray();
    }

    private async Task SaveCampShot(Main game, string path)
    {
        var camera = game.GetNode<MapCamera>("Camera");
        camera.Zoom = Vector2.One * camera.MinZoom;
        camera.CenterOn(camera.Projection.ToWorld(new Vector2(64, 64)));
        _game.GetNode<BuildingView>("Buildings").QueueRedraw();
        await Frame();
        using var image = GetViewport().GetTexture().GetImage();
        image.SavePng(path);
        GD.Print($"ZD_BUILDING_ANIMATION_SHOT kind=camp zoom={camera.Zoom.X:F2} path={path}");
    }

    private static (Vector2 TopLeft, Vector2 BottomRight) Bounds(System.Collections.Generic.IEnumerable<Vector2> points)
    {
        Vector2[] values = points.ToArray();
        Vector2 min = values.Aggregate(new Vector2(float.PositiveInfinity, float.PositiveInfinity), (p, v) => p.Min(v));
        Vector2 max = values.Aggregate(new Vector2(float.NegativeInfinity, float.NegativeInfinity), (p, v) => p.Max(v));
        return (min, max);
    }

    private static string ShotPath(string basePath, string suffix)
    {
        string path = basePath + "-" + suffix + ".png";
        if (path.StartsWith(".godot/", StringComparison.OrdinalIgnoreCase))
            path = "res://" + path;
        else if (!path.StartsWith("res://", StringComparison.Ordinal) && !path.StartsWith("user://", StringComparison.Ordinal))
            path = "res://.godot/" + path;
        return ProjectSettings.GlobalizePath(path);
    }

    private async Task BenchmarkFrames(BuildingView view, int count, float zoom, bool enabled)
    {
        var camera = _game.GetNode<MapCamera>("Camera");
        camera.Zoom = Vector2.One * zoom;
        camera.CenterOn(camera.Projection.ToWorld(new Vector2(64, 64)));
        view.AnimationsEnabled = enabled;
        view.QueueRedraw();
        await Frames(20);
        var intervals = new double[count];
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        int gc = GC.CollectionCount(0);
        long last = Stopwatch.GetTimestamp();
        for (int i = 0; i < intervals.Length; i++)
        {
            _game.World.Step();
            view.QueueRedraw();
            await Frame();
            long now = Stopwatch.GetTimestamp();
            intervals[i] = Stopwatch.GetElapsedTime(last, now).TotalMilliseconds;
            last = now;
        }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        int collections = GC.CollectionCount(0) - gc;
        Array.Sort(intervals);
        double p95 = intervals[(int)Math.Ceiling(intervals.Length * 0.95) - 1];
        GD.Print($"ZD_BUILDING_ANIMATION_FRAMES isometric={camera.Projection.Isometric} enabled={enabled} count={count} zoom={camera.Zoom.X:F2} " +
            $"avgMs={intervals.Average():F3} p95Ms={p95:F3} maxMs={intervals[^1]:F3} allocKiB={bytes / 1024.0:F1} gc={collections}");
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await Frame();
    }

    private SignalAwaiter Frame() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static void Advance(UnitWorld world, int ticks)
    {
        for (int i = 0; i < ticks; i++) world.Step();
    }

    private static byte[] Snapshot(UnitWorld world)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        world.WriteSnapshot(writer);
        return stream.ToArray();
    }

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }
}
