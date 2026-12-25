using Godot;
using System;
using System.Linq;

// Deterministic inputs used by replay tests. Each call to Create owns its map and world.
internal static class ReplayScenarios
{
    internal static UnitWorld Create(string name, TestMap map)
    {
        var world = new UnitWorld(map);
        switch (name)
        {
            case "abilities":
                SpawnAbilities(world);
                break;
            case "coop":
                world.StartCooperativeDefense();
                break;
            case "orders":
                for (int i = 0; i < 100; i++)
                    world.Spawn(1, new Vector2(44.5f + i % 10 * 0.55f, 73.5f + i / 10 * 0.55f));
                world.SpawnZombie(new Vector2(67.5f, 82.5f));
                world.SpawnZombie(new Vector2(70.5f, 83.5f));
                break;
            case "aggro":
                world.Spawn(1, new Vector2(65.5f, 82.5f));
                world.Spawn(1, new Vector2(66.5f, 82.5f));
                world.SpawnZombie(new Vector2(68.5f, 82.5f));
                world.SpawnZombie(new Vector2(76.5f, 82.5f));
                break;
            case "roam":
                SpawnZombies(world, map, 1000, false, 731);
                break;
            case "horde":
                world.StartDefense();
                for (int i = 0; i < 100; i++)
                    world.Spawn(1, new Vector2(60.1f + i % 10 * 0.76f, 60.1f + i / 10 * 0.76f),
                        UnitWorld.DefenderInRow(i / 10));
                SpawnZombies(world, map, 10000, true, 947);
                break;
            default:
                throw new ArgumentException($"Unknown replay scenario: {name}", nameof(name));
        }
        return world;
    }

    // Isolated encounters, also used to check the TCP client's live state.
    internal static void SpawnAbilities(UnitWorld world)
    {
        world.Spawn(1, new Vector2(10, 10), UnitType.Flamer);
        world.Spawn(2, new Vector2(11, 10));
        world.SpawnZombie(new Vector2(13, 10), type: UnitType.Chubby);
        world.Spawn(2, new Vector2(32, 10), UnitType.RocketTrooper);
        world.SpawnZombie(new Vector2(33, 10));
        world.SpawnZombie(new Vector2(41, 10), type: UnitType.Chubby);
        var sniper = world.Spawn(1, new Vector2(55, 10), UnitType.Sniper);
        sniper.Experience = sniper.Definition.VeteranThreshold - 1;
        world.SpawnZombie(new Vector2(59, 10));
        world.Spawn(1, new Vector2(78, 10), UnitType.Mech);
        world.SpawnZombie(new Vector2(83, 10));
        world.SpawnZombie(new Vector2(83, 10.5f));
        world.Spawn(2, new Vector2(100, 10), UnitType.Mutant);
        world.SpawnZombie(new Vector2(101, 10));
        world.SpawnZombie(new Vector2(101, 10.5f));
    }

