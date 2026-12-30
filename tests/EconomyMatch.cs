using Godot;
using System;
using System.Linq;

// One legal opening for both seats, driven exclusively by player commands.
// Repeat the same orders in-process for fast checks and over TCP for acceptance.
public partial class EconomyMatch : Node
{
    // Keep the original remote-outpost layout as a full-map configuration regression.
    internal static UnitRules WideGrid { get; } = UnitRules.Default.WithPowerGrid(new(200, 8));

    private const int ReadyTurn = 86;

    public static int Issue(UnitWorld world, int player, Action<IWorldCommand> send)
    {
        if (world.Tick % EconomyRules.Period != 0 || world.Wave != 1 || world.Phase != DefensePhase.Preparing) return 0;
        int turn = world.Tick / EconomyRules.Period;
        int seq = turn * 128;
        int start = seq;
        int x = player == 1 ? 90 : 12;

        void Build(BuildingKind kind, int col, int row) =>
            send(new BuildCommand(player, ++seq, BuildAction.Place, kind, new Vector2I(col, row)));
        void Houses(int first, int count)
        {
            // Two 2x10 blocks, separated by one walkable row.
            for (int i = first; i < first + count; i++)
                Build(BuildingKind.Tent, x + i % 10 * 2, 54 + i / 10 * 2 + i / 20);
        }
        void Hunters(int first, int count)
        {
            // Keep separate hunting grounds around the single-cell cabins.
            for (int i = first; i < first + count; i++)
                Build(BuildingKind.Hunter, x + (i + 1) % 4 * 8, i < 3 ? 66 : 49);
        }
        void Queue(Product product)
        {
            var kind = EconomyRules.Item(product).Facility;
            var facility = world.Buildings.Values.Single(b => b.OwnerId == player && b.Definition.Kind == kind);
            send(new ProductionCommand(player, ++seq, facility.Id, ProductionAction.Queue, product));
        }

        switch (turn)
        {
            case 0: Houses(0, 3); break;
            case 2: Build(BuildingKind.Sawmill, x, 70); break;
            case 3: Hunters(0, 1); break;
            case 4: Build(BuildingKind.Quarry, x + 3, 70); break;
            case 5: Houses(3, 4); break;
            case 6:
                Hunters(1, 2);
                // Separate fishing grounds on opposite shores of the central lake.
                if (player == 1) Build(BuildingKind.Fisher, 58, 69);
                else Build(BuildingKind.Fisher, 52, 60);
                break;
            case 7: Houses(7, 5); break;
            case 8: Build(BuildingKind.Mill, x + 6, 70); break;
            case 9: Hunters(3, 2); break;
            case 10: Build(BuildingKind.Barracks, player == 1 ? 70 : 60, 71); break;
            case 11: Houses(12, 5); break;
            case 12: Hunters(5, 2); break;
            case 13: Build(BuildingKind.Workshop, x + 9, 70); break;
            case 14: Houses(17, 4); break;
            case 15: Build(BuildingKind.Mill, x + 14, 70); break;
            case 16: Queue(Product.Farms); break;
            case 19: Build(BuildingKind.Farm, x, 75); break;
            case 20: Queue(Product.Snipers); break;
            case 21: Houses(21, 10); break;
            case 22: Build(BuildingKind.Farm, x + 7, 75); break;
            case 24: Houses(31, 9); break;
            case 25: Build(BuildingKind.Farm, x + 14, 75); break;
            case 26: Queue(Product.Ballista); break;
            case 30: Build(BuildingKind.Tower, player == 1 ? 66 : 60, 57); break;
            case 32: Build(BuildingKind.Tower, player == 1 ? 70 : 60, 67); break;
        }

        if (turn is >= 34 and < 79)
            Queue(turn < 40 ? Product.Ranger : turn < 69 ? Product.Soldier : Product.Sniper);
        if (turn is >= 35 and <= 82)
        {
            // Move new recruits away from the exits without disturbing the front ranks.
            var soldiers = world.Units.Values.Where(u => u.OwnerId == player && u.Position.Y >= 69)
                .OrderBy(u => u.Id).Select(u => u.Id).ToArray();
            if (soldiers.Length != 0)
                send(new MoveCommand(player, ++seq, soldiers, new Vector2(player == 1 ? 68 : 62, 65)));
        }
        // Ore is walkable, but cannot carry walls. Cover the gaps from outside
        // the two central veins while the barracks are still producing.
        if (turn is >= 35 and <= 40)
        {
            int col = 60 + (turn - 35) * 2;
            for (int xWall = col; xWall < col + 2; xWall++)
            for (int depth = 0; depth < 2; depth++)
            {
                int yWall = player == 1 ? 51 + depth : 75 + depth;
                if (world.CheckPlacement(player, BuildingKind.Wall, new(xWall, yWall)) == CommandResult.Success)
                    Build(BuildingKind.Wall, xWall, yWall);
            }
        }
        // Leave a firing lane around the two headquarters. Both seats pay for
        // their section of wall in batches as wood comes in.
        if (turn is >= 41 and <= 73)
        {
            int row = turn - 41;
            for (int depth = 0; depth < 2 && (player == 1 || row < 29); depth++)
            {
                Vector2I wall = player == 1
                    ? row < 13 ? new(74 + depth, 55 + row) : new(56 + row - 13, 68 + depth)
                    : row < 18 ? new(56 + row, 55 + depth) : new(56 + depth, 57 + row - 18);
                if (wall.Y >= 68 && wall.X is 62 or 71) continue;
                if (world.CheckPlacement(player, BuildingKind.Wall, wall) == CommandResult.Success)
                    Build(BuildingKind.Wall, wall.X, wall.Y);
            }
        }
        if (turn is >= 74 and < 82)
        {
            int distance = 8 + (turn - 74) * 5;
            int lane = player == 1 ? 68 : 58;
            foreach (Vector2I post in new Vector2I[] { new(lane, distance), new(lane, 128 - distance), new(distance, lane), new(128 - distance, lane) })
                if (world.CheckPlacement(player, BuildingKind.Wall, post) == CommandResult.Success)
                    Build(BuildingKind.Wall, post.X, post.Y);
        }
        if (turn == 83)
        {
            int index = 0;
            foreach (var unit in world.Units.Values.Where(u => u.OwnerId == player).OrderBy(u => u.Id))
            {
                int rank = 2 * index++ + player - 1;
                Vector2 goal = (rank % 4) switch
                {
                    0 => new(72.3f + rank / 4 % 4 * 0.4f, 60.2f + rank / 16 * 0.5f),
                    1 => new(61.4f + rank / 4 % 10 * 1.05f, 58.8f + rank / 40 * 0.45f),
                    2 => new(65.75f + rank / 4 % 10 * 0.7f, 64.2f + rank / 40 * 0.55f),
                    _ => new(58.4f + rank / 40 * 0.45f, 58.25f + rank / 4 % 10 * 0.8f)
                };
                send(new MoveCommand(player, ++seq, [unit.Id], goal));
            }
        }
        if (turn == 84)
            for (int y = 68; y <= 69; y++)
            {
                int lane = player == 1 ? 71 : 62;
                if (world.CheckPlacement(player, BuildingKind.Wall, new(lane, y)) == CommandResult.Success)
                    Build(BuildingKind.Wall, lane, y);
            }
        if (turn == 85)
            send(new HoldCommand(player, ++seq, world.Units.Values.Where(u => u.OwnerId == player).Select(u => u.Id).ToArray()));
        if (turn == ReadyTurn)
        {
            CheckOpening(world, player);
            send(new ReadyCommand(player, ++seq, world.Wave));
        }
        return seq == start ? 0 : seq;
    }

