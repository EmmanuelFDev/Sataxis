namespace SATAxis.Domain.Entities;

/// <summary>
/// Modos persistibles de materialización de un Rol Técnico.
/// </summary>
public static class TechnicalRoleMaterializationModes
{
    public const string LogicalContainer = "LogicalContainer";
    public const string PlatformEntitlement = "PlatformEntitlement";

    public static string Normalize(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return LogicalContainer;
        }

        return value.Trim() switch
        {
            var candidate when candidate.Equals(LogicalContainer, StringComparison.OrdinalIgnoreCase) => LogicalContainer,
            var candidate when candidate.Equals(PlatformEntitlement, StringComparison.OrdinalIgnoreCase) => PlatformEntitlement,
            _ => throw new InvalidOperationException(
                $"Modo de materialización inválido. Valores permitidos: {LogicalContainer}, {PlatformEntitlement}.")
        };
    }
}