    internal static void Issue(string name, UnitWorld world, Action<IWorldCommand> submit,
        Action<Vector2I, TerrainEdit> edit)
    {
        int tick = world.Tick + 1;
        int seq = tick * 10;
        if (name is "horde" or "roam") return;
        int[] soldiers = world.Units.Values.Where(u => u.CanControl(1)).Select(u => u.Id).ToArray();
        switch (name)
        {
            case "abilities":
                if (tick == 2)
                {
                    submit(new MoveCommand(1, 1, [1], new Vector2(3, 38), Kind: UnitOrderKind.ForceMove));
                    submit(new MoveCommand(2, 1, [2], new Vector2(11, 27), Kind: UnitOrderKind.ForceMove));
                }
                break;
            case "orders":
                if (tick == 1)
                {
                    submit(new MoveCommand(1, seq + 1, soldiers, new Vector2(63.5f, 66.5f)));
                    submit(new BuildCommand(1, seq + 2, BuildAction.Place, BuildingKind.Wall, new Vector2I(64, 84)));
                }
                if (tick == 8) edit(new Vector2I(59, 66), TerrainEdit.BuildBridge);
                if (tick == 25)
                    submit(new MoveCommand(1, seq + 1, soldiers, new Vector2(67.5f, 82.5f), Kind: UnitOrderKind.ForceMove));
                if (tick == 50)
                    submit(new MoveCommand(1, seq + 1, soldiers, new Vector2(65.5f, 82.5f), Kind: UnitOrderKind.AttackMove));
                if (tick == 75) submit(new HoldCommand(1, seq + 1, soldiers));
                if (tick == 90) submit(new StopCommand(1, seq + 1, soldiers));
                if (tick == 100)
                    submit(new BuildCommand(1, seq + 1, BuildAction.Demolish, BuildingId: world.Buildings.Values.Single(b => b.Definition.Kind == BuildingKind.Wall).Id));
                if (tick == 120) edit(new Vector2I(59, 66), TerrainEdit.RemoveBridge);
                if (tick == 130) edit(new Vector2I(40, 31), TerrainEdit.Dig);
                if (tick == 155) edit(new Vector2I(44, 32), TerrainEdit.PlaceRock);
                if (tick == 170) edit(new Vector2I(44, 32), TerrainEdit.Dig);
                if (tick == 180)
                    submit(new MoveCommand(1, seq + 1, soldiers, new Vector2(67.5f, 82.5f)));
                break;
            case "aggro":
                if (tick == 1)
                {
                    // Two runners cross. The zombie should switch before either runner fires.
                    submit(new MoveCommand(1, 1, [1], new Vector2(75.5f, 82.5f), Kind: UnitOrderKind.ForceMove));
                    submit(new MoveCommand(1, 2, [2], new Vector2(53.5f, 82.5f), Kind: UnitOrderKind.ForceMove));
                }
                if (tick == 12) submit(new StopCommand(1, 3, soldiers));
                break;
            case "coop":
                int id = world.Units.Values.First(u => u.CanControl(2)).Id;
                var gate = new Vector2I(59, 65);
                if (tick == 1)
                {
                    var target = new Vector2(65, 65);
                    submit(new MoveCommand(2, 1, [id], target));
                    submit(new MoveCommand(2, 2, [id], target + Vector2.Down, true, UnitOrderKind.ForceMove));
                    submit(new MoveCommand(2, 3, [id], target + Vector2.Right, true, UnitOrderKind.AttackMove));
                    submit(new StopCommand(2, 3, [id])); // Duplicate must not clear the queue.
                    var wall = new BuildCommand(2, 4, BuildAction.Place, BuildingKind.Wall, new Vector2I(82, 82));
                    submit(wall);
                    submit(wall with { PlayerId = 1, Sequence = 1 });
                }
                if (tick == 2)
                {
                    submit(new MoveCommand(2, 5, [id], (Vector2)gate + Vector2.One / 2));
                    submit(new ReadyCommand(2, 6, 1));
                }
                if (tick == 20) submit(new StopCommand(2, 7, [id]));
                if (tick == 21) edit(gate, TerrainEdit.BuildBridge);
                if (tick == 22) submit(new ReadyCommand(1, 2, 1));
                break;
            default:
                throw new ArgumentException($"Unknown replay scenario: {name}", nameof(name));
        }
    }

    internal static void Check(string name, UnitWorld world, TestMap map)
    {
        int soldiers = world.Units.Values.Count(u => !u.IsZombie);
        int zombies = world.Units.Values.Count(u => u.IsZombie);
        if (world.Units.Values.Any(u => !map.IsWalkable((Vector2I)u.Position)))
            throw new Exception($"{name}: unit ended on blocked terrain");
        switch (name)
        {
            case "abilities":
                if (!world.Units[7].Veteran || world.Units.Values.Any(u => u.Burning) ||
                    world.Units[2].HealthHundredths <= 10600)
                    throw new Exception("abilities: promotion, burn expiry or passive healing");
                break;
            case "orders":
                if (soldiers != 100 || zombies != 0 || world.Points(1) != 495)
                    throw new Exception($"orders: population/tick mismatch soldiers={soldiers} zombies={zombies} tick={world.Tick}");
                if (world.Buildings.Count != 0 || map.TerrainVersion != 5 || map[new Vector2I(59, 66)] != Terrain.Water ||
                    map[new Vector2I(40, 31)] != Terrain.Grass || map[new Vector2I(44, 32)] != Terrain.Grass)
                    throw new Exception("orders: construction/demolition or terrain edits did not resolve");
                break;
            case "aggro":
                if (soldiers != 2 || zombies != 0)
                    throw new Exception($"aggro: soldiers={soldiers} zombies={zombies}");
                break;
            case "coop":
                var unit = world.Units.Values.First(u => u.CanControl(2));
                if (unit.Destination.HasValue || map[new Vector2I(59, 65)] != Terrain.Bridge ||
                    world.Phase != DefensePhase.Fighting || world.TotalSpawned != 50 ||
                    world.Points(2) != 795 || world.Points(1) != 800)
                    throw new Exception("coop: stopped order, build race or ready command");
                break;
            case "roam":
                if (zombies != 1000 || !world.Units.Values.Any(u => u.State == ZombieState.Wander && u.NextWanderTick > world.Tick))
                    throw new Exception("roam: missing wander decisions");
                break;
            case "horde":
                if (world.Tick != Duration(name) || world.AssaultCount != zombies || zombies is <= 0 or >= 10000 ||
                    world.BaseHealth <= 0 || !world.Units.Values.Any(u => u.State == ZombieState.Assault && u.Position != u.PreviousPosition))
                    throw new Exception($"horde: troops={soldiers} zombies={zombies} tick={world.Tick} hp={world.BaseHealth}");
                break;
            default:
                throw new ArgumentException($"Unknown replay scenario: {name}", nameof(name));
        }
    }

