using Godot;
using System;
using System.IO;
using System.Linq;

public partial class VaultTests : Node
{
    private static readonly Vector2 Start = new(30.5f, 10.5f);
    private static readonly Vector2I First = new(31, 10);

    public override void _Ready()
    {
        try
        {
            var def = UnitDefinition.For(UnitType.Vaulter);
            Check((byte)UnitType.Vaulter == 12 && def is
                { IsZombie: true, MaxHealth: 120, MoveSpeed: 5, SightRange: 9, ExperienceReward: 10, Threat: 5 } &&
                def.Defense is { Physical: 10, Poison: 100 } &&
                def.Weapon is { AttackRange: 0.8f, Damage: 30, AttackTicks: 6, WindupTicks: 5 }, "Vaulter definition");
            CrossCompletedWalls();
            LandBesideSoldier();
            AttackBlockedWall();
            ChangeWallDuringVault();
            CompeteForLanding();
            ResumeAssault();
            CrossAssaultWalls();
            GD.Print("ZD_VAULT_OK");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_VAULT_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void Advance(UnitWorld world, int ticks)
    {
        for (int i = 0; i < ticks; i++) world.Step();
    }

    private static void Build(UnitWorld world, int layers)
    {
        for (int i = 0; i < layers; i++)
            world.Enqueue(new BuildCommand(1, i + 1, BuildAction.Place, BuildingKind.Wall, First + Vector2I.Right * i));
    }

    private static void CrossCompletedWalls()
    {
        foreach (int layers in new[] { 1, 2 })
        {
            var map = new TestMap();
            var world = new UnitWorld(map);
            Build(world, layers);
            Advance(world, BuildingDefinition.Wall.BuildTicks);
            Check(world.Buildings.Count == layers && world.Buildings.Values.All(b => b.Complete), "Wall setup");
            var zombie = world.SpawnZombie(Start, type: UnitType.Vaulter);
            var soldier = world.Spawn(1, new Vector2(35.5f, 10.5f));
            int version = map.Version;
            for (int i = 0; i < UnitWorld.VaultTicks; i++)
            {
                world.Step();
                Check(zombie.State == ZombieState.Vaulting && zombie.TargetId == map.BuildingAt(First) &&
                    zombie.Position == Start, "Lost first wall or moved before landing");
            }
            world.Step();
            var landing = Start + Vector2.Right * (layers + 1);
            Check(zombie.Position == landing && zombie.PreviousPosition == Start && zombie.TargetId == soldier.Id &&
                zombie.Health < zombie.Definition.MaxHealth, "Landing, damage or defender targeting");
            Check(world.QueryRadius(landing, 0.1f).Single() == zombie && map.Version == version &&
                map.TerrainVersion == 0 && world.Buildings.Values.All(b => b.Health == b.Definition.MaxHealth),
                "Vault changed walls, map or spatial occupancy");
            Advance(world, UnitWorld.VaultTicks + 1);
            Check(zombie.Position.X > landing.X && zombie.TargetId == soldier.Id, "Turned back after crossing");
        }
    }

    private static void AttackBlockedWall()
    {
        foreach (string obstacle in new[] { "packed", "third layer", "tower", "rock", "runner" })
        {
            var map = new TestMap();
            var world = new UnitWorld(map);
            Build(world, obstacle == "third layer" ? 3 : 2);
            var landing = new Vector2I(33, 10);
            if (obstacle == "packed")
                foreach (float x in new[] { 0.25f, 0.75f })
                foreach (float y in new[] { 0.25f, 0.75f })
                    world.Spawn(1, (Vector2)landing + new Vector2(x, y));
            if (obstacle == "tower") world.Enqueue(new BuildCommand(1, 3, BuildAction.Place, BuildingKind.Tower, landing));
            if (obstacle == "rock") world.EnqueueEdit(landing, TerrainEdit.PlaceRock);
            var type = obstacle == "runner" ? UnitType.Runner : UnitType.Vaulter;
            var attacker = world.SpawnZombie(Start, type: type);
            world.Step();
            int wall = map.BuildingAt(First);
            Check(attacker.State == ZombieState.Windup && attacker.TargetId == wall, $"Did not attack: {obstacle}");
            Advance(world, attacker.Weapon.WindupTicks);
            Check(world.Buildings[wall].Health == BuildingDefinition.Wall.MaxHealth - attacker.Weapon.Damage &&
                attacker.Position == Start, $"Wrong first-wall damage: {obstacle}");
        }
    }

    private static void LandBesideSoldier()
    {
        foreach (bool lateArrival in new[] { false, true })
        {
            var world = new UnitWorld(new TestMap());
            Build(world, 2);
            Advance(world, BuildingDefinition.Wall.BuildTicks);
            var attacker = world.SpawnZombie(Start, type: UnitType.Vaulter);
            if (lateArrival) Advance(world, UnitWorld.VaultTicks);
            var soldier = world.Spawn(1, new Vector2(33.5f, 10.5f));
            // A neighboring bucket can overlap the first off-center option.
            var neighbor = world.Spawn(1, new Vector2(33.2f, 11.05f));
            // This guard only constrains landing space. A later shot would draw retaliation.
            neighbor.NextAttackTick = world.Tick + UnitWorld.VaultTicks + attacker.Weapon.WindupTicks + 2;
            Advance(world, lateArrival ? 1 : UnitWorld.VaultTicks + 1);
            Check((Vector2I)attacker.Position == (Vector2I)soldier.Position &&
                attacker.Position.DistanceTo(soldier.Position) >= 0.4f &&
                attacker.Position.DistanceTo(neighbor.Position) >= 0.4f &&
                attacker.State == ZombieState.Windup && attacker.TargetId == soldier.Id,
                "No clear landing beside the soldier behind two walls");
            Advance(world, attacker.Weapon.WindupTicks);
            Check(soldier.HealthHundredths == 10200 && world.Buildings.Count == 2 &&
                world.Buildings.Values.All(b => b.Health == b.Definition.MaxHealth),
                "Melee after vaulting damaged the wrong target");
        }
    }

    private static void ChangeWallDuringVault()
    {
        foreach (string change in new[] { "remove second", "remove first", "replace first", "block landing" })
        {
            var map = new TestMap();
            var world = new UnitWorld(map);
            Build(world, 2);
            var zombie = world.SpawnZombie(Start, type: UnitType.Vaulter);
            Advance(world, UnitWorld.VaultTicks);
            Check(zombie.State == ZombieState.Vaulting, "Missing active vault");
            int first = map.BuildingAt(First);
            if (change == "block landing")
                world.EnqueueEdit(new Vector2I(33, 10), TerrainEdit.PlaceRock);
            else
                world.Enqueue(new BuildCommand(1, 3, BuildAction.Cancel, BuildingId:
                    change == "remove second" ? map.BuildingAt(First + Vector2I.Right) : first));
            if (change == "replace first")
                world.Enqueue(new BuildCommand(1, 4, BuildAction.Place, BuildingKind.Wall, First));
            world.Step();
            Check(zombie.Position == (change == "remove second" ? Start + Vector2.Right * 2 : Start),
                $"Stale landing after {change}");
            if (change == "block landing")
            {
                Check(zombie.State == ZombieState.Windup && zombie.TargetId == first &&
                    world.Buildings[first].Health == 300, "Blocked jump skipped melee windup");
                Advance(world, zombie.Weapon.WindupTicks);
                Check(world.Buildings[first].Health == 270, "No melee hit after blocked jump");
            }
            if (change == "replace first")
                Check(zombie.TargetId == map.BuildingAt(First) && zombie.TargetId != first &&
                    zombie.VaultEndTick == world.Tick + UnitWorld.VaultTicks, "Replacement reused old windup");
            if (change == "remove first")
                Check(zombie.VaultEndTick == 0 && zombie.TargetId != first, "Stale vault after removal");
        }
    }

    private static void ResumeAssault()
    {
        // A newly placed wall behind a marching unit must never strand it away from the HQ.
        var world = new UnitWorld(new TestMap());
        world.StartDefense();
        world.SpawnZombie(new Vector2(70.5f, 75.5f), true, UnitType.Vaulter);
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new(70, 76)));
        Advance(world, 120);
        Check(world.BaseHealth < BuildingDefinition.Headquarters.MaxHealth,
            "A wall behind the vaulter permanently blocked its return to the assault route");
    }

