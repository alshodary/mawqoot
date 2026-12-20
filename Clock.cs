namespace mawqoot;

/// <summary>The time the app goes by. The debug window can pretend that it is another time.</summary>
internal static class Clock
{
    private static DateTimeOffset s_realStart = DateTimeOffset.Now;
    private static DateTimeOffset s_start = s_realStart;
    private static double s_speed = 1;

    public static DateTimeOffset Now => (s_start + (DateTimeOffset.Now - s_realStart) * s_speed).ToLocalTime();

    public static void Set(DateTimeOffset time, double speed = 1) => (s_realStart, s_start, s_speed) = (DateTimeOffset.Now, time, speed);
}