    internal static int Duration(string name) => name switch
    {
        "orders" => 400,
        "coop" => 40,
        "aggro" => 160,
        "roam" => 120,
        "horde" => 120,
        "abilities" => 160,
        _ => throw new ArgumentException($"Unknown replay scenario: {name}", nameof(name))
    };

    internal static void Observe(string name, UnitWorld world)
    {
        int lastSequence = 0;
        foreach (var e in world.Events)
        {
            if (e.Tick != world.Tick || e.Sequence <= lastSequence)
                throw new Exception($"{name}: combat events are not ordered at tick {world.Tick}");
            lastSequence = e.Sequence;
        }
        if (name == "abilities" && world.Tick == 1)
        {
            if (!world.Units[2].Burning || !world.Units[3].Burning || !world.Units[4].MeleeMode ||
                !world.Units[7].Veteran || world.Units[7].NextAttackTick != 45)
                throw new Exception("abilities: missed opening combat effects");
        }
        if (name == "abilities" && world.Tick == 61 && (world.Units[4].MeleeMode ||
            !world.Events.Any(e => e.Kind == CombatEventKind.Shot && e.SourceId == 4 && e.TargetId == 6 && e.Amount == 93)))
            throw new Exception($"abilities: rocket failed to switch back after three punches, next={world.Units[4].NextAttackTick}, target={world.Units[4].TargetId}, chubby={world.Units[6].Position}");
        if (name == "aggro")
        {
            if ((world.Tick == 1 && world.Units[3].TargetId != 2) || (world.Tick == 8 && world.Units[3].TargetId != 1))
                throw new Exception("aggro: expected nearest target switch");
            if ((world.Tick == 12 && !world.Events.Any(e => e.Kind == CombatEventKind.Shot)) ||
                (world.Tick == 13 && world.Units[4].State != ZombieState.Investigate))
                throw new Exception("aggro: no shot or missing noise investigation");
        }
        if (name == "coop")
        {
            var unit = world.Units.Values.First(u => u.CanControl(2));
            if (world.Tick == 1 && !unit.Orders.Select(o => o.Kind).SequenceEqual(
                new[] { UnitOrderKind.Move, UnitOrderKind.ForceMove, UnitOrderKind.AttackMove }))
                throw new Exception("coop: appended orders or duplicate");
            if (world.Tick == 19 && (!unit.Waiting || world.ReadyMask != 2))
                throw new Exception("coop: expected a waiting soldier and just one ready player");
        }
        if (name == "orders" && world.Tick == 1 && !world.Events.Any(e => e.Kind == CombatEventKind.Noise))
            throw new Exception("orders: construction did not produce noise");
    }

    private static void SpawnZombies(UnitWorld world, TestMap map, int count, bool assault, int seed)
    {
        var random = new Random(seed);
        for (int i = 0; i < count; i++)
        {
            Vector2 p;
            do
            {
                p = new Vector2(random.NextSingle() * (TestMap.Size - 1), random.NextSingle() * (TestMap.Size - 1));
            } while (!map.IsWalkable((Vector2I)p) || (assault &&
                (p.DistanceSquaredTo(new Vector2(70, 62)) < 19 * 19 ||
                 (p.X >= 92 && p.X < 103 && p.Y >= 90 && p.Y < 101))));
            world.SpawnZombie(p, assault);
        }
    }
}
