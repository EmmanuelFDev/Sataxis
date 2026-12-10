namespace SATAxis.Application.Tests;

public sealed class LiveSqlServerTheoryAttribute : TheoryAttribute
{
    public LiveSqlServerTheoryAttribute()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("SATAXIS_RUN_LIVE_SQL_CONNECTOR_TESTS"), "1", StringComparison.Ordinal))
            Skip = "Requiere SATAXIS_RUN_LIVE_SQL_CONNECTOR_TESTS=1 y un SQL Server de laboratorio autorizado.";
    }
}