    private static void CrossAssaultWalls()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        world.StartDefense();
        // The HQ is centered at (70, 62). These two walls are consecutive along
        // the attacker's northbound route, so they form two layers in its path.
        world.Enqueue(new BuildCommand(1, 1, BuildAction.Place, BuildingKind.Wall, new(70, 68)));
        world.Enqueue(new BuildCommand(1, 2, BuildAction.Place, BuildingKind.Wall, new(70, 69)));
        Advance(world, BuildingDefinition.Wall.BuildTicks);
        Check(world.Buildings.Count(b => b.Value.Definition.Kind == BuildingKind.Wall && b.Value.Complete) == 2 &&
            map.BuildingAt(new Vector2I(70, 68)) != 0 && map.BuildingAt(new Vector2I(70, 69)) != 0,
            "Could not build the two-layer wooden assault wall");
        // Start from a valid grass cell, offset from its center, then let normal
        // assault navigation find and cross the finished wall.
        var attacker = world.SpawnZombie(new Vector2(70.7f, 75.7f), true, UnitType.Vaulter);
        bool sawVault = false;
        for (int tick = 0; tick < 220 && world.BaseHealth == BuildingDefinition.Headquarters.MaxHealth; tick++)
        {
            world.Step();
            sawVault |= attacker.State == ZombieState.Vaulting;
        }
        Check(sawVault && attacker.Position.Y < 69 && world.BaseHealth < BuildingDefinition.Headquarters.MaxHealth,
            "Assault vaulter did not cross the two-layer wooden wall and reach HQ");
    }

    private static void CompeteForLanding()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        Build(world, 2);
        // Reuse the lower dictionary slot for the later jumper. Snapshots restore in ID order.
        var placeholder = world.SpawnZombie(Start);
        var winner = world.SpawnZombie(Start, type: UnitType.Vaulter);
        world.Destroy(placeholder.Id);
        var loser = world.SpawnZombie(Start, type: UnitType.Vaulter);
        Advance(world, 3);
        Check(winner.State == ZombieState.Vaulting && loser.State == ZombieState.Vaulting, "Race setup");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        map.WriteTerrain(writer, null);
        world.WriteSnapshot(writer);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var replicaMap = new TestMap();
        var replica = new UnitWorld(replicaMap);
        Check(replicaMap.ReadTerrain(reader, out bool full) && full, "Missing terrain");
        replica.ReadSnapshot(reader);
        Vector2 winnerPosition = default;
        Vector2 loserPosition = default;
        foreach (var simulation in new[] { world, replica })
        {
            Advance(simulation, UnitWorld.VaultTicks + 1 - simulation.Tick);
            var secondJumper = simulation.Units[loser.Id];
            var winnerAtLanding = simulation.Units[winner.Id];
            Check((Vector2I)winnerAtLanding.Position == new Vector2I(33, 10) &&
                (Vector2I)secondJumper.Position == new Vector2I(33, 10) &&
                winnerAtLanding.Position == new Vector2(33.5f, 10.5f) &&
                winnerAtLanding.Position.DistanceTo(secondJumper.Position) >= 0.4f,
                "Landing order or snapshot restore changed the two landing positions");
            if (simulation == world)
            {
                winnerPosition = winnerAtLanding.Position;
                loserPosition = secondJumper.Position;
            }
            else Check(winnerPosition == winnerAtLanding.Position && loserPosition == secondJumper.Position,
                "Snapshot restore changed the two landing positions");
        }
    }
}
