namespace SATAxis.Domain.Entities;

public static class TechnicalRoleOperationConfigurationSources
{
    public const string Inherited = "Inherited";
    public const string Override = "Override";
    public const string Disabled = "Disabled";

    public static string Normalize(
        string? value
    )
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return Inherited;
        }

        return value.Trim() switch
        {
            var candidate when candidate.Equals(Inherited, StringComparison.OrdinalIgnoreCase) => Inherited,
            var candidate when candidate.Equals(Override, StringComparison.OrdinalIgnoreCase) => Override,
            var candidate when candidate.Equals(Disabled, StringComparison.OrdinalIgnoreCase) => Disabled,
            _ => throw new InvalidOperationException(
                $"Fuente de configuración inválida. Valores permitidos: {Inherited}, {Override}, {Disabled}.")
        };
    }
}
