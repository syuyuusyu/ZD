using Godot;
using System;

public partial class MapHud
{
    private static readonly Rect2 MatchClockRect = new(496, 0, 608, 82);
    private static readonly Rect2 MatchPauseRect = new(520, 19, 124, 42);
    private static readonly Rect2 MatchLanRect = new(312, 19, 152, 42);
    private static readonly Rect2 MatchExitRect = new(1136, 19, 152, 42);
    private static readonly Rect2 StockRect = new(1320, 16, 262, 304);
    private static readonly Rect2 BuildPointsRect = new(1320, 16, 262, 48);
    private static readonly Color MatchGold = new("ffd572"), MatchMint = new("99e6bd");
    private static readonly Color HeaderDivider = new("52676b"), BarEmpty = new("09171b");
    private static readonly Color[] Materials =
        [new("ffda73"), new("efb678"), new("d3d8d3"), new("9ec7eb"), new("c4adf3")];
    // Convert the displayed game date from the simulation clock. The wave schedule still uses ticks.
    internal static int DisplayedDay(long tick) => (int)(tick / (UnitWorld.SecondsPerDay * UnitWorld.TicksPerSecond)) + 1;

    internal bool ExitAt(Vector2 screen) => MatchExitRect.HasPoint(ToDeck(screen));
    internal bool LanAvailable { get; set; }
    internal bool LanAt(Vector2 screen) => LanAvailable && MatchLanRect.HasPoint(ToDeck(screen));

    private bool InHeader(Vector2 point) => MatchClockRect.HasPoint(point) || MatchExitRect.HasPoint(point) ||
        (LanAvailable && MatchLanRect.HasPoint(point)) ||
        (_economyMode ? StockRect : BuildPointsRect).HasPoint(point);

    private void DrawHeaderButton(Rect2 rect, string label, string key, string hint)
    {
        Panel(rect);
        Text(rect.Position.X + 15, 46, label, _white, 17);
        var badge = new Rect2(rect.End.X - 53, 29, 40, 20);
        DrawRect(badge, new Color("102024"));
        DrawRect(badge, HeaderDivider, false);
        HeaderCentered(badge.GetCenter().X, 44, key, _muted, 13);
        AddSlot(rect, 0, hint);
    }

    private void DrawHeader()
    {
        if (_economyWorld == null) return;
        var frame = MatchClockRect;
        float left = frame.Position.X, right = frame.End.X, bottom = frame.End.Y;
        DrawColoredPolygon([new(left, 0), new(right, 0), new(right, bottom - 22),
            new(right - 22, bottom), new(left + 22, bottom), new(left, bottom - 22)], new Color("0a1517"));
        DrawColoredPolygon([new(left + 3, 0), new(right - 3, 0), new(right - 3, bottom - 24),
            new(right - 24, bottom - 3), new(left + 24, bottom - 3), new(left + 3, bottom - 24)], new Color("213438"));
        DrawRect(new Rect2(left + 3, 0, frame.Size.X - 6, 23), new Color("304448"));
        DrawRect(new Rect2(left + 24, bottom - 5, frame.Size.X - 48, 2), _matchPaused ? MatchGold : MatchMint);
        ReadOnlySpan<int> dividers = [654, 782, 884, 992];
        foreach (int x in dividers)
        {
            DrawRect(new Rect2(x, 18, 1, 43), new Color("0a1517"));
            DrawRect(new Rect2(x + 1, 18, 1, 43), HeaderDivider);
        }

        bool canPause = LocalPlayer == 0;
        Panel(MatchPauseRect, _matchPaused);
        Color controlColor = !canPause ? _muted : _matchPaused ? MatchMint : _white;
        HudIcon(new Rect2(529, 30, 17, 17), _matchPaused ? "play" : "pause");
        Text(551, 46, _matchPaused ? "继续" : "暂停", controlColor, 17);
        DrawRect(new Rect2(595, 29, 40, 20), new Color("102024"));
        DrawRect(new Rect2(595, 29, 40, 20), HeaderDivider, false);
        HeaderCentered(615, 44, canPause ? "空格" : "联机", _muted, 13);
        AddSlot(MatchPauseRect, canPause ? 106 : 0,
            !canPause ? "联机对局持续运行" : _overviewMap.RandomEconomy
                ? "空格 暂停或继续   ·   F5 保存新存档   ·   F9 读取最新存档" : "空格切换暂停和继续");

        string elapsed = $"{_realSeconds / 3600:00}:{_realSeconds / 60 % 60:00}:{_realSeconds % 60:00}";
        var clockColor = _matchPaused ? MatchGold : MatchMint;
        DrawCircle(new Vector2(683, 24), 3, clockColor, antialiased: true);
        HeaderCentered(724, 29, _matchPaused ? "已暂停" : "本局用时", clockColor, 15);
        HeaderCentered(719, 57, elapsed, _matchPaused ? MatchGold : _white, 22);

        if (LanAvailable)
            DrawHeaderButton(MatchLanRect, LocalPlayer == 0 ? "双人联机" : "联机房间", "F2",
                LocalPlayer == 0 ? "创建或加入双人局域网新对局" : "打开房间菜单   ·   确认离开前对局继续");
        DrawHeaderButton(MatchExitRect, "退出游戏", "Esc", "打开退出菜单   ·   Esc 优先取消操作或清空选择");

        if (_overviewMap.BattleLayout != null && !_economyMode)
        {
            HeaderTitle(833, "守军", "people");
            HeaderCentered(833, 57, _unitCount.ToString(), MatchMint, 21);
            HeaderTitle(938, "感染者", "enemy");
            HeaderCentered(938, 57, _economyWorld.ZombieCount.ToString(), Warning, 21);
            HeaderCentered(1042, 29, "重新部署", _muted, 15);
            HeaderCentered(1042, 57, "Shift + R", _white, 17);
            Panel(BuildPointsRect);
            if (_mode == CommandMode.Build)
                HeaderCentered(1450, 47, $"可用建造点   {_points}", MatchGold, 18);
            else HeaderCentered(1450, 47, "战斗测试   /   200 × 200", MatchGold, 18);
            return;
        }

        int tick = _economyWorld.Tick;
        int day = DisplayedDay(tick);
        bool survival = _economyWorld.Difficulty != HordeDifficulty.Trial;
        HeaderTitle(833, survival ? "百日生存" : "当前天数", "sun");
        string date = survival ? $"{Math.Min(day, UnitWorld.SurvivalDays)}/{UnitWorld.SurvivalDays} 天" : $"第 {day} 天";
        HeaderCentered(833, 57, date, _white, ScaleNumber(date, 92, 21));
        AddSlot(new Rect2(783, 8, 100, 64), 0,
            $"从第 1 天开始，每 {UnitWorld.SecondsPerDay} 秒游戏时间换一天");
        DrawWaveReadout(tick);

        HeaderTitle(1042, "金钱结算", "coins");
        var period = EconomyRules.Period;
        int until = (period - tick % period + UnitWorld.TicksPerSecond - 1) / UnitWorld.TicksPerSecond;
        HeaderCentered(1042, 57, _economyMode ? $"00:{until:00}" : "—", _economyMode ? MatchGold : _muted, 22);
        if (_economyMode)
            AddSlot(new Rect2(994, 8, 99, 64), 0, "每 30 秒结算一次净税收和维护费");

        if (_economyMode) DrawMatchResources();
        else
        {
            Panel(BuildPointsRect);
            HudIcon(new Rect2(1334, 27, 25, 25), "build");
            Text(1370, 47, "建造点", _muted, 16);
            HeaderRight(1567, 47, _points.ToString(), MatchGold, 20);
        }
    }

