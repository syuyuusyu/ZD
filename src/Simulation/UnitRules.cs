using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

public sealed record UnitStat(string Key, string Label, string Group, decimal Value, decimal Min, decimal Max, decimal Step);

// A roster is built as a whole before spawning anything. No mutable settings escape to a running world.
public sealed class UnitRules
{
    private sealed record Document(int Version, Dictionary<string, Dictionary<string, decimal>> Units, PowerGridRules PowerGrid);
    private static readonly JsonSerializerOptions Options = new()
    {
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 5,
        WriteIndented = true
    };

    public const int MaxBytes = 65536;
    public static UnitRules Default { get; } = LoadBaseline();
    private readonly Dictionary<UnitType, UnitDefinition> _definitions = new();
    private readonly Dictionary<UnitType, IReadOnlyList<UnitStat>> _fields = new();
    public float MaxZombieSightRange { get; }
    public int MaxZombieHearingMultiplier { get; }
    public PowerGridRules PowerGrid { get; }
    public const int MaxPowerRadius = 200;

    public UnitDefinition For(UnitType type) => _definitions.GetValueOrDefault(type);
    public IReadOnlyList<UnitStat> Fields(UnitType type) => _fields[type];

    private static UnitRules LoadBaseline()
    {
        using var stream = typeof(UnitRules).Assembly.GetManifestResourceStream("ZD.units.json")
            ?? throw new InvalidDataException("缺少内置单位配置。");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    }

