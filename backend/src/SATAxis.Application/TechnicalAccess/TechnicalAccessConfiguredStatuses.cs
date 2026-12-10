namespace SATAxis.Application.TechnicalAccess;

public static class TechnicalAccessConfiguredStatuses
{
    public const string ValidationPattern = "^(Active|Inactive|Activo|Inactivo)$";

    private static readonly HashSet<string> Allowed =
        new(["Active", "Inactive", "Activo", "Inactivo"], StringComparer.Ordinal);

    public static void EnsureValid(string? status)
    {
        if (!IsValid(status))
        {
            throw new InvalidOperationException(
                "El estado configurado debe ser Active, Inactive, Activo o Inactivo.");
        }
    }

    public static bool IsValid(string? status)
        => Allowed.Contains(status?.Trim() ?? string.Empty);

    public static bool IsActive(string? status)
        => string.Equals(status?.Trim(), "Active", StringComparison.Ordinal)
            || string.Equals(status?.Trim(), "Activo", StringComparison.Ordinal);
}
