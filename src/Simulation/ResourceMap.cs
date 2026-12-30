using Godot;

public sealed partial class TestMap
{
    private static readonly Vector2I[] Deposits =
    [
        new(54, 51), new(81, 55), new(36, 60), new(118, 69), new(64, 92), new(53, 15)
    ];
    public static System.ReadOnlySpan<Vector2I> OilDeposits => Deposits;
    internal bool BuildingTrial { get; init; }

    // Only the economy scenario uses this layout. Paint once before the first
    // navigation query and before LAN starts collecting incremental edits.
    internal void AddResourcePatches()
    {
        if (RandomEconomy) return;
        if (BuildingTrial)
        {
            BuildingTestMap.Paint(_cells);
            Version++;
            TerrainVersion++;
            return;
        }
        void Patch(int x, int y, params string[] rows)
        {
            for (int j = 0; j < rows.Length; j++)
            for (int i = 0; i < rows[j].Length; i++)
            {
                if (_cells[x + i, y + j] != Terrain.Grass) continue;
                _cells[x + i, y + j] = rows[j][i] switch
                {
                    'T' => Terrain.Forest,
                    'S' => Terrain.Stone,
                    'I' => Terrain.Iron,
                    'G' => Terrain.Gold,
                    'O' => Terrain.Oil,
                    _ => Terrain.Grass
                };
            }
        }

        // Lakeside wood, the ridge to the east, and two open, mixed veins
        // within walking distance of the starting headquarters.
        Patch(52, 54, "..TT...", ".TTTT..", "TTTTTT.", ".TTTTTT", "..TTTTT", "....TTT");
        Patch(73, 52, "..TTTT.", ".TTTTTT", "...TTTT", "..TTTT.", "...TTT.", "....T..");
        Patch(74, 66, "..TTTT..", ".TTTTTT.", "TTTTTTTT", ".TTTTT..", "...TT...");
        Patch(53, 72, "..TTT..", ".TTTTT.", "TTTTTT.", ".TTTT..", "...T...");
        Patch(60, 53, ".SSS..II", "SSSS..II", "SS...III", ".S...I..");
        Patch(72, 62, ".SSS", "SSSS", ".S..", ".I..", "III.", ".II.");
        Patch(63, 67, ".SS...I", "SSS..II", ".SS.III", "..S..I.");
        // A mixed northern deposit and a small gold seam on the south shore.
        Patch(63, 51, ".GG.", "GGG.", ".G..");
        Patch(57, 70, ".GG.", "GGG.", ".G..");

        // Two equivalent expansion sites with a clearing between timber and ore.
        foreach (int x in new[] { 12, 90 })
            Patch(x - 3, 67, "..TTTT....", ".TTTTSSSS.", "TTTTSSSSSS",
                "TTT.......", "TTT.......", "TT..IIIIII", ".....IIII.");

        // Broken tree lines and separate stone/iron deposits around the outer map.
        // Keep roads through the middle of each front open for both armies.
        void Grove(int x, int y)
        {
            Patch(x, y, "..TT..T....", ".TTTTTTTT..", "TTTTTTTTTT.", ".TTTTTTTTTT",
                "...TTTT.TT.", "..TTTT.....", "....T......");
        }
        void Stone(int x, int y) => Patch(x, y, ".SS..", "SSSS.", ".SSSS", "...S.");
        void Iron(int x, int y) => Patch(x, y, "..II.", ".IIII", "III..", ".I...");
        foreach (var (x, y) in new (int, int)[]
        {
            (5, 16), (24, 7), (47, 17), (75, 8), (99, 13), (114, 31),
            (3, 37), (46, 41), (78, 37), (95, 30), (101, 42),
            (25, 81), (46, 79), (77, 82), (110, 78), (7, 95), (30, 105),
            (46, 114), (69, 106), (88, 115), (111, 100)
        }) Grove(x, y);
        Stone(14, 13); Iron(34, 14); Stone(52, 27); Iron(81, 21); Stone(100, 23); Iron(117, 10);
        Stone(8, 31); Iron(49, 35); Stone(81, 45); Iron(111, 41);
        Stone(43, 58); Iron(42, 72); Stone(83, 58); Iron(83, 72);
        Iron(21, 86); Stone(36, 91); Iron(51, 89); Stone(76, 94); Iron(110, 90);
        Stone(9, 107); Iron(27, 115); Stone(44, 103); Iron(81, 114); Stone(105, 109);
        foreach (var (x, y) in new (int, int)[]
        {
            (21, 12), (68, 24), (100, 29), (12, 49), (45, 46),
            (110, 61), (31, 77), (94, 82), (16, 106), (64, 102), (116, 116)
        }) Patch(x, y, ".GG.", "GGG.", "..G.");

        // Oil fields are 2×2. The two close to headquarters are reachable by a relay.
        foreach (var origin in OilDeposits) Patch(origin.X, origin.Y, "OO", "OO");

        // Irregular dry clearings. Keep shorelines, mineral seams and forests intact.
        void Dirt(int cx, int cy, int rx, int ry)
        {
            for (int y = -ry; y <= ry; y++)
            for (int x = -rx; x <= rx; x++)
            {
                var cell = new Vector2I(cx + x, cy + y);
                if (!Contains(cell) || this[cell] != Terrain.Grass) continue;
                int edge = (cell.X * 31 + cell.Y * 17 + cell.X * cell.Y) % 19;
                if (100 * (x * x * ry * ry + y * y * rx * rx) > (92 + edge) * rx * rx * ry * ry) continue;
                _cells[cell.X, cell.Y] = Terrain.Dirt;
            }
        }
        foreach (var (x, y) in new (int, int)[]
        {
            (16, 7), (41, 17), (65, 8), (90, 20), (117, 14),
            (6, 31), (39, 34), (62, 33), (88, 38), (108, 33),
            (17, 49), (41, 64), (80, 56), (121, 65),
            (5, 88), (31, 85), (50, 78), (73, 88), (104, 87),
            (18, 110), (46, 100), (68, 117), (92, 111), (120, 107)
        }) Dirt(x, y, 8 + x % 5, 6 + y % 4);
        Dirt(64, 59, 5, 2);
        Dirt(73, 65, 4, 2);
        Dirt(62, 68, 2, 2);
        Version++;
        TerrainVersion++;
    }
}