    public static void CheckOpening(UnitWorld world, int player)
    {
        var account = world.Economy(player);
        if (!account.Unlocked(Product.Farms) || !account.Unlocked(Product.Snipers) ||
            !account.Unlocked(Product.Ballista) || account.Workers < 0 || account.Energy < 0 || account.Food < 0 ||
            world.Units.Values.Count(u => u.OwnerId == player) != 50 ||
            world.Buildings.Values.Count(b => b.OwnerId == player && b.Definition.Kind == BuildingKind.Tower && b.Complete) != 2 ||
            !world.Buildings.Values.Any(b => b.OwnerId == player && b.Definition.Kind == BuildingKind.Fisher && b.Complete && b.Harvest.Food > 0))
            throw new Exception($"Incomplete economy opening for P{player} at {world.Tick}: {account}");
    }

    public static void Reinforce(UnitWorld world, Action<IWorldCommand> send)
    {
        if (world.Wave < 4 || world.Phase != DefensePhase.Fighting || world.Tick % 40 != 0) return;
        if (!world.Buildings.TryGetValue(world.BaseId, out var hq)) return;
        if (hq.Health == hq.Definition.MaxHealth) return;
        var closest = world.Units.Values.Where(u => u.IsZombie)
            .MinBy(u => u.Position.DistanceSquaredTo(new Vector2(70, 62)));
        if (closest == null || closest.Position.DistanceTo(new Vector2(70, 62)) > 6) return;
        var ids = world.Units.Values.Where(u => u.CanControl(1)).Select(u => u.Id).ToArray();
        if (ids.Length > 0)
            send(new MoveCommand(1, world.Tick, ids, closest.Position, Kind: UnitOrderKind.AttackMove));
    }

    public static void Watch(UnitWorld world)
    {
        world.Resolved += (command, result) =>
        {
            if (result != CommandResult.Success)
                throw new Exception($"Order failed at {world.Tick}: {command} => {result}, {world.Economy(command.PlayerId)}");
        };
    }

    public override void _Ready()
    {
        try
        {
            var world = new UnitWorld(new TestMap(), rules: WideGrid);
            world.StartEconomy(true, HordeDifficulty.Trial);
            Watch(world);
            while (!world.MatchFinished && world.Tick < ReadyTurn * EconomyRules.Period + 16_000)
            {
                // Match the TCP fixture, where the host waits for P2 before submitting P1.
                Issue(world, 2, world.Submit);
                Issue(world, 1, world.Submit);
                Reinforce(world, world.Submit);
                world.Step();
            }
            GD.Print($"ZD_ECONOMY_MATCH phase={world.Phase} tick={world.Tick} wave={world.Wave} " +
                $"guards={world.Units.Count - world.ZombieCount} hq={world.BaseHealth}/{world.SecondBaseHealth}");
            if (world.Phase != DefensePhase.Victory) throw new Exception("Economy match failed");
            GetTree().Quit();
        }
        catch (Exception e)
        {
            GD.PrintErr("ZD_ECONOMY_MATCH_FAILED ", e);
            GetTree().Quit(1);
        }
    }
}