    private void DrawWaveReadout(int tick)
    {
        const float center = 938;
        string title = _waveWarning ? "尸潮预警" : _phase == DefensePhase.Fighting ? "尸潮来袭" : "下次尸潮";
        HeaderTitle(center, title, "enemy");
        AddSlot(new Rect2(886, 8, 105, 70), 0,
            _phase == DefensePhase.Preparing ? PreparationHint() : $"第 {_wave}/{_waveCount} 波 · {WaveFront} ×{_waveSize}");
        if (_phase == DefensePhase.Preparing)
        {
            int remaining = _economyWorld.WaveTicksLeft;
            int day = DisplayedDay((long)tick + remaining);
            string value = _waveWarning ? $"{WaveFront} {_seconds}s" : remaining > 0 ? $"第 {day} 天" : "待命";
            int ready = ((_readyMask & 1) != 0 ? 1 : 0) + ((_readyMask & 2) != 0 ? 1 : 0);
            string hint = _waveWarning ? $"第 {_wave} 波 ×{_waveSize}"
                : LocalPlayer != 0 ? $"Enter 确认 {ready}/2"
                : remaining > 0 ? $"{_seconds}s · Enter" : "Enter 开战";
            HeaderCentered(center, 52, value, Warning, ScaleNumber(value, 98, 21));
            HeaderCentered(center, 71, hint, _muted, ScaleNumber(hint, 98, 12));
        }
        else if (_phase == DefensePhase.Fighting)
        {
            string value = _survivalMode ? $"第 {_wave}/{_waveCount} 波" : $"第 {_wave} 波";
            string hint = _assaultBlocked ? $"受阻 · 剩 {_zombies}" : $"{WaveFront} · 剩 {_zombies}";
            HeaderCentered(center, 52, value, Warning, ScaleNumber(value, 98, 21));
            HeaderCentered(center, 71, hint, _muted, ScaleNumber(hint, 98, 12));
        }
        else HeaderCentered(center, 57, "—", _muted, 22);
    }

    private void HeaderTitle(float center, string label, string icon)
    {
        HudIcon(new Rect2(center - 43, 14, 19, 19), icon);
        Text(center - 19, 29, label, _muted, 15);
    }

