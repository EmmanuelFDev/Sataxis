namespace SATAxis.Infrastructure.Services;

public static class ExecutionQueueLogLevelPolicy
{
    public static bool ShouldWrite(string level, string configuredMinimum)
    {
        var minimum = Rank(configuredMinimum);
        if (minimum < 0)
            minimum = Rank("Information");

        var eventRank = Rank(level);
        // Un nivel nuevo no debe hacer desaparecer evidencia por accidente.
        return eventRank < 0 || eventRank >= minimum;
    }

    private static int Rank(string? level) => level?.Trim().ToUpperInvariant() switch
    {
        "TRACE" => 0,
        "DEBUG" => 1,
        "INFORMATION" => 2,
        "WARNING" => 3,
        "ERROR" => 4,
        "CRITICAL" => 5,
        "NONE" => 6,
        _ => -1
    };
}
