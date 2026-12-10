namespace SATAxis.Domain.Entities;

/// <summary>
/// Alcances persistibles para resolver los objetivos físicos de una operación de Rol Técnico.
/// </summary>
public static class TechnicalRoleOperationTargetScopes
{
    public const string RoleOnly = "RoleOnly";
    public const string ContentsOnly = "ContentsOnly";
    public const string RoleAndContents = "RoleAndContents";

    public static string Normalize(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return ContentsOnly;
        }

        return value.Trim() switch
        {
            var candidate when candidate.Equals(RoleOnly, StringComparison.OrdinalIgnoreCase) => RoleOnly,
            var candidate when candidate.Equals(ContentsOnly, StringComparison.OrdinalIgnoreCase) => ContentsOnly,
            var candidate when candidate.Equals(RoleAndContents, StringComparison.OrdinalIgnoreCase) => RoleAndContents,
            _ => throw new InvalidOperationException(
                $"Alcance de operación inválido. Valores permitidos: {RoleOnly}, {ContentsOnly}, {RoleAndContents}.")
        };
    }
}
