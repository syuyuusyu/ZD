using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

// Unit balance rules must be immutable and owned by each simulation world.
public partial class UnitRulesTests : Node
{
    public override void _Ready()
    {
        try
        {
            TestRoundTripAndCoverage();
            TestImmutableChangesAndWorldIsolation();
            TestValidation();
            GD.Print("ZD_UNIT_RULES_OK");
            GetTree().Quit(0);
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_UNIT_RULES_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    private static void TestRoundTripAndCoverage()
    {
        var defaults = UnitRules.Default;
        var roundTrip = UnitRules.Parse(defaults.ToJson());
        foreach (UnitType type in Enum.GetValues<UnitType>())
        {
            var expected = defaults.Fields(type).OrderBy(s => s.Key).ToArray();
            var actual = roundTrip.Fields(type).OrderBy(s => s.Key).ToArray();
            Check(expected.Length > 0 && expected.Select(s => s.Key).Distinct().Count() == expected.Length &&
                expected.SequenceEqual(actual), $"Rule fields or JSON round-trip for {type}");
            Check(roundTrip.For(type).Type == type, $"Missing parsed definition for {type}");
        }

        var rocket = defaults.For(UnitType.RocketTrooper);
        var mech = defaults.For(UnitType.Mech);
        var mutant = defaults.For(UnitType.Mutant);
        var flamer = defaults.For(UnitType.Flamer);
        var spitter = defaults.For(UnitType.Spitter);
        Check(rocket.Weapon.DirectDamage == 0 && rocket.Weapon.Damage == 70 && rocket.Weapon.Radius == 1.8f,
            "Default rocket damage and splash rules");
        Check(mech.SightRange == 12 && mech.Weapon.Radius == 0.8f && mutant.Weapon.Radius == 2.6f &&
            flamer.Weapon.ArcDegrees == 20, "Default special unit sight and attack shapes");
        Check(spitter.Weapon.AttackRange == 4 && spitter.Weapon.Radius == 0.75f &&
            spitter.Defense.Fire == -50 && UnitWorld.AcidFlightTicks == 10,
            "Default acid range, splash, fire vulnerability or flight time");
        Check(defaults.For(UnitType.Behemoth).Defense.Fire == 50 &&
            defaults.For(UnitType.Giant).ExperienceReward == 100, "Default giant resistances and reward");
        var walkSpeeds = new Dictionary<UnitType, float>
        {
            [UnitType.Walker] = 0.13f, [UnitType.Runner] = 0.3f, [UnitType.Executive] = 0.08f,
            [UnitType.Chubby] = 0.3f, [UnitType.Vaulter] = 0.3f, [UnitType.Spitter] = 0.4f,
            [UnitType.Behemoth] = 1.8f, [UnitType.Giant] = 1
        };
        Check(walkSpeeds.All(pair => defaults.For(pair.Key).WalkSpeed == pair.Value),
            "Zombie wandering speeds must come from each unit's WalkSpeed");
        decimal Regen(UnitType type) => defaults.Fields(type).Single(s => s.Key == "RegenFactor").Value;
        Check(Regen(UnitType.Ranger) == 0.01m && Regen(UnitType.Soldier) == 0.04m &&
            Regen(UnitType.Sniper) == 0.005m && Regen(UnitType.Flamer) == 0.08m &&
            Regen(UnitType.RocketTrooper) == 0.01m && Regen(UnitType.Mech) == 0.01m &&
            Regen(UnitType.Mutant) == 0.005m && Regen(UnitType.Walker) == 0.08m &&
            Regen(UnitType.Runner) == 0.08m && Regen(UnitType.Executive) == 0.08m &&
            Regen(UnitType.Vaulter) == 0.08m && Regen(UnitType.Spitter) == 0.08m &&
            Regen(UnitType.Chubby) == 0.04m && Regen(UnitType.Behemoth) == 0.04m &&
            Regen(UnitType.Giant) == 0.005m, "Default per-unit regeneration factors");
    }

    private static void TestImmutableChangesAndWorldIsolation()
    {
        var original = UnitRules.Default;
        var changed = original.WithChanges(new Dictionary<(UnitType Type, string Key), decimal>
        {
            [(UnitType.Ranger, "Damage")] = 120,
            [(UnitType.Soldier, "MoveSpeed")] = 3.1m
        });
        Check(original.For(UnitType.Ranger).Weapon.Damage == 10 &&
            changed.For(UnitType.Ranger).Weapon.Damage == 120 &&
            changed.For(UnitType.Soldier).MoveSpeed == 3.1f,
            "WithChanges mutated defaults or failed to update definitions");
        Check(original.ToJson() != changed.ToJson(), "WithChanges did not produce independent rules");

        var first = new UnitWorld(new TestMap(), rules: changed);
        var second = new UnitWorld(new TestMap());
        var firstRanger = first.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Ranger);
        var secondRanger = second.Spawn(1, new Vector2(64.5f, 82.5f), UnitType.Ranger);
        var firstTarget = first.SpawnZombie(new Vector2(69.5f, 82.5f), type: UnitType.Chubby);
        var secondTarget = second.SpawnZombie(new Vector2(69.5f, 82.5f), type: UnitType.Chubby);
        first.Step();
        second.Step();
        Check(ReferenceEquals(first.Rules, changed) && firstRanger.Definition.Weapon.Damage == 120 &&
            secondRanger.Definition.Weapon.Damage == 10 && firstTarget.HealthHundredths == 39800 &&
            secondTarget.HealthHundredths == 49150,
            "Custom rule did not stay isolated or affect actual combat");
    }

    private static void TestValidation()
    {
        static void Reject(string json, string message)
        {
            try { UnitRules.Parse(json); }
            catch (InvalidDataException) { return; }
            throw new Exception(message);
        }

        Reject("{", "Malformed rules JSON was accepted");
        Reject(UnitRules.Default.ToJson().Replace("\"Version\": 3", "\"Version\": 3, \"Version\": 3"),
            "Duplicate property accepted");
        var missing = Copy();
        missing["Units"]!["Soldier"]!.AsObject().Remove("Physical");
        Reject(missing.ToJsonString(), "Missing stat accepted");
        var badWindup = Copy();
        badWindup["Units"]!["Vaulter"]!["WindupTicks"] = 6;
        Reject(badWindup.ToJsonString(), "Windup extending through cooldown accepted");
        var badMinimum = Copy();
        badMinimum["Units"]!["RocketTrooper"]!["MinRange"] = 10;
        Reject(badMinimum.ToJsonString(), "Empty attack interval accepted");
        JsonObject Copy() => JsonNode.Parse(UnitRules.Default.ToJson())!.AsObject();
        var wrongVersion = Copy();
        wrongVersion["Version"] = 4;
        Reject(wrongVersion.ToJsonString(), "Unsupported rules version was accepted");
        var grid = Copy();
        grid["PowerGrid"]!["HeadquartersRadius"] = 201;
        Reject(grid.ToJsonString(), "Oversized coverage accepted");
        grid["PowerGrid"]!["HeadquartersRadius"] = 12;
        grid["PowerGrid"]!["RelayRadius"] = 0;
        Reject(grid.ToJsonString(), "Zero coverage accepted");
        grid["PowerGrid"]!["RelayRadius"] = 7.5m;
        Reject(grid.ToJsonString(), "Fractional radius accepted");
        var legacy = Copy();
        legacy.Remove("PowerGrid");
        Reject(legacy.ToJsonString(), "Missing grid accepted in v3");
        legacy["Version"] = 2;
        Check(UnitRules.Parse(legacy.ToJsonString()).PowerGrid == new PowerGridRules(12, 8),
            "Legacy v2 configuration did not inherit the grid defaults");
        legacy["Units"]!["Giant"]!["Damage"] = 131;
        legacy["Units"]!["Giant"]!["AttackRange"] = 0.5m;
        Reject(legacy.ToJsonString(), "Giant range shorter than footprint accepted in v2");
        foreach (string name in new[] { "Behemoth", "Giant" })
        {
            var row = legacy["Units"]![name]!.AsObject();
            row.Remove("Radius");
            row.Remove("ArcDegrees");
        }
        legacy["Units"]!["Giant"]!["AttackRange"] = 3;
        Reject(legacy.ToJsonString(), "Missing sweep parameters accepted in v2");
        legacy["Units"]!["Giant"]!["AttackRange"] = 0.5m;
        legacy["Version"] = 1;
        var migrated = UnitRules.Parse(legacy.ToJsonString());
        Check(migrated.For(UnitType.Giant).Weapon is { Damage: 131, AttackRange: 1, Radius: 3.5f, ArcDegrees: 120 } &&
            migrated.For(UnitType.Behemoth).Weapon is { Radius: 2.6f, ArcDegrees: 120 } &&
            migrated.PowerGrid == UnitRules.Default.PowerGrid &&
            JsonNode.Parse(migrated.ToJson())!["Version"]!.GetValue<int>() == 3,
            "Legacy upgrade failed to preserve custom damage or supply the new sweep fields");
        var unknownType = Copy();
        unknownType["Units"]!["NoSuchType"] = new JsonObject();
        Reject(unknownType.ToJsonString(), "Unknown unit type was accepted");
        var unknownField = Copy();
        unknownField["Units"]!["Ranger"]!["NoSuchField"] = 1;
        Reject(unknownField.ToJsonString(), "Unknown stat key was accepted");
        var badHealth = Copy();
        badHealth["Units"]!["Ranger"]!["MaxHealth"] = 0;
        Reject(badHealth.ToJsonString(), "Out-of-range health was accepted");
        var badSpeed = Copy();
        badSpeed["Units"]!["Ranger"]!["MoveSpeed"] = -1;
        Reject(badSpeed.ToJsonString(), "Negative speed was accepted");
        var badDamage = Copy();
        badDamage["Units"]!["Ranger"]!["Damage"] = 1000001;
        Reject(badDamage.ToJsonString(), "Out-of-range damage was accepted");
    }
}
