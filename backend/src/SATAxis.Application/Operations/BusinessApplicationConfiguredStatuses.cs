namespace SATAxis.Application.Operations;

public static class BusinessApplicationConfiguredStatuses
{
    public const string ValidationPattern = "^(Active|Inactive)$";

    public static void EnsureValid(string? status)
    {
        if (!IsValid(status))
        {
            throw new InvalidOperationException("El estado configurado debe ser Active o Inactive.");
        }
    }

    public static bool IsValid(string? status)
        => status?.Trim() is "Active" or "Inactive";

    public static bool IsActive(string? status)
        => string.Equals(status?.Trim(), "Active", StringComparison.Ordinal);
}
