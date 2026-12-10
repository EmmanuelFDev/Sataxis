namespace SATAxis.Application.Agile;

public static class AgileModelStatuses
{
    public const string ValidationPattern = "^(Activo|Inactivo|Active|Inactive)$";

    private static readonly HashSet<string> Allowed =
    [
        "Activo",
        "Inactivo",
        "Active",
        "Inactive"
    ];

    public static void EnsureValid(string? status)
    {
        if (!string.IsNullOrWhiteSpace(status) && !Allowed.Contains(status.Trim()))
        {
            throw new InvalidOperationException("El estado del modelo Agile no es válido.");
        }
    }
}
