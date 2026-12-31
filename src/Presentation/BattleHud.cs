using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class MapHud
{
    // The atlas is exported from the 128px cells of docs/ui/command-deck.html and resources.html.
    private readonly Texture2D _icons = GD.Load<Texture2D>("res://assets/hud/command-deck.png");
    private static readonly Dictionary<string, int> IconIndex = (
        "Tent Cottage StoneHouse Warehouse Market Bank Hunter Fisher Farm AdvancedFarm " +
        "Sawmill Quarry AdvancedQuarry OilPlatform Relay Mill AdvancedMill PowerPlant Workshop StoneWorkshop " +
        "Foundry Barracks EngineeringCenter Wall WoodGate WoodWatchtower Tower StoneWall StoneGate StoneWatchtower " +
        "advanced-defense-tower-v2 WoodenTrap IronTrap LookoutTower RadarTower Headquarters gold wood stone iron " +
        "oil workers food energy lock hq build people enemy sun " +
        "pause play help reset move attack stop hold near strong " +
        "check target hp xp dmg speed armor noise rate warn " +
        "coins pick bolt flask tower back cancel flag Ranger Soldier " +
        "Sniper Flamer RocketTrooper Mech Mutant").Split(' ').Index().ToDictionary(i => i.Item, i => i.Index);

    private UnitOrders _orders;
    private IReadOnlyList<Building> _rallyBuildings;
    private int _activeGroup, _realSeconds;
    private bool _matchPaused;
    private Vector2? _lastPointer;
    internal DoomBuilding HoveredDoom { get; set; }
    private readonly HashSet<int> _selection = [];
    private readonly List<(Rect2 Area, int Slot, string Tip)> _hints = [];
    private static readonly Color Edge = new("586d70"), Surface = new("203237");

    internal void BindDeck(TestMap map, UnitOrders orders, IReadOnlyList<Building> rallyBuildings)
    {
        _orders = orders;
        _rallyBuildings = rallyBuildings;
        BindOverview(map);
        _rosterRow = 0;
        _filteredFrom.Clear();
        _filteredSelection.Clear();
        TextureFilter = TextureFilterEnum.LinearWithMipmaps;
        QueueRedraw();
    }

    internal void UpdateClock(int seconds, bool paused)
    {
        if (_realSeconds == seconds && _matchPaused == paused) return;
        _realSeconds = seconds;
        _matchPaused = paused;
        QueueRedraw();
    }

    // Keep hit testing and drawing on the same 1600-wide design surface, including ultrawide windows.
    internal static float ScaleFor(Vector2 view) => Mathf.Min(view.X / 1600, view.Y / 740);
    private Vector2 ToDeck(Vector2 screen)
    {
        Vector2 size = GetViewportRect().Size;
        return (screen - new Vector2(size.X / 2, 0)) / ScaleFor(size) + new Vector2(800, 0);
    }
    private float DeckTop => GetViewportRect().Size.Y / ScaleFor(GetViewportRect().Size) - 222;
    private void Panel(Rect2 rect, bool active = false)
    {
        DrawRect(rect.Grow(2), new Color("0a1619"));
        DrawRect(rect, active ? new Color("49452e") : Surface);
        DrawRect(new Rect2(rect.Position, new Vector2(rect.Size.X, rect.Size.Y * 0.22f)), new Color("ffffff08"));
        DrawRect(rect, active ? MatchGold : Edge, false, active ? 2 : 1);
    }

    internal static Rect2 IconRegion(string key)
    {
        int i = IconIndex[key];
        return new Rect2(i % 10 * 128 + 2, i / 10 * 128 + 2, 124, 124);
    }

    private void HudIcon(Rect2 rect, string key)
    {
        if (key == "Observer")
        {
            DrawTextureRectRegion(_observerArt, rect, new Rect2(366, 36, 463, 372));
            return;
        }
        if (!IconIndex.ContainsKey(key) && Enum.TryParse<BuildingKind>(key, out var kind) &&
            BuildingView.WonderArt.TryGetValue(kind, out var art))
        {
            Vector2 size = art.GetSize();
            size *= Mathf.Min(rect.Size.X / size.X, rect.Size.Y / size.Y);
            DrawTextureRect(art, new Rect2(rect.GetCenter() - size / 2, size), false);
            return;
        }
        DrawTextureRectRegion(_icons, rect, IconRegion(key));
    }

    private void AddSlot(Rect2 rect, int slot, string tip) => _hints.Add((rect, slot, tip));

    public bool InCommandBar(Vector2 point)
    {
        if (_orders == null) return false;
        var p = ToDeck(point);
        return p.Y >= DeckTop || InHeader(p) || GroupAt(point) > 0;
    }

    public int BarSlot(Vector2 point, CommandMode mode)
    {
        var p = ToDeck(point);
        if (MatchPauseRect.HasPoint(p)) return LocalPlayer == 0 ? 106 : 0;
        return p.Y >= DeckTop ? CommandSlotAt(p, DeckTop, mode) : 0;
    }

    private void DrawDeck(Vector2 size)
    {
        if (_orders == null) return;
        float scale = ScaleFor(size), y = DeckTop;
        DrawSetTransform(new Vector2(size.X / 2 - 800 * scale, 0), 0, Vector2.One * scale);
        _hints.Clear();
        DrawHeader();
        float width = size.X / scale;
        DrawRect(new Rect2(800 - width / 2, y, width, 222), new Color("112026"));
        DrawRect(new Rect2(800 - width / 2, y, width, 8), new Color("394d50"));
        DrawLine(new Vector2(800 - width / 2, y), new Vector2(800 + width / 2, y), Edge, 2);
        DrawOverview(y);
        Panel(new Rect2(280, y + 10, 800, 202));
        DrawGroups(y);
        if (_buildingSelectionCount == 0) DrawRoster(y);
        DrawCommands(y, _economyBuilding);
        DrawDeckHint(y);
        DrawSetTransform(Vector2.Zero, 0, Vector2.One);
    }

    private void DrawDeckHint(float y)
    {
        string message = _refused > 0 ? _reason :
            _economyNoticeTime > 0 && _mode == CommandMode.Normal ? _economyNotice :
            _mode == CommandMode.Normal && !_buildingSelectionConfirming && _orders.Selected.Count == 0 &&
                _rallyBuildings.Count > 0 ? "右键地面设置集结点 · 右键建筑自身取消 · 新兵沿途交战" :
            _mode == CommandMode.Build && _economyMode ? BuildEconomyHint() :
            _mode != CommandMode.Normal || _buildingSelectionCount > 1 ? Hint() : "";
        bool warning = _refused > 0 || _tool != null && _cell.HasValue && _placement != CommandResult.Success;
        if (message.Length > 0)
        {
            float w = _font.GetStringSize(message, fontSize: 16).X + 30;
            float top = y - (w > 1020 || _orders.GroupCount(4) > 0 ? 98 : 43);
            Panel(new Rect2(1578 - w, top, w, 35));
            Text(1593 - w, top + 24, message, warning ? Warning : _white, 16);
        }
        if (_lastPointer is not Vector2 screen) return;
        var p = ToDeck(screen);
        if (HoveredDoom is { } site && _box == null)
        {
            float x = p.X > 1370 ? p.X - 220 : p.X + 18;
            float top = p.Y > y - 108 ? p.Y - 102 : p.Y + 18;
            Panel(new Rect2(x, top, 202, 86));
            Text(x + 14, top + 25, DoomRules.Name(site.Kind), Warning, 18);
            Text(x + 14, top + 49, $"楼内丧尸   {site.Remaining} / {site.Capacity}", _white, 16);
            Text(x + 14, top + 72, $"建筑生命   {site.Health} / {site.MaxHealth}", MatchMint, 16);
            return;
        }
        foreach (var (area, slot, tip) in _hints)
        {
            if (!area.HasPoint(p)) continue;
            if (slot > 0) DrawRect(area, MatchGold, false, 2);
            if (string.IsNullOrEmpty(tip)) continue;
            string[] lines = tip.Split('\n');
            float w = lines.Max(s => _font.GetStringSize(s, fontSize: 16).X) + 28;
            float x = Mathf.Clamp(area.GetCenter().X - w / 2, 10, 1590 - w);
            float top = area.Position.Y < 330 ? area.End.Y + 10 : Mathf.Min(y - 10, area.Position.Y) - 26 - 23 * lines.Length;
            Panel(new Rect2(x, top, w, 16 + 23 * lines.Length));
            for (int i = 0; i < lines.Length; i++) Text(x + 14, top + 24 + 23 * i, lines[i], _white, 16);
            return;
        }
    }
}
