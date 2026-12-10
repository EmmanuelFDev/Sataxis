namespace SATAxis.Domain.Entities;

public static class ConnectorOperationTargetKinds
{
    public const string TechnicalPermission = "TechnicalPermission";
    public const string TechnicalRole = "TechnicalRole";

    public static string Normalize(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return TechnicalPermission;
        }

        return value.Trim() switch
        {
            var candidate when candidate.Equals(TechnicalPermission, StringComparison.OrdinalIgnoreCase) => TechnicalPermission,
            var candidate when candidate.Equals(TechnicalRole, StringComparison.OrdinalIgnoreCase) => TechnicalRole,
            _ => throw new InvalidOperationException(
                $"Tipo de objetivo del Conector inválido. Valores permitidos: {TechnicalPermission}, {TechnicalRole}.")
        };
    }
}