    public static UnitRules Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaxBytes)
            throw new InvalidDataException("单位配置为空或超过 64 KiB。");
        try
        {
            return new UnitRules(JsonSerializer.Deserialize<Document>(json, Options));
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"单位配置格式有误，请检查 {ex.Path ?? "JSON"}。", ex);
        }
    }

    private Document Copy() => new(3, _fields.ToDictionary(
        row => row.Key.ToString(), row => row.Value.ToDictionary(f => f.Key, f => f.Value)), PowerGrid);

    public UnitRules WithPowerGrid(PowerGridRules grid) => new(Copy() with { PowerGrid = grid });

    public string ToJson() => JsonSerializer.Serialize(Copy(), Options);

    public UnitRules WithChanges(IReadOnlyDictionary<(UnitType Type, string Key), decimal> changes)
    {
        var copy = Copy();
        foreach (var ((type, key), value) in changes)
        {
            if (!copy.Units.TryGetValue(type.ToString(), out var row) || key == null || !row.ContainsKey(key))
                throw new InvalidDataException($"未知的单位参数 {type}.{key}。");
            row[key] = value;
        }
        return new UnitRules(copy);
    }

    private UnitRules(Document document)
    {
        if (document is not { Version: 1 or 2 or 3, Units: not null })
            throw new InvalidDataException("单位配置版本错误或缺少 Units。");
        if (document.Version < 3 && document.PowerGrid != null)
            throw new InvalidDataException("电网参数需要第 3 版配置。");
        PowerGrid = document.Version < 3 ? Default.PowerGrid : document.PowerGrid;
        if (PowerGrid is not { HeadquartersRadius: >= 1 and <= MaxPowerRadius, RelayRadius: >= 1 and <= MaxPowerRadius })
            throw new InvalidDataException($"指挥中心和输电塔的供电半径须为 1 至 {MaxPowerRadius} 格的整数。");
        foreach (var type in Enum.GetValues<UnitType>())
        {
            if (!document.Units.Remove(type.ToString(), out var row) || row == null)
                throw new InvalidDataException($"配置缺少兵种 {type}。");
            // Version 1 personal files predate infected sweep parameters.
            if (document.Version == 1 && type is UnitType.Behemoth or UnitType.Giant)
            {
                foreach (var field in Default.Fields(type))
                    if (field.Key is "Radius" or "ArcDegrees")
                        row.TryAdd(field.Key, field.Value);
                // The new two-cell footprint cannot approach a wall any closer.
                if (type == UnitType.Giant && row.TryGetValue("AttackRange", out var range) &&
                    range is >= 0.1m and < 1m && range % 0.01m == 0) row["AttackRange"] = 1m;
            }
            var fields = new List<UnitStat>();
            var definition = Build(type, row, fields);
            if (row.Count != 0)
                throw new InvalidDataException($"{type} 包含未知参数 {row.Keys.First()}。");
            _fields.Add(type, fields.AsReadOnly());
            _definitions.Add(type, definition);
            if (!definition.IsZombie) continue;
            MaxZombieSightRange = Math.Max(MaxZombieSightRange, definition.SightRange);
            if (type == UnitType.Spitter)
                MaxZombieSightRange = Math.Max(MaxZombieSightRange, definition.Weapon.AttackRange);
            if (definition.Weapon.Shape == AttackShape.Cone)
                MaxZombieSightRange = Math.Max(MaxZombieSightRange, definition.Weapon.Radius);
            MaxZombieHearingMultiplier = Math.Max(MaxZombieHearingMultiplier, definition.HearingMultiplier);
        }
        if (document.Units.Count != 0) throw new InvalidDataException("配置包含未知兵种。");
    }

    // The numeric schema also drives the editor. Factions and weapon mechanics are code, never user input.
    private static UnitDefinition Build(UnitType type, Dictionary<string, decimal> row, List<UnitStat> fields)
    {
        bool zombie = type is UnitType.Runner or UnitType.Walker or UnitType.Executive or UnitType.Chubby
            or UnitType.Vaulter or UnitType.Spitter or UnitType.Behemoth or UnitType.Giant;
        bool veteran = type is UnitType.Soldier or UnitType.Ranger or UnitType.Sniper;
        string group = "基础属性";
        decimal Read(string key, string label, decimal min, decimal max, decimal step = 1)
        {
            if (!row.Remove(key, out var value))
                throw new InvalidDataException($"{type} 缺少参数 {key}。");
            if (value < min || value > max || value % step != 0)
                throw new InvalidDataException($"{type} 的{label}应在 {min} 至 {max} 之间，步长 {step}。");
            fields.Add(new(key, label, group, value, min, max, step));
            return value;
        }

        int health = (int)Read("MaxHealth", "生命上限", 1, 1000000);
        float speed = (float)Read("MoveSpeed", "移速（格/秒）", 0.01m, 16, 0.01m);
        float sight = (float)Read("SightRange", "视野（格）", 0.1m, 64, 0.01m);
        decimal regen = Read("RegenFactor", "每秒回血比例", 0, 1, 0.001m);
        if (regen > 0 && health * regen < 0.005m)
            throw new InvalidDataException($"{type} 的单次回血不足 0.01 点，请提高比例或设为 0。");
        float walk = zombie ? (float)Read("WalkSpeed", "游荡速度", 0, 16, 0.001m) : 0;
        int hearing = zombie ? (int)Read("HearingMultiplier", "听距倍率", 0, 8) : 1;
        int attraction = zombie ? 0 : (int)Read("Attraction", "吸引值", 0, 10000);
        int threat = zombie ? (int)Read("Threat", "威胁等级", 0, 10000) : 0;
        int reward = zombie ? (int)Read("ExperienceReward", "击杀经验", 0, 100000) : 0;
        int threshold = veteran ? (int)Read("VeteranThreshold", "晋升经验", 1, 100000) : 0;
        group = "防御";
        var defense = new DefenseProfile((int)Read("Physical", "物理减伤 %", 0, 100),
            (int)Read("Fire", "火焰减伤 %", -100, 100), (int)Read("Poison", "毒素减伤 %", 0, 100));

        WeaponDefinition Weapon(string prefix, string section)
        {
            group = section;
            bool melee = prefix == "Secondary";
            bool rocket = type == UnitType.RocketTrooper && !melee;
            bool flame = type == UnitType.Flamer;
            bool acid = type == UnitType.Spitter;
            bool cone = melee || flame || type is UnitType.Mutant or UnitType.Behemoth or UnitType.Giant;
            bool circle = acid || rocket || type == UnitType.Mech;
            var range = (float)Read(prefix + "AttackRange", "射程（格）", type == UnitType.Giant ? 1 : 0.1m, 64, 0.01m);
            int damage = (int)Read(prefix + "Damage", "伤害", 1, 100000);
            int ticks = (int)Read(prefix + "AttackTicks", "间隔（步）", 1, 1200);
            int noise = !zombie || acid ? (int)Read(prefix + "NoiseRadius", "噪音半径", 0, 128) : 0;
            int windup = zombie && !acid ? (int)Read("WindupTicks", "前摇（步）", 0, 1199) : 0;
            float min = rocket ? (float)Read("MinRange", "最小射程", 0, 64, 0.01m) : 0;
            float radius = circle || cone ? (float)Read(prefix + "Radius", "范围半径", 0.01m, 32, 0.01m) : 0;
            float arc = cone ? (float)Read(prefix + "ArcDegrees", "角度（度）", 1, 360) : 0;
            if (windup >= ticks) throw new InvalidDataException($"{type} 的前摇必须短于攻击间隔。");
            if (min >= range) throw new InvalidDataException($"{type} 的最小射程必须小于射程。");
            return new WeaponDefinition(range, damage, ticks, noise,
                flame ? DamageType.Fire : acid ? DamageType.Poison : DamageType.Physical, windup,
                cone ? AttackShape.Cone : circle ? AttackShape.Circle : AttackShape.Single,
                radius, arc, min, FriendlyFire: flame || type == UnitType.Giant, BlocksOnWalls: cone && !zombie, Ignites: flame);
        }

        var main = Weapon("", "主武器");
        var secondary = type == UnitType.RocketTrooper ? Weapon("Secondary", "近战武器") : null;
        var promoted = veteran ? Weapon("Veteran", "老兵武器") : null;
        return new(type, zombie, speed, health, sight, main, defense, attraction, type == UnitType.Walker,
            secondary, promoted, threshold, reward, threat, regen, hearing, walk);
    }
}
