namespace SATAxis.Infrastructure.Services;

public static class OperationalNumberGenerator
{
    public static string CreateFromCount(
        string prefix,
        int existingCount
    )
    {
        return $"{prefix}-{DateTimeOffset.UtcNow:yyyyMMdd}-{existingCount + 1:0000}";
    }

    public static string CreateUnique(
        string prefix
    )
    {
        return $"{prefix}-{Guid.NewGuid():N}";
    }

    public static string CreateDeterministic(
        string prefix,
        string idempotencyKey
    )
    {
        return $"{prefix}-{Sha256Hasher.ComputeUpperHex(idempotencyKey)[..32]}";
    }
}
