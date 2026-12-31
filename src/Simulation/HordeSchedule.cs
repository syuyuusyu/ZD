public enum HordeDifficulty { Trial, Standard, Maximum }

public sealed partial class UnitWorld
{
    public const int SecondsPerDay = 90, SurvivalDays = 100;
    private const int DayTicks = SecondsPerDay * TicksPerSecond;

    // Quotas per 50 attackers. A whole group always has exactly the same mix,
    // even if the spawn strip fills up and the group takes several steps to enter.
    private readonly record struct WavePlan(int Size, int Executives, int Chubbies,
        int Vaulters = 0, int Spitters = 0, int Day = 0, int Direction = 0)
    {
        public UnitType TypeAt(int index)
        {
            int slot = index * 17 % 50;
            if (slot < Executives) return UnitType.Executive;
            if (slot < Executives + Chubbies) return UnitType.Chubby;
            if (slot < Executives + Chubbies + Vaulters) return UnitType.Vaulter;
            if (slot < Executives + Chubbies + Vaulters + Spitters) return UnitType.Spitter;
            return UnitType.Runner;
        }
    }

    private static readonly WavePlan[] Waves =
    [
        new(50, 0, 0), new(100, 5, 0, Direction: 1), new(200, 5, 1, Direction: 2),
        new(500, 6, 1, Direction: 4), new(1000, 8, 1, Direction: 5)
    ];

    private static readonly WavePlan[] HundredDays =
    [
        new(   50, 0, 0,       Day: 13, Direction: 0),
        new(  100, 2, 0,       Day: 23, Direction: 1),
        new(  200, 4, 0,       Day: 33, Direction: 3),
        new(  400, 5, 0,       Day: 43, Direction: 2),
        new(  600, 5, 1,       Day: 50, Direction: 0),
        new(  900, 6, 1,       Day: 57, Direction: 3),
        new( 1200, 7, 1,       Day: 64, Direction: 1),
        new( 1600, 7, 2,       Day: 71, Direction: 2),
        new( 2000, 8, 2,       Day: 78, Direction: 3),
        new(10000, 8, 2, 1, 1, Day: 91, Direction: 5)
    ];

    public HordeDifficulty Difficulty { get; private set; }
    private bool Survival => Difficulty != HordeDifficulty.Trial;
    public int WaveCount => Survival ? HundredDays.Length : Waves.Length;
    private WavePlan CurrentPlan
    {
        get
        {
            if (Wave == 0) return default;
            if (!Survival) return Waves[Wave - 1];
            var plan = HundredDays[Wave - 1];
            return Difficulty == HordeDifficulty.Maximum ? plan : plan with
            {
                Size = plan.Size / 2, Executives = plan.Executives / 2, Chubbies = (plan.Chubbies + 1) / 2
            };
        }
    }

    // N, E, S, W, N+S, all, E+W. Rotate the single fronts together for random maps.
    public int WaveDirection
    {
        get
        {
            int direction = CurrentPlan.Direction;
            if (!Survival || direction >= 4) return direction;
            if (SecondBaseId != 0) return direction % 2 == 0 ? 4 : 6;
            return (direction + (_map.BattleLayout?.Seed ?? 0)) & 3;
        }
    }
    public int WaveSize => CurrentPlan.Size;
    public bool WaveWarning => Survival && Phase == DefensePhase.Preparing &&
        WaveTicksLeft <= (Wave == WaveCount ? DayTicks : DayTicks / 3);
    private static int ArrivalTick(int wave) => (HundredDays[wave - 1].Day - 1) * DayTicks;
}
