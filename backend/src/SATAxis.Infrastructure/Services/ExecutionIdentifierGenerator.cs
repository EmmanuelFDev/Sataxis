namespace SATAxis.Infrastructure.Services;

internal static class ExecutionIdentifierGenerator
{
    public static string CreateConnectorRunNumber()
    {
        return Create("CONN");
    }

    public static string CreateCertificationRunNumber()
    {
        return Create("CERT");
    }

    public static string CreateCertificationDeviationNumber()
    {
        return Create("CERT-DEV");
    }

    private static string Create(
        string prefix
    )
    {
        return $"{prefix}-{DateTimeOffset.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}";
    }
}
