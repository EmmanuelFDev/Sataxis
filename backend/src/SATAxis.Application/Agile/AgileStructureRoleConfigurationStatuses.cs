namespace SATAxis.Application.Agile;

public static class AgileStructureRoleConfigurationStatuses
{
    public const string ValidationPattern = "^(Activo|Inactivo)$";

    public static void EnsureValid(string? status)
    {
        if (!string.Equals(status, "Activo", StringComparison.Ordinal)
            && !string.Equals(status, "Inactivo", StringComparison.Ordinal))
        {
            throw new InvalidOperationException("El estado de la configuración de Rol Agile y estructura debe ser Activo o Inactivo.");
        }
    }
}
