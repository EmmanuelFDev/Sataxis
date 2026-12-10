namespace SATAxis.Application.Tests;

public sealed class LiveSqlServerTimeoutFactAttribute : FactAttribute
{
    public LiveSqlServerTimeoutFactAttribute()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SATAXIS_RUN_LIVE_SQL_CONNECTOR_TESTS"), "1", StringComparison.Ordinal)
            || !string.Equals(Environment.GetEnvironmentVariable("SATAXIS_RUN_SQL_TIMEOUT_TESTS"), "1", StringComparison.Ordinal))
            Skip = "Requiere SATAXIS_RUN_LIVE_SQL_CONNECTOR_TESTS=1 y SATAXIS_RUN_SQL_TIMEOUT_TESTS=1; comprueba un timeout SQL real de dos minutos en una base temporal.";
    }
}
