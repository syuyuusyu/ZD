using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class UnitAnimationTests : Node
{
    public override void _Ready() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        try
        {
            VerifyAtlas();
            VerifyDirections();
            VerifyFrames();
            VerifyVaultArc();
            VerifyCrowdDeaths();
            if (DisplayServer.GetName() != "headless") await VerifyRendering();
            GD.Print($"ZD_UNIT_ANIMATION_OK mode={DisplayServer.GetName()} rows=23");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr("ZD_UNIT_ANIMATION_FAILED: ", error);
            GetTree().Quit(1);
        }
    }

    private static void VerifyVaultArc()
    {
        var start = new Vector2(30.5f, 10.5f);
        foreach (int layers in new[] { 1, 2 })
        foreach (bool isometric in new[] { false, true })
        {
            var projection = new MapProjection(isometric);
            var world = new UnitWorld(new TestMap());
            for (int i = 0; i < layers; i++)
                world.Enqueue(new BuildCommand(1, i + 1, BuildAction.Place, BuildingKind.Wall, new(31 + i, 10)));
            var zombie = world.SpawnZombie(start, type: UnitType.Vaulter);
            var end = start + Vector2.Right * (layers + 1);
            world.Step();
            Check(zombie.State == ZombieState.Vaulting, "Expected a vault over a clear wall");
            for (int tick = 0; tick < UnitWorld.VaultTicks; tick++)
            {
                Check(zombie.Position == start, "Animation moved the simulated unit");
                float t = Mathf.Max(0, tick - 0.5f) / (UnitWorld.VaultTicks - 1);
                Check(UnitView.DisplayFeet(world, zombie, projection, 0.5f)
                    .IsEqualApprox(projection.ToWorld(start.Lerp(end, t))), "Missing airborne horizontal motion");
                if (tick == 2)
                    Check(UnitView.VaultLift(zombie, world.Tick, 1f) > 30f, "Vault never cleared the wall");
                world.Step();
            }
            Check(zombie.Position == end && UnitView.DisplayFeet(world, zombie, projection, 0f)
                .IsEqualApprox(projection.ToWorld(end)), "Landing replayed the crossing");
        }
    }

    // No draw before the volley: skin tracking cannot depend on the camera.
    private static void VerifyCrowdDeaths()
    {
        var map = new TestMap();
        var world = new UnitWorld(map);
        var center = new Vector2(66.5f, 84.5f);
        world.Spawn(1, center - Vector2.Right * 4, UnitType.RocketTrooper);
        const int count = 600;
        for (int i = 0; i < count; i++) world.SpawnZombie(center, type: UnitType.Walker);
        var camera = new MapCamera();
        var view = new UnitView();
        view.Setup(world, camera, new UnitOrders(world, camera, 1));
        world.Step();
        view.CaptureEvents();
        Check(world.ZombieCount == 0 && view.InfectedBodyCount == count,
            "Deaths before the first draw were lost or limited by the effect budget");
        Check(world.QueryRadius(center, 1).Count == 0, "Corpses remained in the spatial index");
        world.EnqueueEdit((Vector2I)center, TerrainEdit.PlaceRock);
        world.Step();
        view.CaptureEvents();
        Check(map[(Vector2I)center] == Terrain.Rock && view.InfectedBodyCount == count,
            "Visual remains blocked an edit or disappeared early");
        view.Setup(world, camera, new UnitOrders(world, camera, 1));
        Check(view.InfectedBodyCount == 0, "Rebinding retained old bodies");
        view.Free();
        camera.Free();
    }

    private static void VerifyAtlas()
    {
        var atlas = GD.Load<Texture2D>("res://assets/units/combat-eight.png");
        Check(atlas.GetSize() == new Vector2(52, 23) * UnitArt.Cell, "Invalid eight-direction combat atlas size");
        var motion = GD.Load<Texture2D>("res://assets/units/combat-motion.png");
        Check(motion.GetSize() == new Vector2(36, 23) * UnitArt.Cell, "Invalid motion atlas size");
        var stride = GD.Load<Texture2D>("res://assets/units/combat-stride.png");
        Check(stride.GetSize() == new Vector2(10, 23) * UnitArt.Cell, "Invalid stride atlas size");
        var rows = new System.Collections.Generic.HashSet<int>();
        foreach (UnitType type in Enum.GetValues<UnitType>())
        {
            var variants = Enumerable.Range(1, 36).Select(id => UnitArt.Row(type, id)).Distinct().ToArray();
            int expected = type is UnitType.Walker or UnitType.Runner or UnitType.Executive or UnitType.Chubby ? 3 : 1;
            Check(variants.Length == expected, $"Wrong variant count for {type}");
            foreach (int row in variants)
                Check(row is >= 0 and < 23 && rows.Add(row), $"Invalid or shared row {row} for {type}");
        }
        Check(rows.Count == 23, "Unreachable skins");

        var atlasCells = new System.Collections.Generic.HashSet<(int Row, int Column)>();
        var facings = Enum.GetValues<UnitArt.Facing>();
        for (int skin = 0; skin < 23; skin++)
            for (int frame = 0; frame <= (skin == 4 ? 11 : 10); frame++)
                foreach (var facing in facings)
                {
                    int row = UnitArt.SpriteRow(skin, frame, facing);
                    int column = UnitArt.Column(frame, facing);
                    int expectedRocketRow = facing switch
                    {
                        UnitArt.Facing.Down => 0,
                        UnitArt.Facing.Up => 1,
                        UnitArt.Facing.DownRight or UnitArt.Facing.DownLeft => 2,
                        UnitArt.Facing.UpRight or UnitArt.Facing.UpLeft => 3,
                        _ => 4
                    };
                    int expectedRow = skin == 4 && frame == 11 ? expectedRocketRow : skin;
                    Check(row == expectedRow, $"Wrong sprite row for skin {skin}, frame {frame}, facing {facing}");
                    Check(row is >= 0 and < 23 && column is >= 0 and < 52,
                        $"Out-of-atlas mapping for skin {skin}, frame {frame}, facing {facing}");
                    atlasCells.Add((row, column));
                }

        Check(atlasCells.Count == 1178, "Unexpected number of reachable frames");
        if (DisplayServer.GetName() == "headless") return;
        using var image = atlas.GetImage();
        foreach (var (row, column) in atlasCells)
        {
            using var sprite = image.GetRegion(new Rect2I(column * UnitArt.Cell, row * UnitArt.Cell, UnitArt.Cell, UnitArt.Cell));
            var bounds = sprite.GetUsedRect();
            Check(bounds.HasArea() && bounds.Position.X > 0 && bounds.Position.Y > 0 &&
                bounds.End.X < UnitArt.Cell && bounds.End.Y < UnitArt.Cell,
                $"Missing sprite or no margin at row {row}, column {column}");
        }

        using var motionImage = motion.GetImage();
        for (int row = 0; row < 23; row++)
            for (int column = 0; column < 36; column++)
            {
                if (column == 35 && row >= 15) continue;
                using var sprite = motionImage.GetRegion(new Rect2I(column * UnitArt.Cell, row * UnitArt.Cell,
                    UnitArt.Cell, UnitArt.Cell));
                var bounds = sprite.GetUsedRect();
                Check(bounds.HasArea() && bounds.Position.X > 0 && bounds.Position.Y > 0 &&
                    bounds.End.X < UnitArt.Cell && bounds.End.Y < UnitArt.Cell,
                    $"Missing motion frame or no margin at row {row}, column {column}");
            }

        using var strideImage = stride.GetImage();
        for (int row = 0; row < 23; row++)
            for (int column = 0; column < 10; column++)
            {
                using var sprite = strideImage.GetRegion(new Rect2I(column * UnitArt.Cell, row * UnitArt.Cell,
                    UnitArt.Cell, UnitArt.Cell));
                var bounds = sprite.GetUsedRect();
                Check(bounds.HasArea() && bounds.Position.X > 0 && bounds.Position.Y > 0 &&
                    bounds.End.X < UnitArt.Cell && bounds.End.Y < UnitArt.Cell,
                    $"Missing stride frame or no margin at row {row}, column {column}");
            }
    }

    private static void VerifyDirections()
    {
        var directions = new (UnitArt.Facing Facing, Vector2 Vector)[]
        {
            (UnitArt.Facing.Right, new Vector2(1, 0)),
            (UnitArt.Facing.DownRight, new Vector2(1, 1)),
            (UnitArt.Facing.Down, new Vector2(0, 1)),
            (UnitArt.Facing.DownLeft, new Vector2(-1, 1)),
            (UnitArt.Facing.Left, new Vector2(-1, 0)),
            (UnitArt.Facing.UpLeft, new Vector2(-1, -1)),
            (UnitArt.Facing.Up, new Vector2(0, -1)),
            (UnitArt.Facing.UpRight, new Vector2(1, -1))
        };
        foreach (var (facing, vector) in directions)
            Check(UnitArt.FacingFor(vector, UnitArt.Facing.Right) == facing, $"Eight-way direction mapping for {facing}");
        Check(UnitArt.FacingFor(Vector2.Zero, UnitArt.Facing.DownLeft) == UnitArt.Facing.DownLeft,
            "Zero direction changed facing");

        Check(UnitArt.FacingFor(new Vector2(1, 0.5f), UnitArt.Facing.Up) == UnitArt.Facing.DownRight,
            "Iso down-right facing");
        Check(UnitArt.FacingFor(new Vector2(-1, 0.5f), UnitArt.Facing.Up) == UnitArt.Facing.DownLeft,
            "Iso down-left facing");
        Check(UnitArt.FacingFor(new Vector2(0.5f, 1), UnitArt.Facing.Right) == UnitArt.Facing.DownRight,
            "Iso down-right facing at vertical slope");
        Check(UnitArt.FacingFor(new Vector2(-0.5f, 1), UnitArt.Facing.Right) == UnitArt.Facing.DownLeft,
            "Iso down-left facing at vertical slope");

        Check(UnitArt.FacingFor(new Vector2(1, 0.36f), UnitArt.Facing.Right) == UnitArt.Facing.Right &&
            UnitArt.FacingFor(new Vector2(1, 0.36f), UnitArt.Facing.DownRight) == UnitArt.Facing.DownRight,
            "Right/down-right hysteresis lower edge");
        Check(UnitArt.FacingFor(new Vector2(1, 0.47f), UnitArt.Facing.Right) == UnitArt.Facing.Right &&
            UnitArt.FacingFor(new Vector2(1, 0.47f), UnitArt.Facing.DownRight) == UnitArt.Facing.DownRight,
            "Right/down-right hysteresis upper edge");
        Check(UnitArt.FacingFor(new Vector2(1, 0.2f), UnitArt.Facing.DownRight) == UnitArt.Facing.Right &&
            UnitArt.FacingFor(new Vector2(1, 0.7f), UnitArt.Facing.Right) == UnitArt.Facing.DownRight,
            "Facing did not leave the hysteresis band outside its limits");

        foreach (var (facing, vector) in directions)
            Check(UnitArt.Mirror(facing) == (vector.X < 0), $"Incorrect mirror for {facing}");

        var motionGroup = new System.Collections.Generic.Dictionary<UnitArt.Facing, int>
        {
            [UnitArt.Facing.Right] = 0,
            [UnitArt.Facing.Down] = 7,
            [UnitArt.Facing.Up] = 14,
            [UnitArt.Facing.DownRight] = 21,
            [UnitArt.Facing.UpRight] = 28,
            [UnitArt.Facing.Left] = 0,
            [UnitArt.Facing.DownLeft] = 21,
            [UnitArt.Facing.UpLeft] = 28
        };
        foreach (var (facing, offset) in motionGroup)
        {
            for (int frame = 12; frame <= 18; frame++)
            {
                Check(UnitArt.Column(frame, facing) == offset + frame - 12,
                    $"Motion atlas column for frame {frame}, facing {facing}");
                for (int skin = 0; skin < 23; skin++)
                    Check(UnitArt.SpriteRow(skin, frame, facing) == skin,
                        $"Motion frame changed skin row {skin} for {facing}");
            }
            for (int frame = 19; frame <= 21; frame++)
                Check(UnitArt.Column(frame, facing) == 35 &&
                    UnitArt.SpriteRow(4, frame, facing) == offset / 7 * 3 + frame - 19,
                    $"Rocket punch pose {frame} for {facing}");
        }

        var strideGroup = new System.Collections.Generic.Dictionary<UnitArt.Facing, int>
        {
            [UnitArt.Facing.Right] = 0,
            [UnitArt.Facing.Down] = 2,
            [UnitArt.Facing.Up] = 4,
            [UnitArt.Facing.DownRight] = 6,
            [UnitArt.Facing.UpRight] = 8,
            [UnitArt.Facing.Left] = 0,
            [UnitArt.Facing.DownLeft] = 6,
            [UnitArt.Facing.UpLeft] = 8
        };
        foreach (var (facing, offset) in strideGroup)
        {
            Check(UnitArt.Column(22, facing) == offset && UnitArt.Column(23, facing) == offset + 1,
                $"Stride atlas columns for {facing}");
            for (int skin = 0; skin < 23; skin++)
                Check(UnitArt.SpriteRow(skin, 22, facing) == skin && UnitArt.SpriteRow(skin, 23, facing) == skin,
                    $"Stride changed skin row {skin} for {facing}");
        }
    }

    private static void VerifyFrames()
    {
        var idleUnit = new Unit(1, 1, Vector2.Zero, UnitDefinition.For(UnitType.Soldier), false);
        int[] IdleFrames() => Enumerable.Range(0, 40).Select(tick => UnitArt.Frame(idleUnit, tick)).Distinct().Order().ToArray();
        Check(IdleFrames().SequenceEqual(new[] { 0, 1 }), "Idle cycle");

        var types = Enum.GetValues<UnitType>();
        float[] cycleLengths = types.Select(type => UnitArt.CycleLength(type)).ToArray();
        Check(cycleLengths.All(length => length > 0) && cycleLengths.Distinct().Count() > 1,
            "Unit gait cycle lengths should be positive and vary by type");

        (float Start, float End) Walk(UnitType type, params float[] distances)
        {
            var definition = UnitDefinition.For(type);
            var unit = new Unit(31, definition.IsZombie ? 0 : 1, Vector2.Zero, definition, false);
            UnitArt.Gait gait = default;
            float start = gait.Sample(unit, 0, 0);
            Vector2 previous = Vector2.Zero;
            float phase = start;
            for (int i = 0; i < distances.Length; i++)
            {
                Vector2 position = previous + Vector2.Right * distances[i];
                unit.RestorePosition(position, previous);
                phase = gait.Sample(unit, i + 1, 1);
                previous = position;
            }
            return (start, phase);
        }

        float PhaseDistance((float Start, float End) phases) => Mathf.PosMod(phases.End - phases.Start, 1);
        foreach (UnitType type in types)
        {
            var singleStep = Walk(type, 1f);
            var splitSteps = Walk(type, 0.25f, 0.75f);
            float expected = Mathf.PosMod(1f / UnitArt.CycleLength(type), 1);
            Check(Mathf.Abs(PhaseDistance(singleStep) - expected) < 0.0001f &&
                Mathf.Abs(PhaseDistance(splitSteps) - expected) < 0.0001f,
                $"Equal travel distance did not produce the type's stride phase for {type}");
            Check(Mathf.Abs(singleStep.End - splitSteps.End) < 0.0001f,
                $"Different step subdivision changed the phase for {type}");
        }

        // Samples at 0, 1/2 and 1 track one interpolated displacement, while a
        // repeated draw at the same tick/fraction contributes no extra distance.
        var interpolated = new Unit(41, 1, Vector2.Zero, UnitDefinition.For(UnitType.Soldier), false);
        interpolated.RestorePosition(Vector2.Right, Vector2.Zero);
        UnitArt.Gait interpolationGait = default;
        float initial = interpolationGait.Sample(interpolated, 8, 0);
        float half = interpolationGait.Sample(interpolated, 8, 0.5f);
        float duplicate = interpolationGait.Sample(interpolated, 8, 0.5f);
        float complete = interpolationGait.Sample(interpolated, 8, 1);
        float halfDistance = 0.5f / UnitArt.CycleLength(UnitType.Soldier);
        float fullDistance = 1f / UnitArt.CycleLength(UnitType.Soldier);
        Check(Mathf.Abs(Mathf.PosMod(half - initial, 1) - halfDistance) < 0.0001f &&
            Mathf.Abs(duplicate - half) < 0.0001f &&
            Mathf.Abs(Mathf.PosMod(complete - initial, 1) - fullDistance) < 0.0001f,
            "Interpolation or repeated draw double-counted movement");
        interpolated.RestorePosition(Vector2.Right, Vector2.Right);
        Check(Mathf.Abs(interpolationGait.Sample(interpolated, 9, 1) - complete) < 0.0001f,
            "Stationary unit advanced its gait");

        var turning = new Unit(42, 1, Vector2.Zero, UnitDefinition.For(UnitType.Soldier), false);
        UnitArt.Gait turningGait = default;
        float turnStart = turningGait.Sample(turning, 0, 0);
        Vector2[] turnPath = [Vector2.Right, Vector2.One, Vector2.Down, Vector2.One];
        Vector2 turnPrevious = Vector2.Zero;
        float turnEnd = turnStart;
        for (int i = 0; i < turnPath.Length; i++)
        {
            turning.RestorePosition(turnPath[i], turnPrevious);
            turnEnd = turningGait.Sample(turning, i + 1, 1);
            turnPrevious = turnPath[i];
        }
        float fourSteps = Mathf.PosMod(4f / UnitArt.CycleLength(UnitType.Soldier), 1);
        Check(Mathf.Abs(Mathf.PosMod(turnEnd - turnStart, 1) - fourSteps) < 0.0001f,
            "Turning or reversing did not accumulate traveled distance");

        var vaulting = new Unit(43, 0, Vector2.Zero, UnitDefinition.For(UnitType.Vaulter), false)
        {
            State = ZombieState.Vaulting
        };
        UnitArt.Gait vaultGait = default;
        float vaultStart = vaultGait.Sample(vaulting, 0, 0);
        vaulting.RestorePosition(Vector2.One, Vector2.Zero);
        Check(Mathf.Abs(vaultGait.Sample(vaulting, 1, 1) - vaultStart) < 0.0001f,
            "Vaulting displacement advanced the gait");
        vaulting.State = ZombieState.Assault;
        vaulting.VaultDirection = Vector2I.Right;
        vaulting.RestorePosition(Vector2.One + Vector2.Right * 2, Vector2.One);
        Check(Mathf.Abs(vaultGait.Sample(vaulting, 2, 1) - vaultStart) < 0.0001f,
            "Vault landing advanced the gait");

        var movingUnit = new Unit(44, 1, Vector2.Zero, UnitDefinition.For(UnitType.Soldier), false);
        movingUnit.RestorePosition(Vector2.Right, Vector2.Zero);
        int[] strideFrames = [22, 22, 2, 12, 3, 13, 23, 23, 4, 14, 5, 15];
        for (int i = 0; i < strideFrames.Length; i++)
            Check(UnitArt.Frame(movingUnit, 0, (i + 0.5f) / strideFrames.Length) == strideFrames[i] &&
                UnitArt.IsMoving(strideFrames[i]), $"Stride phase {i}");
        var runner = new Unit(45, 0, Vector2.Zero, UnitDefinition.For(UnitType.Runner), false);
        runner.RestorePosition(Vector2.Right, Vector2.Zero);
        runner.State = ZombieState.Wander;
        Check(UnitArt.Frame(runner, 1, 0.5f) == 4, "Wandering runner used a sprint pose");
        runner.State = ZombieState.Assault;
        Check(UnitArt.Frame(runner, 2, 0.5f) == 23, "Charging runner lacks full stride");

        int[] wanderFrames = [2, 12, 3, 13, 4, 14, 5, 15];
        runner.State = ZombieState.Wander;
        for (int i = 0; i < wanderFrames.Length; i++)
            Check(UnitArt.Frame(runner, i, (i + 0.5f) / wanderFrames.Length) == wanderFrames[i],
                $"Runner wander gait frame {i}");

        foreach (UnitType type in types.Where(type => UnitDefinition.For(type).IsZombie))
        {
            float wanderLength = UnitArt.CycleLength(type, wandering: true);
            float assaultLength = UnitArt.CycleLength(type);
            Check(Mathf.Abs(wanderLength - 0.64f * UnitArt.Scale(type)) < 0.0001f,
                $"Wrong wandering cycle length for {type}");
            var wanderer = new Unit(46, 0, Vector2.Zero, UnitDefinition.For(type), false)
            {
                State = ZombieState.Wander
            };
            UnitArt.Gait wanderGait = default;
            float wanderStart = wanderGait.Sample(wanderer, 0, 0);
            Vector2 previousWanderPosition = Vector2.Zero;
            float wanderEnd = wanderStart;
            for (int i = 0; i < 8; i++)
            {
                Vector2 position = previousWanderPosition + Vector2.Right * (wanderLength / 8);
                wanderer.RestorePosition(position, previousWanderPosition);
                wanderEnd = wanderGait.Sample(wanderer, i + 1, 1);
                previousWanderPosition = position;
            }
            Check(Mathf.Abs(wanderEnd - wanderStart) < 0.0001f,
                $"One wandering cycle did not return to its phase for {type}");

            wanderer.State = ZombieState.Assault;
            wanderer.RestorePosition(wanderer.Position, wanderer.Position);
            Check(Mathf.Abs(wanderGait.Sample(wanderer, 9, 1) - wanderEnd) < 0.0001f,
                $"Switching to assault jumped the gait phase for {type}");
            var assaultPosition = wanderer.Position;
            wanderer.RestorePosition(assaultPosition + Vector2.Right * 0.125f, assaultPosition);
            float afterCharge = wanderGait.Sample(wanderer, 10, 1);
            float expectedCharge = Mathf.PosMod(0.125f / assaultLength, 1);
            Check(Mathf.Abs(Mathf.PosMod(afterCharge - wanderEnd, 1) - expectedCharge) < 0.0001f,
                $"Assault did not continue the wandering phase for {type}");
        }

        var zombie = new Unit(2, 0, Vector2.Zero, UnitDefinition.For(UnitType.Vaulter), false)
        {
            State = ZombieState.Vaulting, VaultEndTick = UnitWorld.VaultTicks
        };
        Check(UnitArt.Frame(zombie, 0) == 6 && UnitArt.Frame(zombie, 3) == 7, "Vault anticipation and takeoff");
        var attacker = new Unit(3, 0, Vector2.Zero, UnitDefinition.For(UnitType.Runner), false)
        {
            State = ZombieState.Windup
        };
        attacker.NextAttackTick = attacker.Weapon.AttackTicks;
        int windupHalf = attacker.Weapon.WindupTicks / 2;
        if (windupHalf > 0) Check(UnitArt.Frame(attacker, 0) == 16, "Windup anticipation");
        Check(UnitArt.Frame(attacker, windupHalf) == 6, "Windup strike pose");
        attacker.State = ZombieState.Attack;
        Check(UnitArt.Frame(attacker, attacker.Weapon.WindupTicks) == 7, "Strike did not match impact tick");
        for (int i = 0; i < 6; i++)
        {
            Check(UnitArt.Frame(attacker, attacker.Weapon.WindupTicks + i) == new[] { 7, 17, 18 }[i / 2],
                $"Runner recovery at tick {i}");
            Check(UnitArt.ImpactFrame(i, false, true) == new[] { 11, 20, 21 }[i / 2],
                $"Punch recovery at tick {i}");
        }
        Check(UnitArt.ImpactFrame(0, true, false) == 7 && UnitArt.ImpactFrame(1, true, false) == 17 &&
            UnitArt.ImpactFrame(2, true, false) == 18, "Rapid fire recovery");
        foreach (var type in Enum.GetValues<UnitType>())
        {
            bool melee = type == UnitType.Mutant || UnitDefinition.For(type).IsZombie && type != UnitType.Spitter;
            float impact = UnitArt.AttackPitch(type, 7, 0);
            Check((melee ? impact > 0 : impact < 0) &&
                Mathf.Abs(UnitArt.AttackPitch(type, 17, 0.5f)) < Mathf.Abs(impact) &&
                UnitArt.AttackPitch(type, 18, 1) == 0 && UnitArt.AttackPitch(type, 2, 0) == 0,
                $"Attack direction or recovery for {type}");
        }
        Check(UnitArt.AttackPitch(UnitType.RocketTrooper, 11, 0) > 0, "Punch recoiled like a rocket");

        foreach (var facing in Enum.GetValues<UnitArt.Facing>())
        {
            int idleColumn = facing switch
            {
                UnitArt.Facing.Down => 12,
                UnitArt.Facing.Up => 17,
                UnitArt.Facing.DownRight or UnitArt.Facing.DownLeft => 22,
                UnitArt.Facing.UpRight or UnitArt.Facing.UpLeft => 27,
                _ => 0
            };
            Check(UnitArt.Column(0, facing) == idleColumn && UnitArt.Column(1, facing) == (idleColumn == 0 ? 1 : idleColumn),
                $"Idle columns for {facing}");
            for (int frame = 2; frame <= 5; frame++)
            {
                int walkColumn = facing switch
                {
                    UnitArt.Facing.Down => frame + 11,
                    UnitArt.Facing.Up => frame + 16,
                    UnitArt.Facing.DownRight or UnitArt.Facing.DownLeft => frame + 21,
                    UnitArt.Facing.UpRight or UnitArt.Facing.UpLeft => frame + 26,
                    _ => frame
                };
                Check(UnitArt.Column(frame, facing) == walkColumn, $"Walk frame {frame} column for {facing}");
            }
            for (int frame = 6; frame <= 10; frame++)
            {
                int attackColumn = facing switch
                {
                    UnitArt.Facing.Down => frame + 26,
                    UnitArt.Facing.Up => frame + 31,
                    UnitArt.Facing.DownRight or UnitArt.Facing.DownLeft => frame + 36,
                    UnitArt.Facing.UpRight or UnitArt.Facing.UpLeft => frame + 41,
                    _ => frame
                };
                Check(UnitArt.Column(frame, facing) == attackColumn, $"Attack frame {frame} column for {facing}");
            }
            Check(UnitArt.Column(11, facing) == 11, $"Rocket melee column for {facing}");
            for (int frame = 19; frame <= 21; frame++)
                Check(UnitArt.Column(frame, facing) == 35, $"Rocket transition column {frame} for {facing}");
        }
    }

    private async Task VerifyRendering()
    {
        var map = new TestMap();
        var camera = new MapCamera();
        AddChild(camera);
        camera.SetProcess(false);
        var terrain = new MeshInstance2D();
        AddChild(terrain);
        var view = new UnitView { InterpolateMovement = false };
        AddChild(view);
        var center = new Vector2(66, 84);
        var size = GetViewport().GetVisibleRect().Size;
        camera.ZoomAt(size / 2, 2.5f);
        var arg = OS.GetCmdlineUserArgs().FirstOrDefault(a => a.StartsWith("--animation-shot=", StringComparison.Ordinal));
        foreach (bool iso in new[] { true, false })
        {
            if (!iso) camera.ToggleProjection();
            var projection = camera.Projection;
            camera.CenterOn(projection.ToWorld(center));
            terrain.Mesh = TerrainMesh.Build(map, projection);
            var world = new UnitWorld(map);
            // Exercise the real camera, visibility filter, sprite order and foot anchors at maximum zoom.
            var groups = new[]
            {
                new[] { UnitType.Ranger, UnitType.Soldier, UnitType.Sniper, UnitType.Flamer,
                    UnitType.RocketTrooper, UnitType.Mech, UnitType.Mutant },
                new[] { UnitType.Walker, UnitType.Walker, UnitType.Walker, UnitType.Runner, UnitType.Runner, UnitType.Runner },
                new[] { UnitType.Executive, UnitType.Executive, UnitType.Executive, UnitType.Chubby, UnitType.Chubby, UnitType.Chubby },
                new[] { UnitType.Vaulter, UnitType.Spitter, UnitType.Behemoth, UnitType.Giant }
            };
            for (int y = 0; y < groups.Length; y++)
                for (int x = 0; x < groups[y].Length; x++)
                {
                    var offset = new Vector2((x - (groups[y].Length - 1) / 2f) * 55, (y - 1.5f) * 59 + (y == 3 ? 22 : 9));
                    var pos = center + projection.ToLogical(offset);
                    var type = groups[y][x];
                    if (y == 0) world.Spawn(1, pos, type);
                    else world.SpawnZombie(pos, type: type);
                }
            view.Setup(world, camera, new UnitOrders(world, camera, 1));
            await Frame();
            using var first = await Capture();
            using var paused = await Capture();
            Check(view.VisibleCount == 23, $"Only {view.VisibleCount} units visible");
            Check(first.GetData().AsSpan().SequenceEqual(paused.GetData()), "Fixed tick changed pixels");
            void Save(Image image, string suffix)
            {
                if (arg == null) return;
                var path = "res://.godot/" + arg["--animation-shot=".Length..].GetFile() + "-" + suffix + ".png";
                Check(image.SavePng(path) == Error.Ok, $"Cannot write {path}");
            }
            Save(first, iso ? "isometric" : "topdown");
            // Keep all feet fixed. Every actor must actually render eight different
            // views, even if the frame lookup happens to pass in isolation.
            var samples = world.Units.Keys.ToDictionary(id => id, _ => new System.Collections.Generic.List<byte[]>());
            foreach (var facing in Enum.GetValues<UnitArt.Facing>())
            {
                var delta = projection.ToLogical(Vector2.FromAngle((int)facing * Mathf.Pi / 4) * 3);
                foreach (var actor in world.Units.Values)
                    actor.RestorePosition(actor.Position, actor.Position - delta);
                using var pose = await Capture();
                foreach (var actor in world.Units.Values)
                {
                    var feet = view.GetCanvasTransform() * projection.ToWorld(actor.Position);
                    var chest = new Rect2I((Vector2I)feet - new Vector2I(20, 51), new Vector2I(40, 48));
                    using var crop = pose.GetRegion(chest);
                    byte[] pixels = crop.GetData();
                    var previous = samples[actor.Id];
                    Check(!previous.Any(p => p.AsSpan().SequenceEqual(pixels)),
                        $"Repeated facing {facing} on unit {actor.Id}, iso={iso}");
                    previous.Add(pixels);
                }
                if (iso) Save(pose, facing.ToString().ToLowerInvariant());
            }
            foreach (var actor in world.Units.Values)
                actor.RestorePosition(actor.Position, actor.Position);
            view.Setup(world, camera, new UnitOrders(world, camera, 1));
            bool record = iso && arg != null;
            bool fired = false, killed = false;
            if (record) Save(first, "000");
            for (int step = 0; step < (record ? 80 : 16); step++)
            {
                world.Step();
                view.CaptureEvents();
                fired |= world.Events.Any(e => e.Kind == CombatEventKind.Shot);
                killed |= world.Events.Any(e => e.Kind == CombatEventKind.Death);
                using var next = await Capture();
                if (record) Save(next, $"{step + 1:000}");
                if (step == 3)
                    Check(!first.GetData().AsSpan().SequenceEqual(next.GetData()), "Advancing battle did not change pixels");
            }
            Check(fired && killed, "Test battle did not exercise shooting and death");
            using var combat = await Capture();
            using var frozen = await Capture();
            Check(combat.GetData().AsSpan().SequenceEqual(frozen.GetData()), "Combat effects did not pause");
            if (record) await RecordMarch(map, camera, view, center, groups[0], Save);
            if (record) await RecordAttack(camera, view, center, Save);
            await VerifyVolley(map, camera, view, center, Save);
        }

        // With over 600 visible zombies the full shoe pass is skipped. The
        // ground beneath an isolated actor must still darken below its sole.
        camera.Zoom = Vector2.One;
        camera.CenterOn(camera.Projection.ToWorld(center));
        var crowd = new UnitWorld(map);
        view.Setup(crowd, camera, new UnitOrders(crowd, camera, 1));
        for (int i = 0; i < 601; i++)
            crowd.SpawnZombie(center + new Vector2(3 + (i % 30) * 0.1f, i / 30 * 0.1f));
        using var ground = await Capture();
        crowd.SpawnZombie(center);
        using var shaded = await Capture();
        var sample = (Vector2I)(view.GetCanvasTransform() * camera.Projection.ToWorld(center)) + Vector2I.Down * 2;
        Check(view.VisibleCount > 600 && shaded.GetPixelv(sample).V < ground.GetPixelv(sample).V - 0.03f,
            "Dense horde lost its contact with the ground");
    }

    // An actual lethal volley in eight lanes. This also tests shooting at a
    // unit that no longer exists by the time the render callback runs.
    private async Task VerifyVolley(TestMap map, MapCamera camera, UnitView view, Vector2 center,
        Action<Image, string> save)
    {
        var world = new UnitWorld(map);
        var projection = camera.Projection;
        var targets = new Vector2[8];
        for (int i = 0; i < 8; i++)
        {
            var lane = projection.ToLogical(Vector2.FromAngle(i * Mathf.Pi / 4));
            var sniper = world.Spawn(1, center + lane * 90, UnitType.Sniper);
            var walker = world.SpawnZombie(center + lane * 50, type: UnitType.Walker);
            targets[i] = projection.ToWorld(walker.Position);
            sniper.RestorePosition(sniper.Position, sniper.Position + lane);
            walker.RestorePosition(walker.Position, walker.Position - lane);
        }
        view.Setup(world, camera, new UnitOrders(world, camera, 1));
        await Frame();
        using var approach = await Capture();
        if (projection.Isometric) save(approach, "volley-00");
        var previous = new byte[8][];
        const int lifetime = UnitView.InfectedBodyTicks;
        const int fade = lifetime - UnitView.InfectedFadeTicks;
        for (int age = 0; age <= lifetime + 1; age++)
        {
            world.Step();
            view.CaptureEvents();
            if (age == 0)
                Check(world.Events.Count(e => e.Kind == CombatEventKind.Death) == 8, "Missing kills in octant test");
            Check(view.InfectedBodyCount == (age < lifetime ? 8 : 0), $"Body count at age {age}");
            // Keep the original 26-frame recording, then sample the stationary
            // interval, midpoint of the fade, and two frames after expiry.
            if (age > 25 && age != fade && age != fade + UnitView.InfectedFadeTicks / 2 && age < lifetime)
                continue;
            using var shot = await Capture();
            if (projection.Isometric && age < 26) save(shot, $"volley-{age + 1:00}");
            if (age == 3 || age == fade)
            {
                using var paused = await Capture();
                Check(shot.GetData().AsSpan().SequenceEqual(paused.GetData()), "Falling advanced while paused");
            }
            if (age <= 25 && age is not (0 or 3 or 9 or 25)) continue;
            for (int i = 0; i < targets.Length; i++)
            {
                var feet = (Vector2I)(view.GetCanvasTransform() * targets[i]);
                using var patch = shot.GetRegion(new Rect2I(feet - new Vector2I(16, 26), new Vector2I(32, 38)));
                var pixels = patch.GetData();
                bool unchanged = age == 25 || age == fade || age == lifetime + 1;
                if (previous[i] != null)
                    Check(pixels.AsSpan().SequenceEqual(previous[i]) == unchanged,
                        $"Incorrect hit, fall, fade or removal at age {age}, lane {i}");
                previous[i] = pixels;
            }
        }
    }

    // Seven real units following the same octagon at their own configured speeds.
    private async Task RecordMarch(TestMap map, MapCamera camera, UnitView view, Vector2 center,
        UnitType[] types, Action<Image, string> save)
    {
        var world = new UnitWorld(map);
        var projection = camera.Projection;
        Vector2[] route = { new(-21, -50), new(21, -50), new(53, -18), new(53, 24),
            new(21, 56), new(-21, 56), new(-53, 24), new(-53, -18) };
        var lanes = new (Unit Unit, Vector2 Center)[types.Length];
        for (int i = 0; i < types.Length; i++)
        {
            var origin = center + projection.ToLogical(new Vector2((i - 3) * 52, 12));
            lanes[i] = (world.Spawn(1, origin + projection.ToLogical(route[0]), types[i]), origin);
        }
        view.Setup(world, camera, new UnitOrders(world, camera, 1));
        int sequence = 0;
        for (int step = 0; step < 8 * 24; step++)
        {
            if (step % 24 == 0)
            {
                var offset = projection.ToLogical(route[(step / 24 + 1) % 8]);
                foreach (var lane in lanes)
                    world.Enqueue(new MoveCommand(1, ++sequence, new[] { lane.Unit.Id }, lane.Center + offset));
            }
            world.Step();
            view.CaptureEvents();
            using var image = await Capture();
            save(image, $"move-{step:000}");
        }
        foreach (var lane in lanes)
            Check(lane.Unit.Position.DistanceTo(lane.Center + projection.ToLogical(route[0])) < 0.2f,
                $"Did not return: {lane.Unit.Id}");
    }

    // Close, sustained engagements keep both the weapon poses and infected
    // attacks on screen long enough to make a readable animation recording.
    private async Task RecordAttack(MapCamera camera, UnitView view, Vector2 center,
        Action<Image, string> save)
    {
        var projection = camera.Projection;
        var layout = new MapLayout(41, new Terrain[TestMap.Size, TestMap.Size], MapSites.Empty);
        var ground = new WastelandTheme().Build(layout, projection);
        AddChild(ground);
        MoveChild(view, -1);
        var world = new UnitWorld(new TestMap(layout));
        var matchups = new (UnitType Guard, UnitType Zombie, int Distance)[]
        {
            (UnitType.Soldier, UnitType.Runner, 130),
            (UnitType.Ranger, UnitType.Spitter, 120),
            (UnitType.Flamer, UnitType.Chubby, 120),
            (UnitType.Mutant, UnitType.Executive, 66),
            (UnitType.RocketTrooper, UnitType.Behemoth, 63),
            (UnitType.Mech, UnitType.Giant, 116)
        };
        for (int i = 0; i < matchups.Length; i++)
        {
            var (guard, zombie, distance) = matchups[i];
            float side = i % 2 == 0 ? -1 : 1;
            var lane = new Vector2(side * 177, i / 2 * 85 - 76);
            world.Spawn(1, center + projection.ToLogical(lane), guard);
            world.SpawnZombie(center + projection.ToLogical(lane - Vector2.Right * (side * distance)), type: zombie);
        }

        view.Setup(world, camera, new UnitOrders(world, camera, 1));
        await Frame();
        using var opening = await Capture();
        save(opening, "attack-000");
        bool shot = false, infectedStrike = false, sweep = false, acid = false;
        for (int step = 1; step <= UnitView.InfectedBodyTicks + 50; step++)
        {
            world.Step();
            view.CaptureEvents();
            shot |= world.Events.Any(e => e.Kind == CombatEventKind.Shot);
            sweep |= world.Events.Any(e => e.Kind == CombatEventKind.Sweep);
            acid |= world.Events.Any(e => e.Kind == CombatEventKind.AcidLaunch);
            infectedStrike |= world.Events.Any(e => e.Kind == CombatEventKind.Damage &&
                world.Units.TryGetValue(e.SourceId, out var source) && source.IsZombie &&
                source.Weapon.Shape == AttackShape.Single);
            using var frame = await Capture();
            save(frame, $"attack-{step:000}");
            if (step == 4)
            {
                using var paused = await Capture();
                Check(frame.GetData().AsSpan().SequenceEqual(paused.GetData()),
                    "Attack animation advanced while paused");
            }
        }
        ground.Free();
        Check(shot, "Attack recording did not exercise defender fire");
        Check(infectedStrike, "Attack recording did not exercise infected melee");
        Check(sweep && acid, "Missing heavy swing or acid launch");
    }

    private async Task<Image> Capture()
    {
        await Frame();
        return GetViewport().GetTexture().GetImage();
    }

    private SignalAwaiter Frame() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static void Check(bool ok, string message)
    {
        if (!ok) throw new Exception(message);
    }
}
