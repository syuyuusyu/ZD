using Godot;

public enum BuildingKind { Headquarters, Wall, Tower }

public sealed record BuildingDefinition(BuildingKind Kind, int Size, int MaxHealth, int Cost, int BuildTicks,
    float AttackRange = 0, int Damage = 0, int AttackTicks = 0, int Attraction = 0)
{
    public static readonly BuildingDefinition Headquarters = new(BuildingKind.Headquarters, 4, 2000, 120, 160, Attraction: 20);
    public static readonly BuildingDefinition Wall = new(BuildingKind.Wall, 1, 300, 5, 40, Attraction: 10);
    public static readonly BuildingDefinition Tower = new(BuildingKind.Tower, 2, 700, 40, 100, 8, 36, 12, Attraction: 30);

    public static BuildingDefinition For(BuildingKind kind) => kind switch
    {
        BuildingKind.Headquarters => Headquarters,
        BuildingKind.Wall => Wall,
        BuildingKind.Tower => Tower,
        _ => null
    };
}

public sealed class Building(int id, int ownerId, BuildingDefinition definition, Vector2I origin)
{
    public int Id { get; } = id;
    public int OwnerId { get; } = ownerId;
    public BuildingDefinition Definition { get; } = definition;
    public Vector2I Origin { get; } = origin;
    public int Health { get; internal set; } = definition.MaxHealth;
    public int ProgressTicks { get; internal set; }
    public bool Clearing { get; internal set; }
    public bool Paused { get; internal set; }
    public bool Complete => ProgressTicks == Definition.BuildTicks;
    public Vector2 Center => (Vector2)Origin + Vector2.One * (Definition.Size / 2f);
    internal int NextAttackTick;
    internal bool NoiseOnResume;
}

public enum BuildAction { Place, Pause, Resume, Cancel, Demolish }
public enum CommandResult { Success, Duplicate, Forbidden, Invalid, Outside, BadTerrain, Occupied, InsufficientPoints, NoExit }

public readonly record struct BuildCommand(int PlayerId, int Sequence, BuildAction Action,
    BuildingKind Kind = default, Vector2I Origin = default, int BuildingId = 0) : IWorldCommand;
