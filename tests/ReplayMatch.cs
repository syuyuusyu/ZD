using Godot;
using System;
using System.Linq;

internal sealed class ReplayMatch
{
    internal const int OpeningSequence = 500;
    private int _sequence = OpeningSequence;
    private int _lastResponse;

    internal static UnitWorld Create(TestMap map)
    {
        var world = new UnitWorld(map);
        world.StartCooperativeDefense();
        return world;
    }

    internal void Issue(UnitWorld world, Action<IWorldCommand> submit)
    {
        if (world.Tick == 0)
        {
            IssueOpening(world, 1, submit);
            IssueOpening(world, 2, submit);
            return;
        }

        if (world.Tick == 1)
            Require(HasBothTowers(world), "Both players must build a tower through their own command stream");
        IssueReinforcements(world, submit);
    }

    internal static void IssueOpening(UnitWorld world, int owner, Action<IWorldCommand> submit)
    {
        int sequence = 0;
        Perimeter(world, owner, ref sequence, submit);
        Deploy(world, owner, sequence, submit);
    }

    internal void IssueReinforcements(UnitWorld world, Action<IWorldCommand> submit)
    {
        if (world.Phase == DefensePhase.Preparing && world.Wave > 1 && world.SecondsLeft == 15 && world.Tick % 20 == 0)
            Perimeter(world, 1, ref _sequence, submit);
        if (world.Wave == 5 && world.Tick - _lastResponse >= 100 && world.Events.FirstOrDefault(e =>
            e.Kind == CombatEventKind.Damage && e.TargetId == world.BaseId)
            is { SourceId: > 0 } hit)
        {
            _lastResponse = world.Tick;
            int[] ids = world.Units.Values.Where(u => u.CanControl(1)).Select(u => u.Id).ToArray();
            submit(new MoveCommand(1, ++_sequence, ids, hit.From, Kind: UnitOrderKind.AttackMove));
        }
    }

    internal static bool HasBothTowers(UnitWorld world) =>
        world.Buildings.Values.Where(b => b.Definition.Kind == BuildingKind.Tower)
            .Select(b => b.OwnerId).Distinct().Count() == 2;

    internal static void Check(UnitWorld world)
    {
        Require(world.Phase == DefensePhase.Victory,
            $"Defeat at wave {world.Wave}, soldiers={world.Units.Count - world.ZombieCount}");
        Require(world.Wave == 5 && world.TotalSpawned == 1850, "Did not complete all five real waves");
        Require(world.PendingSpawns == 0 && world.AssaultCount == 0, "Assault zombies remain after victory");
        Require(world.BaseHealth > 0 || world.SecondBaseHealth > 0, "Victory requires at least one surviving command center");
        Require(world.Points(1) < 800 && world.Points(2) < 800, "Both players must pay for their construction");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Perimeter(UnitWorld world, int owner, ref int next, Action<IWorldCommand> submit)
    {
        int sequence = next;
        int budget = world.Points(owner);
        void Build(BuildingKind kind, int x, int y)
        {
            var origin = new Vector2I(x, y);
            int cost = BuildingDefinition.For(kind).Cost;
            if (budget >= cost && world.CheckPlacement(owner, kind, origin) == CommandResult.Success)
            {
                submit(new BuildCommand(owner, ++sequence, BuildAction.Place, kind, origin));
                budget -= cost;
            }
        }

        void Wall(int x, int y) => Build(BuildingKind.Wall, x, y);

        // Outlying wall posts draw some attackers away from each column, spreading
        // out the arrival times of the fast final wave. P2 extends the outer rows.
        void Outposts(int start)
        {
            for (int edge = start; edge >= start - 10; edge -= 5)
            for (int x = 58; x <= 68; x += 10)
            {
                Wall(x, edge);
                Wall(x, TestMap.Size - edge);
                Wall(edge, x);
                Wall(TestMap.Size - edge, x);
            }
        }

        bool coop = world.SecondBaseId != 0;
        if (owner == 1)
        {
            bool final = world.Wave == 5;
            for (int x = 63; x < 76; x++)
            {
                for (int y = final ? 55 : 57; y <= 58; y++) Wall(x, y);
                // Leave a route for P2's troops to enter from the south.
                if (!coop || world.Wave > 1)
                    for (int y = 66; y <= (final ? 69 : 67); y++) Wall(x, y);
            }
            for (int y = 59; y <= 67; y++)
            {
                if (final)
                {
                    if (coop) Wall(64, y);
                    Wall(63, y);
                    Wall(62, y);
                }
                Wall(74, y);
                Wall(75, y);
            }
            if (final) Outposts(28);
        }
        else
        {
            Outposts(13);
            for (int x = 59; x <= 63; x++)
                for (int y = 54; y <= 58; y++) Wall(x, y);
            for (int x = 57; x <= 59; x++)
                for (int y = 59; y <= 64; y++) Wall(x, y);
            for (int x = 62; x <= 69; x++)
                for (int y = 55; y <= 56; y++) Wall(x, y);
            for (int x = 65; x <= 74; x++)
                for (int y = 68; y <= 69; y++) Wall(x, y);
        }
        if (coop && world.Wave == 1) Build(BuildingKind.Tower, owner == 1 ? 74 : 62, 73);
        next = sequence;
    }

    private static void Deploy(UnitWorld world, int owner, int sequence, Action<IWorldCommand> submit)
    {
        var ids = world.Units.Values.Where(u => u.CanControl(owner))
            .OrderByDescending(u => u.Position.X).Select(u => u.Id).ToArray();
        // Cover the east passage, north wall and southern line with the two armies combined.
        bool coop = world.SecondBaseId != 0;
        int east = coop ? 22 : 19;
        int north = coop ? 35 : 34;
        for (int i = 0; i < ids.Length; i++)
        {
            int slot = i + (owner - 1) * ids.Length;
            int row = slot < east ? slot : slot < east + north ? slot - east : slot - east - north;
            Vector2 goal = slot < east ? new(72.25f + row % 4 * 0.42f, 60.3f + row / 4 * 0.54f) :
                slot < east + north ? new(65.2f + row % 11 * 0.4f, 59.25f + row / 11 * 0.36f) :
                new(65.85f + row % 15 * 0.5f, 64.25f + row / 15 * 0.45f);
            int order = i == ids.Length - 1 ? OpeningSequence : ++sequence;
            submit(new MoveCommand(owner, order, [ids[i]], goal));
        }
    }
}
