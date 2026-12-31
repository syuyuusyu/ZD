using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class BuildingView : Node2D
{
    private UnitWorld _world;
    private MapCamera _camera;
    private BuildingDefinition _preview;
    private Vector2I? _origin;
    private bool _valid;
    private int _selectedId;
    private IReadOnlySet<int> _groupSelection;
    private int _lastTick;
    private Transform2D _canvas;
    private bool _isometric;
    public int LocalPlayer { get; set; }
    internal bool ShowAllHealth { get; set; }
    internal Vector2I[] OilSites { get; set; } = TestMap.OilDeposits.ToArray();

    private readonly Color _ink = new("233638"), _stone = new("778984");
    private readonly Color _light = new("b9c6a8"), _shade = new("4a605d");
    private readonly Color _roof = new("405e57"), _trim = new("d0b879");
    private readonly Color _steel = new("34494b"), _glass = new("75c5bd");
    private readonly Color _foundationEdge = new("211c19"), _foundationTrim = new("d3bb8caa");
    private float _rimWidth;

    private readonly Texture2D _wheat = GD.Load<Texture2D>("res://assets/terrain/wheat.png");
    private readonly Texture2D _advancedWheat = GD.Load<Texture2D>("res://assets/terrain/advanced-wheat.png");
    private readonly Texture2D _wheatTop = GD.Load<Texture2D>("res://assets/terrain/wheat-top.png");
    private readonly Texture2D _advancedWheatTop = GD.Load<Texture2D>("res://assets/terrain/advanced-wheat-top.png");

    private readonly Dictionary<BuildingKind, Texture2D> _sprites = new()
    {
        [BuildingKind.Wall] = GD.Load<Texture2D>("res://assets/buildings/wood-wall.png"),
        [BuildingKind.StoneWall] = GD.Load<Texture2D>("res://assets/buildings/stone-wall-1x1.png"),
        [BuildingKind.WoodGate] = GD.Load<Texture2D>("res://assets/buildings/wooden-gate-1x3.png"),
        [BuildingKind.StoneGate] = GD.Load<Texture2D>("res://assets/buildings/stone-gate-1x3.png"),
        [BuildingKind.WoodWatchtower] = GD.Load<Texture2D>("res://assets/buildings/watchtower.png"),
        [BuildingKind.StoneWatchtower] = GD.Load<Texture2D>("res://assets/buildings/stone-watchtower.png"),
        [BuildingKind.WoodenTrap] = DefenseArt(MapHud.IconRegion(nameof(BuildingKind.WoodenTrap))),
        [BuildingKind.IronTrap] = DefenseArt(MapHud.IconRegion(nameof(BuildingKind.IronTrap))),
        [BuildingKind.LookoutTower] = DefenseArt(new Rect2(384, 384, 128, 128)),
        [BuildingKind.RadarTower] = DefenseArt(new Rect2(512, 384, 128, 128)),
        [BuildingKind.Tower] = GD.Load<Texture2D>("res://assets/buildings/defense-tower-v2.png"),
        [BuildingKind.Tent] = GD.Load<Texture2D>("res://assets/buildings/tent.png"),
        [BuildingKind.Cottage] = GD.Load<Texture2D>("res://assets/buildings/wooden-house.png"),
        [BuildingKind.StoneHouse] = GD.Load<Texture2D>("res://assets/buildings/stone-house.png"),
        [BuildingKind.AdvancedMill] = GD.Load<Texture2D>("res://assets/buildings/advanced-solar-power-station.png"),
        [BuildingKind.Relay] = GD.Load<Texture2D>("res://assets/buildings/relay-tower.png"),
        [BuildingKind.Farm] = GD.Load<Texture2D>("res://assets/buildings/farm.png"),
        [BuildingKind.AdvancedFarm] = GD.Load<Texture2D>("res://assets/buildings/advanced-farm.png"),
        [BuildingKind.Market] = GD.Load<Texture2D>("res://assets/buildings/market.png"),
        [BuildingKind.Bank] = GD.Load<Texture2D>("res://assets/buildings/bank.png"),
        [BuildingKind.Warehouse] = GD.Load<Texture2D>("res://assets/buildings/warehouse.png"),
        [BuildingKind.Workshop] = GD.Load<Texture2D>("res://assets/buildings/wood-workshop.png"),
        [BuildingKind.StoneWorkshop] = GD.Load<Texture2D>("res://assets/buildings/stone-workshop.png"),
        [BuildingKind.Foundry] = GD.Load<Texture2D>("res://assets/buildings/steel-foundry.png"),
        [BuildingKind.EngineeringCenter] = GD.Load<Texture2D>("res://assets/buildings/engineering-center.png"),
        [BuildingKind.PowerPlant] = GD.Load<Texture2D>("res://assets/buildings/power-plant.png"),
        [BuildingKind.Quarry] = GD.Load<Texture2D>("res://assets/buildings/quarry.png"),
        [BuildingKind.Sawmill] = GD.Load<Texture2D>("res://assets/buildings/logging-camp.png"),
        [BuildingKind.Hunter] = GD.Load<Texture2D>("res://assets/buildings/hunters-hut.png"),
        [BuildingKind.Fisher] = GD.Load<Texture2D>("res://assets/buildings/pump-house.png"),
        [BuildingKind.OilPlatform] = GD.Load<Texture2D>("res://assets/buildings/oil-well.png"),
        [BuildingKind.AdvancedQuarry] = GD.Load<Texture2D>("res://assets/buildings/advanced-quarry.png"),
        [BuildingKind.Mill] = GD.Load<Texture2D>("res://assets/buildings/solar-power-station.png"),
        [BuildingKind.Barracks] = GD.Load<Texture2D>("res://assets/buildings/barracks.png"),
        [BuildingKind.Headquarters] = GD.Load<Texture2D>("res://assets/buildings/headquarters.png")
    };

    private static Texture2D DefenseArt(Rect2 region) => new AtlasTexture
    {
        Atlas = GD.Load<Texture2D>("res://assets/hud/command-deck.png"),
        Region = region
    };

    internal static readonly Dictionary<BuildingKind, Texture2D> WonderArt = new()
    {
        [BuildingKind.CrystalPalace] = GD.Load<Texture2D>("res://assets/buildings/crystal-palace.png"),
        [BuildingKind.ImmortalsAcademy] = GD.Load<Texture2D>("res://assets/buildings/immortals-academy.png"),
        [BuildingKind.VictoryMemorial] = GD.Load<Texture2D>("res://assets/buildings/victory-memorial.png"),
        [BuildingKind.SolarAirship] = GD.Load<Texture2D>("res://assets/buildings/solar-airship.png"),
        [BuildingKind.AtlasConverter] = GD.Load<Texture2D>("res://assets/buildings/atlas-converter.png"),
    };

    internal Texture2D SpriteFor(BuildingKind kind) =>
        _sprites.GetValueOrDefault(kind) ?? WonderArt.GetValueOrDefault(kind);

    private Dictionary<BuildingKind, Texture2D> _topSprites;

    internal Texture2D TopSpriteFor(BuildingKind kind) =>
        (_topSprites ??= LoadTopSprites()).GetValueOrDefault(kind);

    private static Dictionary<BuildingKind, Texture2D> LoadTopSprites()
    {
        var sprites = new Dictionary<BuildingKind, Texture2D>();
        AddSheet("settlement-top", [
            BuildingKind.Tent, BuildingKind.Cottage, BuildingKind.StoneHouse, BuildingKind.Headquarters,
            BuildingKind.Hunter, BuildingKind.Fisher, BuildingKind.Farm, BuildingKind.AdvancedFarm,
            BuildingKind.Sawmill, BuildingKind.Quarry, BuildingKind.AdvancedQuarry, BuildingKind.OilPlatform,
            BuildingKind.Warehouse, BuildingKind.Market, BuildingKind.Bank, BuildingKind.Barracks
        ]);
        AddSheet("industry-top", [
            BuildingKind.Workshop, BuildingKind.StoneWorkshop, BuildingKind.Foundry, BuildingKind.EngineeringCenter,
            BuildingKind.PowerPlant, BuildingKind.Relay, BuildingKind.LookoutTower, BuildingKind.RadarTower,
            BuildingKind.CrystalPalace, BuildingKind.ImmortalsAcademy, BuildingKind.VictoryMemorial, BuildingKind.SolarAirship,
            BuildingKind.AtlasConverter, BuildingKind.Mill, BuildingKind.AdvancedMill, BuildingKind.Tower
        ]);
        var traps = GD.Load<Texture2D>("res://assets/buildings/traps-top.svg");
        sprites.Add(BuildingKind.WoodenTrap, new AtlasTexture { Atlas = traps, Region = new Rect2(0, 0, 256, 256) });
        sprites.Add(BuildingKind.IronTrap, new AtlasTexture { Atlas = traps, Region = new Rect2(256, 0, 256, 256) });
        return sprites;

        void AddSheet(string name, BuildingKind[] kinds)
        {
            var sheet = GD.Load<Texture2D>($"res://assets/buildings/{name}.png");
            Vector2 tile = sheet.GetSize() / 4;
            for (int i = 0; i < kinds.Length; i++)
                sprites.Add(kinds[i], new AtlasTexture
                {
                    Atlas = sheet,
                    Region = new Rect2(new Vector2(i % 4, i / 4) * tile, tile).Grow(-3),
                    FilterClip = true
                });
        }
    }

    internal static Vector2 SpriteSize(BuildingKind kind, Texture2D sprite) => kind switch
    {
        BuildingKind.Wall or BuildingKind.StoneWall => new(64, 32 + WallRise),
        BuildingKind.WoodGate or BuildingKind.StoneGate => new(192, 96 + WallRise),
        BuildingKind.WoodWatchtower or BuildingKind.StoneWatchtower => new(64, 104),
        BuildingKind.LookoutTower or BuildingKind.RadarTower => new(108, 108),
        BuildingKind.WoodenTrap or BuildingKind.IronTrap => new(44, 31),
        BuildingKind.Tower => new(128, 128),
        BuildingKind.Mill or BuildingKind.AdvancedMill => new Vector2(1050, 1000) * (102.4f / 1050),
        BuildingKind.VictoryMemorial => sprite.GetSize() * (256f / 1134),
        _ when EconomyRules.IsWonder(kind) => sprite.GetSize() * (64f * EconomyRules.Building(kind).Definition.Size / sprite.GetWidth()),
        _ => sprite.GetSize() * ((EconomyRules.IsHousing(kind) ? 0.8f : 1f) / 3f)
    };

    public void Setup(UnitWorld world, MapCamera camera)
    {
        _world = world;
        _camera = camera;
        if (world.EconomyEnabled && world.MapExtent != TestMap.Size)
        {
            var deposits = new List<Vector2I>();
            for (int y = 0; y < world.MapExtent; y++)
            for (int x = 0; x < world.MapExtent; x++)
            {
                var cell = new Vector2I(x, y);
                if (world.TerrainAt(cell) == Terrain.Oil && world.HarvestAt(BuildingKind.OilPlatform, cell).Oil > 0)
                    deposits.Add(cell);
            }
            OilSites = deposits.ToArray();
        }
        ResetSiteEffects();
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        world.BuildResolved += (_, result) =>
        {
            if (result == CommandResult.Success) QueueRedraw();
        };
        QueueRedraw();
    }

    public void Preview(BuildingDefinition definition, Vector2I? origin, bool valid, int selectedId = 0, Rect2? selectionBox = null)
    {
        _selectionBox = selectionBox;
        if (_preview == definition && _origin == origin && _valid == valid && _selectedId == selectedId) return;
        _selectedId = selectedId;
        _preview = definition;
        _origin = origin;
        _valid = valid;
        QueueRedraw();
    }

    internal void SetGroupSelection(IReadOnlySet<int> ids)
    {
        _groupSelection = ids;
        QueueRedraw();
    }

    public override void _Process(double delta)
    {
        UpdateAirshipFade((float)delta);
        // Even the last building disappearing needs one redraw to clear the old canvas commands.
        if (_world != null && (_isometric != _camera.Projection.Isometric ||
            _lastTick != _world.Tick || _canvas != GetCanvasTransform()))
            QueueRedraw();
    }

    public override void _Draw()
    {
        if (_world == null || _camera == null) return;
        _isometric = _camera.Projection.Isometric;
        if (!_isometric) _rimWidth = Mathf.Clamp(0.55f / _camera.Zoom.X, 1, 2);
        _lastTick = _world.Tick;
        _canvas = GetCanvasTransform();
        var inverse = _canvas.AffineInverse();
        var viewport = GetViewportRect();
        var a = inverse * viewport.Position;
        var end = inverse * viewport.End;
        var visible = new Rect2(a, end - a).Abs().Grow(_isometric ? 256 : 160);
        bool detail = AnimationsEnabled && _camera.Zoom.X >= 0.45f;
        float healthPixel = ShowAllHealth ? Mathf.Max(1f, 0.75f / _camera.Zoom.X) : 1f;
        if (AnimationsEnabled) UpdateSiteEffects();
        else ResetSiteEffects();
        _airshipBounds = default;
        Vector2I? bankHighlight = null, victoryHighlight = null;
        if (_world.EconomyEnabled)
        {
            DrawCrops(visible);
            if (_preview != null)
            {
                DrawPowerCoverage(visible, null);
                if (_preview.Kind == BuildingKind.OilPlatform)
                {
                    foreach (var deposit in OilSites)
                    {
                        if (_world.HarvestAt(BuildingKind.OilPlatform, deposit).Oil == 0) continue;
                        var patch = Footprint(deposit, _preview.Size);
                        Polygon(patch, new Color("b382f156"));
                        Outline(patch, new Color("ebc5ff"), 3);
                    }
                }
                if (_origin is Vector2I site && !_preview.IsWall && _preview.Kind != BuildingKind.Relay &&
                    !_preview.IsGate && !_preview.IsWatchtower && !_preview.IsTrap)
                {
                    DrawPowerFootprint(site, _preview.Size);
                    if (_preview.Kind == BuildingKind.Warehouse) DrawWarehouseRange(site);
                    else if (_preview.Kind == BuildingKind.Market) DrawMarketRange(site);
                    else if (_preview.Kind == BuildingKind.VictoryMemorial)
                    {
                        DrawTaxRange(UnitWorld.VictoryBounds(site, _world.MapExtent), true);
                        victoryHighlight = site;
                    }
                    else if (_preview.Kind == BuildingKind.Bank)
                    {
                        DrawBankRange(site, true);
                        bankHighlight = site;
                    }
                    else DrawCollectionRange(_preview.Kind, site, _preview.Size, 0);
                }
                if (_valid && _origin is Vector2I buildingSite)
                {
                    DrawFoodOcclusion(buildingSite, _preview);
                }
            }
            else if (_world.Buildings.TryGetValue(_selectedId, out var selected))
            {
                if (selected.Definition.Kind == BuildingKind.Warehouse)
                    DrawWarehouseRange(selected.Origin, selected.Complete && selected.Powered && !selected.Infected);
                else if (selected.Definition.Kind == BuildingKind.Market)
                    DrawMarketRange(selected.Origin, selected.Complete && selected.Powered && !selected.Infected);
                else if (selected.Definition.Kind == BuildingKind.VictoryMemorial)
                {
                    bool active = UnitWorld.Operating(selected);
                    DrawTaxRange(UnitWorld.VictoryBounds(selected.Origin, _world.MapExtent), active);
                    if (active) victoryHighlight = selected.Origin;
                }
                else if (selected.Definition.Kind == BuildingKind.Bank)
                {
                    bool active = selected.Complete && selected.Powered && !selected.Infected;
                    DrawBankRange(selected.Origin, active);
                    if (active) bankHighlight = selected.Origin;
                }
                else DrawCollectionRange(selected.Definition.Kind, selected.Origin, selected.Definition.Size, selected.Id);
                if (selected.Complete && !selected.Infected && selected.Powered && PowerGridRules.IsSource(selected.Definition.Kind))
                    DrawPowerCoverage(visible, selected);
            }
        }
        DrawDoomTown(visible);
        foreach (var b in _world.Buildings.Values.OrderBy(b => b.Origin.X + b.Origin.Y + b.Definition.Size * 2)
                     .ThenBy(b => b.Id))
        {
            var center = _camera.Projection.ToWorld(b.Center);
            // The airship can remain visible when the winches are below the viewport.
            if (!visible.HasPoint(center) && !(b.Definition.Kind == BuildingKind.SolarAirship &&
                _isometric && visible.HasPoint(center + Vector2.Up * 256))) continue;
            var corners = Footprint(b.Origin, b.Definition.Size);
            Vector2[][] gateCells = b.Definition.IsGate ? GateCells(b.Definition, b.Origin) : null;
            bool constructionStopped = !b.Complete && (b.Paused || !b.Powered);
            bool groupSelected = _groupSelection?.Contains(b.Id) == true;
            int clock = AnimationsEnabled ? RememberBuilding(b) : 0;
            if (b.Clearing)
            {
                var reservation = constructionStopped ? new Color("e3a465") : new Color("9bdd82");
                if (!_isometric) DrawTopFootprint(corners, gateCells);
                if (gateCells == null)
                {
                    Polygon(corners, new Color(reservation.R, reservation.G, reservation.B, 0.16f));
                    Outline(corners, new Color(reservation.R, reservation.G, reservation.B, 0.65f), 1.5f);
                }
                else DrawGateTiles(gateCells, reservation, false);
                if (b.Id == _selectedId || groupSelected) DrawSelection(corners, gateCells);
                continue;
            }
            var kind = b.Definition.Kind;
            float progress = (float)b.ProgressTicks / b.Definition.BuildTicks;
            if (b.Complete && b.Definition.IsWall)
                DrawWall(corners, kind);
            else if (b.Complete && b.Definition.IsWatchtower)
                DrawLookout(b, corners, clock);
            else if (b.Complete && kind is BuildingKind.LookoutTower or BuildingKind.RadarTower)
                DrawReconTower(kind, corners, clock, UnitWorld.Operating(b));
            else if (b.Complete && b.Definition.IsGate)
            {
                if (!_isometric) DrawGateTiles(gateCells, new Color("503b2b"), false);
                GateStructure(b.Definition, gateCells, opening: AnimationsEnabled ? _seenBuildings[b.Id].Opening : 0);
            }
            else if (b.Complete && kind == BuildingKind.Tower)
                DrawBallista(b, corners, clock);
            else if (b.Complete && _isometric && EconomyRules.IsWonder(kind))
                DrawWonder(b, corners, clock);
            else if (!_isometric && TopSpriteFor(kind) is { } roof)
            {
                var rect = new Rect2(corners[0], corners[2] - corners[0]);
                if (!b.Complete)
                {
                    Scaffold(corners, progress);
                    DrawConstructionSprite(roof, rect.Grow(-3), progress);
                }
                else if (kind is BuildingKind.Mill or BuildingKind.AdvancedMill)
                {
                    float angle = Mathf.Tau * (clock % Motions[kind].Period) / Motions[kind].Period;
                    DrawSolarTop(b, center, angle);
                }
                else
                {
                    bool running = (MachineryRunning(b) || b.Upgrading) &&
                        (kind != BuildingKind.AtlasConverter || _world.AtlasHasFeedstock(b));
                    DrawTextureRect(roof, rect, false, running ? Colors.White : new Color(0.7f, 0.73f, 0.78f));
                }
            }
            else if (!b.Definition.IsWall && !b.Definition.IsGate && !b.Definition.IsWatchtower &&
                _isometric && SpriteFor(kind) is { } sprite)
            {
                if (!b.Complete) Scaffold(corners, progress);
                // Keep the same clearance after housing and solar upgrades.
                float scale = EconomyRules.IsHousing(kind) || kind is BuildingKind.Mill or BuildingKind.AdvancedMill
                    ? 0.8f : 1f;
                float margin = (1f - scale) / 2f;
                var pad = scale == 1f ? corners : Inset(corners, margin, 1f - margin);
                DrawSetTransform(new Vector2(3, 1) * b.Definition.Size * scale);
                Polygon(pad, new Color("241a184d"));
                DrawSetTransform(Vector2.Zero);
                // The base's front tip is at bottom center.
                Vector2 size = SpriteSize(kind, sprite);
                var rect = new Rect2(pad[2] - new Vector2(size.X / 2, size.Y), size);
                if (b.Complete) DrawAnimatedSprite(b, sprite, rect, detail, clock);
                else DrawConstructionSprite(sprite, rect, progress);
            }
            else
            {
                if (gateCells == null)
                {
                    Polygon(corners, new Color("203a3380"));
                    Outline(corners, _ink, 1.5f);
                }
                else DrawGateTiles(gateCells, new Color("203a3380"), true);
                if (!b.Complete)
                {
                    if (gateCells == null) Scaffold(corners, progress);
                    else foreach (var tile in gateCells) Scaffold(tile, progress);
                }
                else switch (kind)
                {
                    case BuildingKind.Headquarters: Headquarters(corners); break;
                    case BuildingKind.Wall: Wall(corners); break;
                    case BuildingKind.Tower: Tower(corners, b); break;
                    case BuildingKind.Relay: RelayStructure(corners); break;
                    case BuildingKind.Warehouse: Warehouse(corners); break;
                    case BuildingKind.Market: Market(corners); break;
                    case BuildingKind.StoneWorkshop: StoneWorkshop(corners); break;
                    case BuildingKind.Bank: Bank(corners); break;
                    default: EconomyStructure(corners, b, clock); break;
                }
            }

            if (!_isometric && !b.Definition.IsTrap) DrawTopFootprint(corners, gateCells);
            if (!b.Complete || b.Upgrading)
                DrawConstructionWork(corners, b.Upgrading ? b.UpgradeTicks : b.ProgressTicks, detail);
            if (AnimationsEnabled)
            {
                if (!_isometric && MachineryRunning(b)) DrawRoofEffects(b, corners, clock);
                DrawSiteEffects(b, corners, detail);
            }
            bool installingObserver = kind == BuildingKind.Headquarters && b.Jobs.Contains(Product.Observer);
            if (!_isometric && (installingObserver || b.HasObserver))
                DrawObserverTop(At(corners, 0.5f, 0.5f), b.HasObserver, clock);
            if (installingObserver || b.Upgrading)
            {
                float fraction = installingObserver
                    ? (float)b.WorkTicks / EconomyRules.Item(Product.Observer).Ticks
                    : (float)b.UpgradeTicks / EconomyRules.Building(EconomyRules.UpgradeTarget(kind).Value).Definition.BuildTicks;
                var start = At(corners, 0.5f, 0.5f) - new Vector2(18, 8);
                DrawRect(new Rect2(start, new Vector2(36, 5)), _ink);
                DrawRect(new Rect2(start + Vector2.One, new Vector2(34 * fraction, 3)),
                    b.Powered && !b.Infected ? new Color("70d8ea") : new Color("e3a465"));
            }
            if (ShowAllHealth || !b.Complete || b.Health < b.Definition.MaxHealth)
            {
                float width = Math.Min(42, Math.Max(24, (corners[1] - corners[3]).Length() * 0.45f));
                Vector2 pos = At(corners, _isometric ? 0.88f : 0.5f, 0.88f) + new Vector2(-width / 2, 3);
                float pixel = b.Complete ? healthPixel : 1f;
                DrawRect(new Rect2(pos, new Vector2(width, 5 * pixel)), _ink);
                float value = b.Complete ? (float)b.Health / b.Definition.MaxHealth : progress;
                DrawRect(new Rect2(pos + Vector2.One * pixel, new Vector2((width - 2 * pixel) * value, 3 * pixel)),
                    constructionStopped ? new Color("e3a465") : new Color("9bdd82"));
                if (constructionStopped)
                {
                    DrawLine(pos + new Vector2(width + 3, 0), pos + new Vector2(width + 3, 5), _trim, 2);
                    DrawLine(pos + new Vector2(width + 7, 0), pos + new Vector2(width + 7, 5), _trim, 2);
                }
            }
            if (LocalPlayer != 0)
            {
                Color owner = b.OwnerId == LocalPlayer ? new Color("4ca3eb") : new Color("f0a45e");
                if (gateCells == null) Outline(corners, owner with { A = 0.9f }, 2.5f);
                else foreach (var tile in gateCells) Outline(tile, owner with { A = 0.9f }, 2.5f);
            }
            if (_world.EconomyEnabled && !b.Definition.IsWall && !b.Powered)
                Outline(corners, new Color("ff786c"), 2.2f);
            if (_world.EconomyEnabled && EconomyRules.IsHousing(b.Definition.Kind) &&
                _world.HasMarketBonus(b.OwnerId, b.Origin))
            {
                Vector2 marker = At(corners, 0.79f, 0.2f) + Vector2.Up * Height(6);
                DrawCircle(marker, 5, new Color("2a4438"));
                DrawCircle(marker, 3.5f, new Color("7df0ae"));
            }
            if ((bankHighlight is Vector2I bank && _world.BankCoversTent(bank, b, _preview != null)) ||
                (victoryHighlight is Vector2I monument && UnitWorld.VictoryCoversHome(monument, b)))
            {
                Vector2 marker = At(corners, 0.21f, 0.2f) + Vector2.Up * Height(6);
                DrawCircle(marker, 5, new Color("574321"));
                DrawCircle(marker, 3.5f, new Color("ffe08a"));
            }
            if (b.Id == _selectedId || groupSelected) DrawSelection(corners, gateCells);
            if (b.Infected)
            {
                Polygon(Inset(corners, 0.18f, 0.82f), new Color("8d405a88"));
                Vector2 mark = At(corners, 0.5f, 0.5f) + Vector2.Up * Height(18);
                DrawCircle(mark, 7, new Color("351d28"));
                DrawLine(mark + new Vector2(-3, -3), mark + new Vector2(3, 3), new Color("ff7894"), 2.5f);
                DrawLine(mark + new Vector2(3, -3), mark + new Vector2(-3, 3), new Color("ff7894"), 2.5f);
            }
        }

        if (AnimationsEnabled) DrawRubble(visible);
        if (_preview != null && _origin is Vector2I origin)
        {
            var corners = Footprint(origin, _preview.Size);
            Color tint = _valid ? new Color("81ed8e") : new Color("ff6659");
            if (_preview.IsGate)
            {
                var cells = GateCells(_preview, origin);
                DrawGateTiles(cells, new Color(tint.R, tint.G, tint.B, 0.32f), false);
                foreach (var tile in cells) Outline(tile, tint, 2.5f);
                GateStructure(_preview, cells, tint);
            }
            else if (_isometric && _preview.Kind is BuildingKind.LookoutTower or BuildingKind.RadarTower)
                DrawReconTower(_preview.Kind, corners, _world.Tick, _valid);
            else if (_preview.IsTrap)
            {
                var kind = _preview.Kind;
                var sprite = _isometric ? SpriteFor(kind) : TopSpriteFor(kind);
                var size = _isometric ? SpriteSize(kind, sprite) : corners[2] - corners[0];
                var start = _isometric ? corners[2] - new Vector2(size.X / 2, size.Y) : corners[0];
                Polygon(corners, tint with { A = 0.3f });
                DrawTextureRect(sprite, new Rect2(start, size), false, tint with { A = 0.86f });
                Outline(corners, tint, 2);
            }
            else
            {
                Polygon(corners, new Color(tint.R, tint.G, tint.B, 0.32f));
                Outline(corners, tint, 2.5f);
                for (int i = 0; i < 4; i++) DrawCircle(corners[i], 2.5f, tint);
            }
        }
    }

    private void DrawTopFootprint(Vector2[] corners, Vector2[][] gateCells)
    {
        if (gateCells == null) DrawTopBorder(new Rect2(corners[0], corners[2] - corners[0]));
        else foreach (var tile in gateCells) DrawTopBorder(new Rect2(tile[0], tile[2] - tile[0]));
    }

    private void DrawTopBorder(Rect2 rect)
    {
        // Keep both strokes inside the occupied cells, even when adjacent roofs touch.
        DrawRect(rect.Grow(-_rimWidth), _foundationEdge, false, _rimWidth * 2);
        DrawRect(rect.Grow(-2.5f * _rimWidth), _foundationTrim, false, _rimWidth);
    }

    private void DrawSelection(Vector2[] corners, Vector2[][] gateCells)
    {
        Color selected = new("d5f675");
        if (gateCells == null) Outline(corners, selected, 2.5f);
        else foreach (var tile in gateCells) Outline(tile, selected, 2.5f);
    }

    internal static IEnumerable<Vector2I> CropCells(UnitWorld world, Building farm)
    {
        if (!UnitWorld.Operating(farm)) yield break;
        var bounds = ResourceCollection.Bounds(farm.Definition.Kind, farm.Origin, world.MapExtent);
        for (int y = bounds.Position.Y; y < bounds.End.Y; y++)
        for (int x = bounds.Position.X; x < bounds.End.X; x++)
        {
            var cell = new Vector2I(x, y);
            if (world.IsFarmGrass(farm.Origin, cell)) yield return cell;
        }
    }

    private void DrawCrops(Rect2 visible)
    {
        var p = _camera.Projection;
        var dx = p.ToWorld(Vector2.Right);
        var dy = p.ToWorld(Vector2.Down);
        var tile = new Vector2[4];
        var uv = new Vector2[4];
        foreach (var farm in _world.Buildings.Values)
        {
            var kind = farm.Definition.Kind;
            if (!ResourceCollection.IsFarm(kind) || !visible.HasPoint(p.ToWorld(farm.Center))) continue;
            bool advanced = kind == BuildingKind.AdvancedFarm;
            var texture = _isometric ? (advanced ? _advancedWheat : _wheat)
                                     : (advanced ? _advancedWheatTop : _wheatTop);
            // Sample one continuous field, clipping each plot to its exact projected cell.
            // Keep the full texture scale even when the map edge clips the harvest bounds.
            var size = (dx.Abs() + dy.Abs()) * ResourceCollection.Width(kind);
            var offset = p.ToWorld(farm.Center) - size / 2;
            bool wind = AnimationsEnabled && MachineryRunning(farm);
            float phase = (_world.Tick % 80) * (Mathf.Tau / 80);
            foreach (var cell in CropCells(_world, farm))
            {
                tile[0] = p.ToWorld(cell);
                tile[1] = tile[0] + dx;
                tile[2] = tile[1] + dy;
                tile[3] = tile[0] + dy;
                for (int i = 0; i < 4; i++)
                {
                    uv[i] = (tile[i] - offset) / size;
                    // Adjacent plots share vertex displacement. Keep harvest boundaries fixed.
                    if (wind) uv[i].X += 0.011f * Mathf.Sin(uv[i].X * Mathf.Pi) *
                        Mathf.Sin(tile[i].X * 0.023f + tile[i].Y * 0.015f - phase);
                }
                DrawColoredPolygon(tile, Colors.White, uv, texture);
            }
        }
    }

    private void DrawCollectionRange(BuildingKind kind, Vector2I origin, int size, int ignoredCollectorId)
    {
        var bounds = ResourceCollection.Bounds(kind, origin, _world.MapExtent);
        if (!bounds.HasArea()) return;
        bool boosted = _world.HasWarehouseBonus(kind, origin);
        for (int y = bounds.Position.Y; y < bounds.End.Y; y++)
        for (int x = bounds.Position.X; x < bounds.End.X; x++)
        {
            var cell = new Vector2I(x, y);
            var terrain = _world.TerrainAt(cell);
            bool insideFootprint = x >= origin.X && y >= origin.Y && x < origin.X + size && y < origin.Y + size;
            bool source = kind switch
            {
                BuildingKind.Sawmill => !insideFootprint && terrain == Terrain.Forest,
                BuildingKind.Hunter => _world.IsHunterSource(origin, cell),
                BuildingKind.Fisher => !insideFootprint && terrain == Terrain.Water,
                BuildingKind.Quarry or BuildingKind.AdvancedQuarry => !insideFootprint && terrain is (Terrain.Stone or Terrain.Iron or Terrain.Gold),
                BuildingKind.Farm or BuildingKind.AdvancedFarm => _world.IsFarmGrass(origin, cell),
                _ => false
            };
            int collectorId = _world.CollectorAt(kind, cell);
            bool conflict = collectorId != 0 && collectorId != ignoredCollectorId;
            bool warehouseBonus = source && boosted;
            var fill = conflict ? new Color("ff66596b") : warehouseBonus ? new Color("61e69c78") :
                source ? new Color("c8ef6760") : new Color("b3d4be30");
            var tile = Footprint(cell, 1);
            Polygon(tile, fill);
            if (conflict || source) Outline(tile, conflict ? new Color("ff7a69b0") :
                warehouseBonus ? new Color("8bffc7a0") : new Color("d7f87890"), 1.2f);
        }
        var p = _camera.Projection;
        Outline([p.ToWorld(bounds.Position), p.ToWorld(new(bounds.End.X, bounds.Position.Y)),
            p.ToWorld(bounds.End), p.ToWorld(new(bounds.Position.X, bounds.End.Y))], new Color("e6f8c8ce"), 1.6f);
    }

    private void DrawWarehouseRange(Vector2I origin, bool active = true)
    {
        var bounds = UnitWorld.WarehouseBounds(origin, _world.MapExtent);
        if (!bounds.HasArea()) return;
        var p = _camera.Projection;
        Vector2[] area = [p.ToWorld(bounds.Position), p.ToWorld(new(bounds.End.X, bounds.Position.Y)),
            p.ToWorld(bounds.End), p.ToWorld(new(bounds.Position.X, bounds.End.Y))];
        Polygon(area, active ? new Color("65e7a832") : new Color("524d4d38"));
        Outline(area, active ? new Color("75ffc0df") : new Color("8f929287"), 2f);
    }

    private void DrawMarketRange(Vector2I origin, bool active = true)
    {
        var bounds = UnitWorld.MarketBounds(origin, _world.MapExtent);
        if (!bounds.HasArea()) return;
        var p = _camera.Projection;
        Vector2[] area = [p.ToWorld(bounds.Position), p.ToWorld(new(bounds.End.X, bounds.Position.Y)),
            p.ToWorld(bounds.End), p.ToWorld(new(bounds.Position.X, bounds.End.Y))];
        Polygon(area, active ? new Color("5376c77c") : new Color("49393932"));
        Outline(area, active ? new Color("8df0a6d9") : new Color("888d8985"), 1.8f);
    }

    private void DrawBankRange(Vector2I origin, bool active)
    {
        DrawTaxRange(UnitWorld.BankBounds(origin, _world.MapExtent), active);
        foreach (var home in _world.Buildings.Values)
        {
            if (!EconomyRules.IsHousing(home.Definition.Kind) || home.OwnerId is < 1 or > 2 ||
                !_world.HasBankBonus(home.OwnerId, home.Origin)) continue;
            var homeBounds = Footprint(home.Origin, home.Definition.Size);
            Vector2 marker = At(homeBounds, 0.5f, 0.5f) + Vector2.Up * Height(8);
            DrawCircle(marker, 4, new Color("172526"));
            DrawCircle(marker, 2.5f, new Color("ffe08a"));
        }
    }

    private void DrawTaxRange(Rect2I bounds, bool active)
    {
        if (!bounds.HasArea()) return;
        var p = _camera.Projection;
        Vector2[] area = [p.ToWorld(bounds.Position), p.ToWorld(new(bounds.End.X, bounds.Position.Y)),
            p.ToWorld(bounds.End), p.ToWorld(new(bounds.Position.X, bounds.End.Y))];
        Polygon(area, active ? new Color("f6bc483a") : new Color("49393932"));
        Outline(area, active ? new Color("ffdf85e0") : new Color("888d8985"), 1.8f);
    }

    private void DrawFoodOcclusion(Vector2I origin, BuildingDefinition definition)
    {
        for (int i = 0; i < definition.CellCount; i++)
        {
            var cell = definition.CellAt(origin, i);
            // One tile may contribute less than a whole food unit. The HUD rounds the total loss.
            int hunterId = _world.CollectorAt(BuildingKind.Hunter, cell);
            if (_world.FarmFoodLost(cell, 1) == 0 &&
                (hunterId == 0 || !_world.IsHunterSource(_world.Buildings[hunterId].Origin, cell))) continue;
            var tile = Footprint(cell, 1);
            Polygon(tile, new Color("ff6659a0"));
            Outline(tile, new Color("ff8a70c0"), 1.4f);
        }
    }

    private void DrawPowerFootprint(Vector2I origin, int size)
    {
        for (int y = 0; y < size; y++)
        for (int x = 0; x < size; x++)
        {
            var cell = origin + new Vector2I(x, y);
            if ((uint)cell.X >= _world.MapExtent || (uint)cell.Y >= _world.MapExtent) continue;
            var tile = Footprint(cell, 1);
            bool powered = _world.IsPowered(cell);
            Polygon(tile, powered ? new Color("62d8e548") : new Color("ff756d55"));
            Outline(tile, powered ? new Color("9ff4df80") : new Color("ff928890"), 1.2f);
        }
    }

    // Draw each covered cell once, regardless of the number of overlapping sources.
    // Restrict the scan to the camera and combine adjacent cells into horizontal strips.
    private void DrawPowerCoverage(Rect2 visible, Building selected)
    {
        var projection = _camera.Projection;
        var tl = projection.ToLogical(visible.Position);
        var br = projection.ToLogical(visible.End);
        var bl = projection.ToLogical(new(visible.Position.X, visible.End.Y));
        var tr = projection.ToLogical(new(visible.End.X, visible.Position.Y));
        var min = ((Vector2I)tl.Min(tr).Min(bl).Min(br).Floor()).Max(Vector2I.Zero);
        var max = ((Vector2I)tl.Max(tr).Max(bl).Max(br).Ceil()).Min(Vector2I.One * _world.MapExtent);
        var rules = _world.Rules.PowerGrid;
        bool extending = _preview?.Kind is BuildingKind.Relay or BuildingKind.SolarAirship && _origin.HasValue;
        var origin = _origin.GetValueOrDefault();
        bool connected = extending;
        if (extending)
            for (int i = 0; i < _preview.CellCount && connected; i++)
                connected = _world.IsPowered(_preview.CellAt(origin, i));
        Color coverage = new("42d9f347"), extension = new("b9f26b66"), offline = new("ff756d48");
        Color Tint(Vector2I cell)
        {
            if (selected != null)
                return rules.Covers(selected.Definition.Kind, selected.Origin, cell, _world.MapExtent) ? coverage : default;
            if (_world.IsPowered(cell)) return coverage;
            if (!extending || !rules.Covers(_preview.Kind, origin, cell, _world.MapExtent)) return default;
            if (!connected) return offline;
            return _valid ? extension : default;
        }

        for (int y = min.Y; y < max.Y; y++)
        {
            Color active = default;
            int start = min.X;
            for (int x = min.X; x <= max.X; x++)
            {
                Color next = x < max.X ? Tint(new(x, y)) : default;
                if (next == active) continue;
                if (active.A > 0)
                    Polygon([projection.ToWorld(new(start, y)), projection.ToWorld(new(x, y)),
                        projection.ToWorld(new(x, y + 1)), projection.ToWorld(new(start, y + 1))], active);
                active = next;
                start = x;
            }
        }
    }

    private void Cottage(Vector2[] c, bool fishing)
    {
        // The fishing hut leaves a short strip of deck for the rod and float.
        var hut = Inset(c, 0.16f, fishing ? 0.72f : 0.84f);
        Block(hut, 12, _trim, new Color("af8657"), new Color("705039"));
        var eaves = Inset(hut, -0.07f, 1.07f);
        for (int i = 0; i < 4; i++) eaves[i] += Vector2.Up * Height(12);
        var ridgeA = At(eaves, 0.5f, 0) + Vector2.Up * Height(8);
        var ridgeB = At(eaves, 0.5f, 1) + Vector2.Up * Height(8);
        Polygon([eaves[3], ridgeB, eaves[2]], _trim);
        Polygon([eaves[0], ridgeA, ridgeB, eaves[3]], fishing ? new Color("81b7e2") : new Color("b86e42"));
        Polygon([ridgeA, eaves[1], eaves[2], ridgeB], fishing ? new Color("325680") : new Color("84402d"));
        DrawLine(eaves[3], ridgeB, _ink, 1.3f, true);
        DrawLine(ridgeB, eaves[2], _ink, 1.3f, true);
        DrawLine(ridgeA, ridgeB, fishing ? _light : _trim, 1.7f, true);
        DrawLine(At(hut, 0.5f, 1), At(hut, 0.5f, 1) + Vector2.Up * Height(9), _ink, 4);
        if (!fishing) return;
        var rod = At(c, 0.86f, 0.45f);
        var tip = rod + new Vector2(8, -Height(18));
        DrawLine(rod, tip, _ink, 2, true);
        DrawLine(tip, tip + Vector2.Down * 10, _light, 1, true);
        DrawCircle(tip + Vector2.Down * 10, 2, new Color("ff8351"));
    }

    private Vector2[][] GateCells(BuildingDefinition definition, Vector2I origin)
    {
        var cells = new Vector2[definition.CellCount][];
        for (int i = 0; i < cells.Length; i++) cells[i] = Footprint(definition.CellAt(origin, i), 1);
        return cells;
    }

    private void DrawGateTiles(Vector2[][] cells, Color color, bool outline)
    {
        foreach (var tile in cells)
        {
            Polygon(tile, new Color(color.R, color.G, color.B, color.A * 0.42f));
            if (outline) Outline(tile, new Color("233638"), 1.2f);
        }
    }

    private void EconomyStructure(Vector2[] c, Building building, int clock)
    {
        var kind = building.Definition.Kind;
        float angle = Motions.TryGetValue(kind, out var motion)
            ? Mathf.Tau * (clock % motion.Period) / motion.Period : 0;
        var pad = Inset(c, 0.08f, 0.92f);
        Block(pad, 3, new Color("9b8962"), new Color("66543d"), new Color("746047"));
        var body = Inset(c, 0.19f, 0.81f);
        if (kind is BuildingKind.Mill or BuildingKind.AdvancedMill)
        {
            DrawSolarTop(building, At(c, 0.5f, 0.5f), angle);
            return;
        }
        if (kind is BuildingKind.Hunter or BuildingKind.Fisher)
        {
            Cottage(c, kind == BuildingKind.Fisher);
            return;
        }
        if (kind == BuildingKind.Cottage)
        {
            Cottage(c, false);
            return;
        }
        if (kind == BuildingKind.StoneHouse)
        {
            var house = Inset(c, 0.12f, 0.88f);
            Block(house, 17, new Color("aeb4b1"), new Color("606666"), new Color("777c78"));
            var roofCap = Inset(house, 0.08f, 0.92f);
            for (int i = 0; i < 4; i++) roofCap[i] += Vector2.Up * Height(17);
            Block(roofCap, 6, new Color("74827e"), new Color("4e5a58"), new Color("626d68"));
            DrawRect(new Rect2(At(house, 0.42f, 0.58f) + Vector2.Up * Height(8), new Vector2(10, 11)), new Color("b6d4ce"));
            return;
        }
        if (kind == BuildingKind.OilPlatform)
        {
            var deck = Inset(c, 0.1f, 0.9f);
            Block(deck, 5, new Color("4d5652"), new Color("303a39"), new Color("3d4845"));
            Vector2 pivot = At(c, 0.5f, 0.5f) + Vector2.Up * Height(15);
            float tilt = 0.39f * Mathf.Sin(angle);
            Vector2 left = pivot + new Vector2(-18, 7).Rotated(tilt);
            Vector2 right = pivot + new Vector2(15, -8).Rotated(tilt);
            DrawLine(left, right, new Color("303a39"), 5, true);
            DrawLine(left + Vector2.Up * 2, right + Vector2.Up * 2, new Color("d3aa54"), 2.5f, true);
            DrawLine(right, pivot + new Vector2(13, 15), _steel, 3, true);
            DrawLine(left, pivot + new Vector2(-8, 16), _steel, 3, true);
            return;
        }
        if (kind is BuildingKind.PowerPlant or BuildingKind.Foundry or BuildingKind.EngineeringCenter)
        {
            var industrial = Inset(c, 0.1f, 0.9f);
            Block(industrial, 19, kind == BuildingKind.EngineeringCenter ? new Color("597782") : new Color("72746e"),
                new Color("3b4647"), new Color("4e5957"));
            var industrialRoof = Inset(industrial, 0.12f, 0.88f);
            for (int i = 0; i < 4; i++) industrialRoof[i] += Vector2.Up * Height(19);
            Block(industrialRoof, 4, kind == BuildingKind.Foundry ? new Color("a35f3f") : new Color("87918b"),
                new Color("4d4f4b"), new Color("646a64"));
            Vector2 Deck(float x, float y) => At(industrialRoof, x, y) + Vector2.Up * Height(4);
            if (kind == BuildingKind.EngineeringCenter)
            {
                for (int i = 0; i < 3; i++)
                {
                    float y = 0.2f + i * 0.3f;
                    DrawLine(Deck(0.12f, y), Deck(0.88f, y), _ink, 9);
                    DrawLine(Deck(0.16f, y), Deck(0.84f, y), _glass, 5);
                }
                var gear = Deck(0.5f, 0.5f);
                for (int i = 0; i < 4; i++)
                {
                    var axis = Vector2.Right.Rotated(angle + i * Mathf.Pi / 4) * 16;
                    DrawLine(gear - axis, gear + axis, _steel, 6);
                }
                DrawCircle(gear, 12, _steel);
                DrawCircle(gear, 7, _ink);
                DrawCircle(gear, 4, _trim);
            }
            else
            {
                bool furnace = kind == BuildingKind.Foundry;
                var glow = furnace ? new Color("ffa14a") : new Color("81e8c5");
                glow.A = 0.81f + 0.19f * Mathf.Cos(angle);
                for (int i = 0; i < (furnace ? 3 : 2); i++)
                {
                    var foot = Deck(0.18f + i * 0.31f, 0.2f);
                    var cap = foot + Vector2.Up * (furnace ? 27 : 20);
                    DrawLine(foot, cap, _ink, 12);
                    DrawLine(foot, cap, _steel, 9);
                    DrawCircle(cap, 6, _ink);
                    DrawCircle(cap, 3, glow);
                }
                for (int i = 0; i < 5; i++)
                {
                    float x = 0.14f + i * 0.18f;
                    DrawLine(Deck(x, 0.52f), Deck(x, 0.87f), _ink, 9);
                    DrawLine(Deck(x, 0.56f), Deck(x, 0.83f), glow, 4);
                }
            }
            return;
        }
        if (ResourceCollection.IsFarm(kind))
        {
            for (int row = 0; row < 5; row++)
            {
                float t = 0.18f + row * 0.16f;
                DrawLine(At(c, 0.15f, t), At(c, 0.85f, t), new Color("635135"), 8);
                for (int col = 0; col < 7; col++)
                    DrawLine(At(c, 0.2f + col * 0.1f, t - 0.035f), At(c, 0.2f + col * 0.1f, t + 0.035f),
                        row % 2 == 0 ? new Color("b8ce62") : new Color("e4c061"), 5);
            }
            if (kind == BuildingKind.AdvancedFarm)
            {
                Outline(Inset(c, 0.1f, 0.9f), _steel, 3);
                for (int col = 0; col < 3; col++)
                {
                    float x = 0.2f + 0.3f * col;
                    DrawLine(At(c, x, 0.1f), At(c, x, 0.9f), _glass, 2);
                    DrawCircle(At(c, x, 0.5f), 3, _light);
                }
            }
            return;
        }
        if (kind == BuildingKind.Tent)
        {
            // Canvas ridge and a dark opening on the near gable.
            var ridge = Vector2.Up * Height(23);
            var a = At(body, 0.5f, 0) + ridge;
            var b = At(body, 0.5f, 1) + ridge;
            Polygon([body[0], a, b, body[3]], new Color("bba47a"));
            Polygon([a, body[1], body[2], b], new Color("8e744e"));
            Polygon([body[3], b, body[2]], new Color("d8bb83"));
            Polygon([At(body, 0.32f, 1), b.Lerp(At(body, 0.5f, 1), 0.27f), At(body, 0.68f, 1)], _ink);
            DrawLine(a, b, new Color("f2dfb5"), 2);
            DrawLine(body[3], b, _ink, 1.4f);
            DrawLine(body[2], b, _ink, 1.4f);
            return;
        }

        Color roof = kind switch
        {
            BuildingKind.Barracks => new Color("984e3c"), BuildingKind.Workshop => _roof,
            BuildingKind.AdvancedQuarry => _steel,
            BuildingKind.Quarry => _stone, _ => new Color("856b49")
        };
        float height = kind is BuildingKind.Quarry or BuildingKind.AdvancedQuarry ? 8 : 18;
        Block(body, height, roof, new Color("70543d"), new Color("554638"));
        Vector2 Top(float x, float y) => At(body, x, y) + Vector2.Up * Height(height);
        var center = Top(0.5f, 0.5f);
        if (kind is BuildingKind.Barracks or BuildingKind.Workshop)
        {
            DrawLine(Top(0.1f, 0.5f), Top(0.9f, 0.5f), _trim, 3);
            DrawLine(Top(0.1f, 0.1f), Top(0.9f, 0.1f), _ink, 2);
            for (int i = 0; i < 3; i++)
            {
                float x = 0.24f + i * 0.24f;
                DrawLine(Top(x, 0.93f), Top(x, 0.93f) + Vector2.Down * Height(i == 1 ? 16 : 8),
                    i == 1 ? _ink : _glass, i == 1 ? 9 : 5);
            }
        }
        switch (kind)
        {
            case BuildingKind.Barracks:
                var flag = center + Vector2.Up * 25;
                DrawLine(center, flag, _ink, 2);
                Polygon([flag, flag + new Vector2(19, 4 + 3 * Mathf.Sin(angle)), flag + Vector2.Down * 10], new Color("ffbd69"));
                break;
            case BuildingKind.Workshop:
                for (int i = 0; i < 2; i++)
                {
                    var end = Top(0.7f + i * 0.17f, 0.3f);
                    DrawLine(end, end + Vector2.Up * 17, _steel, 7);
                    DrawCircle(end + Vector2.Up * 17, 3.5f, _trim);
                }
                break;
            case BuildingKind.Sawmill:
                for (int i = 0; i < 3; i++)
                {
                    float shift = i == 1 ? 0.09f * Mathf.Sin(angle) : 0;
                    var end = Top(0.84f + shift, 0.28f + i * 0.22f);
                    DrawLine(Top(0.14f + shift, 0.28f + i * 0.22f), end, new Color("c79455"), 5);
                    DrawCircle(end, 2.5f, _light);
                }
                break;
            case BuildingKind.Quarry:
            case BuildingKind.AdvancedQuarry:
                if (kind == BuildingKind.AdvancedQuarry)
                {
                    var end = Top(0.8f, 0.2f) + Vector2.Up * 10;
                    DrawLine(Top(0.15f, 0.65f), end, _ink, 9);
                    DrawLine(Top(0.15f, 0.65f), end, _trim, 5);
                    DrawLine(end, end + Vector2.Down * 15, _ink, 2);
                    DrawCircle(end + Vector2.Down * 15, 4, _steel);
                }
                DrawCircle(center + Vector2.Up * (3 - 3 * Mathf.Cos(angle)), 8, _shade);
                DrawCircle(center + new Vector2(9, -2), 6, new Color("b86e4a"));
                DrawCircle(center + new Vector2(-8, 4), 6, _light);
                break;
        }
    }

    private void RelayStructure(Vector2[] c)
    {
        var basePlate = Inset(c, 0.12f, 0.88f);
        Block(basePlate, 3, new Color("89958a"), new Color("59645d"), new Color("48534b"));
        Vector2 foot = At(c, 0.5f, 0.5f);
        Vector2 top = foot + Vector2.Up * Height(27);
        DrawLine(foot, top, _ink, 4, true);
        DrawLine(foot, top, _trim, 2, true);
        DrawLine(top + new Vector2(-9, 4), top + new Vector2(9, 4), _steel, 2.5f, true);
        DrawLine(top + new Vector2(-6, 11), top + new Vector2(6, 11), _steel, 2, true);
        DrawCircle(top, 3.5f, _glass);
        DrawLine(top + new Vector2(-4, 5), top + new Vector2(-8, 12), _trim, 1.5f, true);
        DrawLine(top + new Vector2(4, 5), top + new Vector2(8, 12), _trim, 1.5f, true);
    }

    private void Warehouse(Vector2[] c)
    {
        Block(Inset(c, 0.04f, 0.96f), 4, new Color("826c4a"), new Color("514334"), new Color("63513c"));
        var building = Inset(c, 0.12f, 0.88f);
        Block(building, 19, new Color("9a794e"), new Color("5c4936"), new Color("70563d"));
        var roof = Inset(c, 0.16f, 0.84f);
        for (int i = 0; i < 4; i++) roof[i] += Vector2.Up * Height(19);
        Block(roof, 5, new Color("b09363"), new Color("765b3e"), new Color("614a36"));
        Vector2 lift = Vector2.Up * Height(5);
        Vector2[] cap = [roof[0] + lift, roof[1] + lift, roof[2] + lift, roof[3] + lift];
        DrawLine(cap[0], cap[1], new Color("e0c58c"), 1.6f, true);
        DrawLine(cap[0], cap[3], new Color("c6a879"), 1.3f, true);
        for (int i = 1; i <= 5; i++)
        {
            float across = i / 6f;
            Vector2 start = cap[0].Lerp(cap[1], across);
            Vector2 end = cap[3].Lerp(cap[2], across);
            DrawLine(start, end, new Color("654f36"), 1.2f, true);
            DrawLine(start + Vector2.Up, end + Vector2.Up, new Color("cbb080"), 0.8f, true);
        }
        var left = At(building, 0.33f, 1);
        var right = At(building, 0.62f, 1);
        Vector2 doorLift = Vector2.Up * Height(13);
        Vector2[] doorFace = [left + doorLift, right + doorLift, right, left];
        Polygon(doorFace, new Color("44372d"));
        Outline(doorFace, new Color("b69767"), 1.2f);
        Vector2 latch = right.Lerp(left, 0.12f) + doorLift * 0.5f;
        DrawCircle(latch, 1.8f, new Color("e3c477"));
        var crate = Inset(c, 0.67f, 0.84f);
        Block(crate, 5, new Color("9f7545"), new Color("62462e"), new Color("735236"));
        Vector2[] crateTop = [crate[0] + Vector2.Up * Height(5), crate[1] + Vector2.Up * Height(5),
            crate[2] + Vector2.Up * Height(5), crate[3] + Vector2.Up * Height(5)];
        DrawLine(At(crateTop, 0.5f, 0), At(crateTop, 0.5f, 1), new Color("d4ab6a"), 1.2f, true);
        DrawLine(At(crateTop, 0, 0.5f), At(crateTop, 1, 0.5f), new Color("d4ab6a"), 1.2f, true);
    }

    private void Market(Vector2[] c)
    {
        Block(Inset(c, 0.05f, 0.95f), 4, new Color("86744e"), new Color("554833"), new Color("67553a"));
        var stall = Inset(c, 0.16f, 0.84f);
        Block(stall, 12, new Color("846349"), new Color("544132"), new Color("72523a"));
        Vector2[] awning = Inset(stall, 0.08f, 0.92f);
        for (int i = 0; i < 4; i++) awning[i] += Vector2.Up * Height(20);
        Block(awning, 3, new Color("b87651"), new Color("78483a"), new Color("965642"));
        for (int stripe = 0; stripe < 5; stripe++)
        {
            float start = stripe / 5f, end = (stripe + 1) / 5f;
            Color canvas = stripe % 2 == 0 ? new Color("e1c78e") : new Color("8d5141");
            Polygon([At(awning, start, 0), At(awning, end, 0), At(awning, end, 1), At(awning, start, 1)], canvas);
        }
        for (int i = 0; i < 4; i++)
        {
            Vector2 post = At(stall, i is 0 or 2 ? 0.08f : 0.92f, i < 2 ? 0.08f : 0.92f);
            DrawLine(post, post + Vector2.Up * Height(20), new Color("59432e"), 2f, true);
        }
        var counter = Inset(stall, 0.24f, 0.78f);
        Block(counter, 5, new Color("9e7952"), new Color("604731"), new Color("75543b"));
        Vector2[] goods =
        [
            At(counter, 0.35f, 0.4f), At(counter, 0.5f, 0.4f), At(counter, 0.65f, 0.4f)
        ];
        DrawCircle(goods[0], 3, new Color("70b479"));
        DrawRect(new Rect2(goods[1] + new Vector2(-3, -3), new Vector2(6, 6)), new Color("d6b464"));
        DrawRect(new Rect2(goods[2] + new Vector2(-3, -3), new Vector2(6, 6)), new Color("b3b9c1"));
    }

    private void StoneWorkshop(Vector2[] c)
    {
        Block(Inset(c, 0.04f, 0.96f), 5, new Color("777b78"), new Color("484b49"), new Color("5b5e59"));
        var building = Inset(c, 0.12f, 0.88f);
        Block(building, 18, new Color("8e9189"), new Color("555750"), new Color("686a61"));
        var roof = Inset(building, 0.08f, 0.92f);
        for (int i = 0; i < 4; i++) roof[i] += Vector2.Up * Height(18);
        Block(roof, 4, new Color("aaa99a"), new Color("747367"), new Color("5d5d55"));
        for (int i = 0; i < 4; i++) roof[i] += Vector2.Up * Height(4);
        for (int row = 1; row < 4; row++)
            DrawLine(At(roof, 0, row * 0.25f), At(roof, 1, row * 0.25f), new Color("79796d"), 2);
        for (int i = 0; i < 2; i++)
        {
            float x = 0.18f + i * 0.47f;
            Vector2[] chimney = [At(roof, x, 0.2f), At(roof, x + 0.18f, 0.2f),
                At(roof, x + 0.18f, 0.4f), At(roof, x, 0.4f)];
            Block(chimney, 16, new Color("c1a789"), new Color("705744"), new Color("584536"));
            for (int j = 0; j < 4; j++) chimney[j] += Vector2.Up * Height(16);
            Polygon(Inset(chimney, 0.19f, 0.81f), _ink);
        }
        var stone = At(building, 0.3f, 0.82f);
        Polygon([stone + new Vector2(-6, -3), stone + new Vector2(1, -6), stone + new Vector2(7, -2),
            stone + new Vector2(4, 4), stone + new Vector2(-4, 5)], new Color("bcc0b9"));
        DrawLine(stone + new Vector2(-2, 0), stone + new Vector2(4, 1), new Color("777b78"), 1.2f, true);
    }

    private void Bank(Vector2[] c)
    {
        Block(Inset(c, 0.05f, 0.95f), 5, new Color("777b64"), new Color("4d4937"), new Color("62553b"));
        var baseBody = Inset(c, 0.13f, 0.87f);
        Block(baseBody, 19, new Color("a58b5c"), new Color("615039"), new Color("79613f"));
        var facade = Inset(baseBody, 0.12f, 0.88f);
        for (int i = 0; i < 4; i++) facade[i] += Vector2.Up * Height(19);
        Block(facade, 5, new Color("d0b77d"), new Color("927849"), new Color("78633e"));
        for (int i = 0; i < 4; i++) facade[i] += Vector2.Up * Height(5);
        var ridge = At(facade, 0.5f, 0.5f) + Vector2.Up * Height(11);
        Polygon([facade[0], facade[1], ridge], new Color("f0d99d"));
        Polygon([facade[1], facade[2], ridge], new Color("aa773e"));
        Polygon([facade[2], facade[3], ridge], new Color("d69c4b"));
        if (_isometric)
        {
            for (int i = 0; i < 5; i++)
            {
                Vector2 foot = At(baseBody, 0.1f + 0.2f * i, 1);
                DrawLine(foot, foot + Vector2.Up * 18, new Color("f3da9b"), 5, true);
            }
        }
        DrawCircle(ridge, 14, new Color("5a4126"));
        DrawCircle(ridge, 11, new Color("ffdc74"));
        DrawRect(new Rect2(ridge - Vector2.One * 4, Vector2.One * 8), new Color("81542a"));
    }

    private Vector2[] Footprint(Vector2I origin, int size)
    {
        var p = _camera.Projection;
        Vector2 a = origin;
        return [p.ToWorld(a), p.ToWorld(a + new Vector2(size, 0)),
            p.ToWorld(a + Vector2.One * size), p.ToWorld(a + new Vector2(0, size))];
    }

    private void Polygon(Vector2[] points, Color color) => DrawColoredPolygon(points, color);

    private void Outline(Vector2[] points, Color color, float width)
    {
        for (int i = 0; i < points.Length; i++)
            DrawLine(points[i], points[(i + 1) % points.Length], color, width, true);
    }

    private static Vector2 At(Vector2[] c, float x, float y) =>
        c[0] + (c[1] - c[0]) * x + (c[3] - c[0]) * y;

    private Vector2[] Inset(Vector2[] c, float low, float high) =>
        [At(c, low, low), At(c, high, low), At(c, high, high), At(c, low, high)];

    private float Height(float height) => _camera.Projection.Isometric ? height : height * 0.22f;

    private void Block(Vector2[] c, float height, Color top, Color left, Color right)
    {
        Vector2 lift = Vector2.Up * Height(height);
        Vector2[] roof = [c[0] + lift, c[1] + lift, c[2] + lift, c[3] + lift];
        if (_isometric) Polygon([c[1], c[2], roof[2], roof[1]], right);
        Polygon([c[2], c[3], roof[3], roof[2]], left);
        Polygon(roof, top);
        Outline(roof, _ink, 1.3f);
        DrawLine(c[2], roof[2], _ink, 1.2f, true);
    }

    private void Headquarters(Vector2[] c)
    {
        var basePlate = Inset(c, 0.08f, 0.92f);
        Block(basePlate, 5, _stone, _shade, _steel);
        var body = Inset(c, 0.16f, 0.84f);
        Block(body, 22, _roof, _stone, _shade);
        // Recessed windows along both visible faces.
        for (int i = 0; i < 4; i++)
        {
            float t = (i + 0.18f) / 4;
            foreach (var edge in new[] { (body[1], body[2]), (body[3], body[2]) })
            {
                Vector2 p = edge.Item1.Lerp(edge.Item2, t) + Vector2.Up * Height(13);
                Vector2 q = edge.Item1.Lerp(edge.Item2, t + 0.12f) + Vector2.Up * Height(13);
                DrawLine(p, q, _ink, 5);
                DrawLine(p + Vector2.Up, q + Vector2.Up, _glass, 2);
            }
        }
        var roof = Inset(c, 0.22f, 0.78f);
        for (int i = 0; i < 4; i++)
        {
            Vector2 p = roof[i] + Vector2.Up * Height(22);
            Vector2 q = roof[(i + 1) % 4] + Vector2.Up * Height(22);
            DrawLine(p, q, _trim, 2.5f, true);
        }
        var core = Inset(c, 0.37f, 0.63f);
        for (int i = 0; i < 4; i++) core[i] += Vector2.Up * Height(22);
        Block(core, 8, _light, _shade, _steel);
        Vector2 mast = At(core, 0.5f, 0.5f) + Vector2.Up * Height(8);
        DrawLine(mast, mast + Vector2.Up * Height(17), _ink, 3);
        DrawCircle(mast + Vector2.Up * Height(17), 2.5f, _trim);
    }

    private void Wall(Vector2[] c)
    {
        var basePlate = Inset(c, 0.08f, 0.92f);
        Block(basePlate, 4, _stone, _shade, _steel);
        var body = Inset(c, 0.14f, 0.86f);
        Block(body, 14, _light, _stone, _shade);
        foreach (var edge in new[] { (body[1], body[2]), (body[3], body[2]) })
        {
            Vector2 p = edge.Item1.Lerp(edge.Item2, 0.5f);
            DrawLine(p + Vector2.Up * Height(4), p + Vector2.Up * Height(10), _shade, 1.5f);
            DrawLine(edge.Item1 + Vector2.Up * Height(8), edge.Item2 + Vector2.Up * Height(8), _shade, 1.5f);
        }
        var cap = Inset(c, 0.1f, 0.9f);
        for (int i = 0; i < 4; i++) cap[i] += Vector2.Up * Height(14);
        Block(cap, 3, _light, _stone, _shade);
    }

    private void Tower(Vector2[] c, Building building)
    {
        Block(Inset(c, 0.12f, 0.88f), 5, _stone, _shade, _steel);
        var body = Inset(c, 0.3f, 0.7f);
        Block(body, 23, _steel, _stone, _shade);
        var platform = Inset(c, 0.18f, 0.82f);
        for (int i = 0; i < 4; i++) platform[i] += Vector2.Up * Height(23);
        Block(platform, 5, _roof, _shade, _steel);
        Vector2 center = At(platform, 0.5f, 0.5f) + Vector2.Up * Height(5);
        DrawCircle(center + Vector2.Down * 2, 9, _ink);
        DrawCircle(center, 7.5f, _stone);
        DrawCircle(center + new Vector2(-2, -2), 4, _light);
        AimTower(building, center, new Vector2(15, -5));
        DrawLine(Vector2.Zero, new Vector2(15, -5), _ink, 5, true);
        DrawLine(Vector2.Zero, new Vector2(15, -5), _steel, 3, true);
        DrawCircle(new Vector2(15, -5), 2, _trim);
        DrawSetTransform(Vector2.Zero);
        // Twin status lights and rotating beacon distinguish the tower from walls.
        DrawCircle(At(platform, 0.2f, 0.2f) + Vector2.Up * Height(5), 2, _glass);
        DrawCircle(At(platform, 0.8f, 0.8f) + Vector2.Up * Height(5), 2, _glass);
        float blink = AnimationsEnabled && MachineryRunning(building) ? 0.55f + 0.45f * Mathf.Sin(_world.Tick * 0.25f) : 0.55f;
        DrawCircle(center + new Vector2(-4, -3), 2, _trim with { A = blink });
    }

    private void Scaffold(Vector2[] c, float progress)
    {
        var basePad = Inset(c, 0.08f, 0.92f);
        Block(basePad, 3 + 5 * progress, new Color("826044"), _shade, _steel);
        Vector2 floor = Vector2.Up * Height(3 + 5 * progress);
        for (int i = 1; i < 8; i++)
        {
            var a = At(basePad, i / 8f, 0) + floor;
            var b = At(basePad, i / 8f, 1) + floor;
            DrawLine(a, b, new Color("503728"), 1.8f);
            DrawLine(a + Vector2.Right, b + Vector2.Right, new Color("c49a69"), 0.8f);
        }
        var frame = Inset(c, 0.16f, 0.84f);
        int stage = Mathf.Clamp((int)(progress * 4), 0, 3);
        Vector2 lift = Vector2.Up * Height(12 + 48 * progress);
        for (int i = 0; i < 4; i++)
        {
            DrawLine(frame[i], frame[i] + lift, _ink, 4, true);
            DrawLine(frame[i], frame[i] + lift, _trim, 2, true);
            if (i <= stage) DrawLine(frame[i] + lift, frame[(i + 1) % 4] + lift, _trim, 2, true);
        }
        if (stage >= 1) DrawLine(frame[2], frame[3] + lift, _trim, 1.5f, true);
    }

    private void DrawConstructionSprite(Texture2D sprite, Rect2 rect, float progress)
    {
        // The foundation is laid first. Reveal the sprite upward from its base.
        float visible = Mathf.Clamp((progress - 0.08f) / 0.92f, 0, 1);
        if (visible <= 0) return;
        float sourceHeight = sprite.GetHeight() * visible;
        var source = new Rect2(0, sprite.GetHeight() - sourceHeight, sprite.GetWidth(), sourceHeight);
        var destination = new Rect2(rect.Position + Vector2.Down * (rect.Size.Y * (1 - visible)),
            new Vector2(rect.Size.X, rect.Size.Y * visible));
        DrawTextureRectRegion(sprite, destination, source, new Color(1, 1, 1, 0.94f));
        // Timber working platform at the growing edge of the wall.
        if (visible is < 0.12f or > 0.91f) return;
        float width = rect.Size.X * (visible > 0.65f ? 0.64f : 0.84f);
        Vector2 left = destination.Position + Vector2.Right * ((rect.Size.X - width) * 0.5f);
        DrawRect(new Rect2(left - Vector2.One, new Vector2(width + 2, 5)), new Color("51351e"));
        DrawRect(new Rect2(left, new Vector2(width, 2)), new Color("d79f59"));
        for (float x = 3; x < width; x += 15)
        {
            var post = left + Vector2.Right * x;
            DrawLine(post + Vector2.Down * 4, post + Vector2.Up * 6, _ink, 2);
            DrawCircle(post, 0.9f, _trim);
        }
        DrawLine(left + Vector2.Up * 5, left + new Vector2(width, -5), _trim, 1.2f);
    }

    private void DrawConstructionWork(Vector2[] corners, int progressTick, bool detail)
    {
        if (!detail) return;
        float hookPhase = 0.5f - 0.5f * Mathf.Cos(progressTick * Mathf.Tau / 36);
        Vector2 basePoint = At(corners, 0.15f, 0.65f);
        Vector2 jib = basePoint + Vector2.Up * (_isometric ? 60 : 24);
        Vector2 anchor = jib + Vector2.Right * 21;
        DrawLine(basePoint, jib, _ink, 4, true);
        DrawLine(jib, anchor, _trim, 3, true);
        DrawLine(jib + Vector2.Down * 10, anchor, _trim, 1.6f, true);
        Vector2 hook = anchor + Vector2.Down * (5 + (_isometric ? 32 : 12) * hookPhase);
        DrawLine(anchor, hook, _ink, 1.4f, true);
        DrawLine(hook, hook + new Vector2(4, 2), _trim, 2.4f, true);
        DrawLine(hook + new Vector2(4, 2), hook + new Vector2(5, -2), _trim, 1.8f, true);

        Vector2 feet = At(corners, 0.78f, 0.76f) + Vector2.Up * Height(3);
        Vector2 head = feet + Vector2.Up * 10;
        DrawLine(feet, head, _ink, 4, true);
        DrawCircle(head + Vector2.Up * 4, 3.2f, new Color("d6a15e"));
        int swing = progressTick % 12;
        float hammerY = swing < 8 ? 2 - swing : -5 + Mathf.Min(7, (swing - 7) * 3.5f);
        Vector2 hand = head + new Vector2(-2, -1);
        Vector2 hammer = hand + new Vector2(-5, hammerY);
        DrawLine(hand, hammer, _ink, 2.1f, true);
        DrawLine(feet + new Vector2(-1, -2), feet + new Vector2(-5, 1), _ink, 2, true);
        DrawLine(feet + new Vector2(1, -2), feet + new Vector2(4, 1), _ink, 2, true);
        DrawLine(hammer + new Vector2(-3, 0), hammer + new Vector2(3, 0), _steel, 3.2f, true);
        if (swing is >= 9 and <= 11)
        {
            for (int i = -1; i <= 1; i++)
            {
                Vector2 spark = hammer + new Vector2(i * 3, 1);
                Vector2 end = spark + new Vector2(i * 3, -3 - (swing - 9));
                DrawLine(spark, end, _trim, 1.4f, true);
            }
        }
    }
}
