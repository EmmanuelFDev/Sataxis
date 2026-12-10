namespace SATAxis.Application.Certification;

public static class CertificationSchedulingPolicy
{
    public const string RunNow = "RunNow";

    public const string ScheduleOnce = "ScheduleOnce";

    public const string Recurring = "Recurring";

    public static string NormalizeExecutionMode(
        string? executionMode
    )
    {
        return executionMode ?? RunNow;
    }

    public static bool IsSupportedExecutionMode(
        string executionMode
    )
    {
        return string.Equals(
                   executionMode,
                   RunNow,
                   StringComparison.Ordinal
               )
               || string.Equals(
                   executionMode,
                   ScheduleOnce,
                   StringComparison.Ordinal
               )
               || string.Equals(
                   executionMode,
                   Recurring,
                   StringComparison.Ordinal
               );
    }

    public static bool IsCurrentOrFutureUtcMinute(
        DateTimeOffset value,
        DateTimeOffset utcNow
    )
    {
        var normalizedUtcNow = utcNow.ToUniversalTime();
        var currentUtcMinute = new DateTimeOffset(
            normalizedUtcNow.Year,
            normalizedUtcNow.Month,
            normalizedUtcNow.Day,
            normalizedUtcNow.Hour,
            normalizedUtcNow.Minute,
            0,
            TimeSpan.Zero
        );
        return value >= currentUtcMinute;
    }
}