    private void DrawMatchResources()
    {
        Panel(StockRect);
        DrawStockRow(0, "gold", "金钱", _economy.Gold, _economy.GoldCap, _economy.GoldRate);
        DrawStockRow(1, "wood", "木材", _economy.Wood, _economy.Capacity, _economy.WoodRate);
        DrawStockRow(2, "stone", "石头", _economy.Stone, _economy.Capacity, _economy.StoneRate);
        DrawStockRow(3, "iron", "铁", _economy.Iron, _economy.Capacity, _economy.IronRate);
        DrawStockRow(4, "oil", "石油", _economy.Oil, _economy.Capacity, _economy.OilRate);
        DrawSupplyRow(5, "workers", "工人", _economy.Workers, _economy.WorkersUsed);
        DrawSupplyRow(6, "food", "食物", _economy.Food, _economy.FoodUsed);
        DrawSupplyRow(7, "energy", "电力", _economy.Energy, _economy.EnergyUsed);
    }

    private void DrawStockRow(int index, string icon, string name, int value, int max, int rate)
    {
        var row = ResourceRow(index);
        float y = row.Position.Y;
        var tint = value > max ? Warning : Materials[index];
        DrawResourceTrack(y, icon, value, max, tint, BarEmpty);
        string number = value.ToString(), capacity = $" / {max}";
        int font = ScaleNumber(number + capacity, 99, 16);
        Text(1429, y + 24, number, tint, font);
        Text(1429 + HeaderWidth(number, font), y + 24, capacity, _muted, font);
        string signedRate = rate.ToString("+#;-#;0");
        HeaderRight(1569, y + 24, signedRate, rate > 0 ? MatchMint : rate < 0 ? Warning : _muted,
            ScaleNumber(signedRate, 41, 15));
        string tip = index == 0
            ? $"金钱 {value}/{max} · 每 30 秒净税收 {signedRate}"
            : $"{name} {value}/{max} · 每轮净产量 {signedRate}，按设施独立计时";
        if (index == 0 && _economy.MineGoldRate > 0) tip += $" · 每轮矿金 +{_economy.MineGoldRate}";
        AddSlot(row, 0, tip);
    }

    private void DrawSupplyRow(int index, string icon, string name, int available, int used)
    {
        var row = ResourceRow(index);
        float y = row.Position.Y;
        var tint = available < 0 ? Warning : available == 0 ? MatchGold : MatchMint;
        DrawRect(row.Grow(-1), new Color(available < 0 ? "462c28" : available == 0 ? "35342a" : "183433"));
        if (index == 5) DrawRect(new Rect2(row.Position.X, y, row.Size.X, 1), HeaderDivider);
        DrawResourceTrack(y, icon, available, available + used, tint, new Color("536e7b"));
        Text(1429, y + 24, available.ToString(), tint, 18);
        string count = used.ToString();
        int font = ScaleNumber(count, 37, 16);
        HudIcon(new Rect2(1551 - HeaderWidth(count, font), y + 11, 13, 14), "lock");
        HeaderRight(1569, y + 24, count, _muted, font);
        AddSlot(row, 0, $"{name} · 可用 {available} · 已用 {used}");
    }

    private Rect2 ResourceRow(int index)
    {
        var row = new Rect2(1328, 24 + index * 36, 246, 36);
        if (index > 0) DrawRect(new Rect2(row.Position, new Vector2(row.Size.X, 1)), BarEmpty);
        return row;
    }

    private void DrawResourceTrack(float y, string icon, int value, int max, Color tint, Color empty)
    {
        HudIcon(new Rect2(1331, y + 6, 25, 24), icon);
        DrawRect(new Rect2(1362, y + 13, 60, 12), BarEmpty);
        DrawRect(new Rect2(1363, y + 14, 58, 10), empty);
        float fill = max > 0 ? 58 * Math.Clamp(value / (float)max, 0, 1) : 0;
        if (fill > 0)
        {
            DrawRect(new Rect2(1363, y + 14, fill, 10), tint.Darkened(0.2f));
            DrawRect(new Rect2(1363, y + 14, fill, 4), tint);
        }
        for (int i = 1; i < 5; i++)
            DrawRect(new Rect2(1363 + i * 11.6f, y + 14, 1, 10), new Color("08191a80"));
        DrawRect(new Rect2(1362, y + 25, 60, 1), HeaderDivider);
        DrawRect(new Rect2(1530, y + 8, 1, 20), HeaderDivider);
    }

    private float HeaderWidth(string text, int font) => _font.GetStringSize(text, fontSize: font).X;
    private int ScaleNumber(string text, float width, int font) =>
        Math.Clamp((int)MathF.Floor(font * width / Mathf.Max(1, HeaderWidth(text, font))), 9, font);
    private void HeaderCentered(float center, float y, string text, Color color, int font) =>
        Text(center - HeaderWidth(text, font) / 2, y, text, color, font);
    private void HeaderRight(float right, float y, string text, Color color, int font) =>
        Text(right - HeaderWidth(text, font), y, text, color, font);
}
