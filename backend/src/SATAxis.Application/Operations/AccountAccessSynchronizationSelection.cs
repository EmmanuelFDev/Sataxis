namespace SATAxis.Application.Operations;

public sealed record AccountAccessSynchronizationSelection(
    string ApplicationScope = AccountAccessSynchronizationSelection.LinkedApplications,
    IReadOnlyCollection<Guid>? AccountIds = null)
{
    public const string LinkedApplications = "LinkedApplications";
    public const string ConnectorApplications = "ConnectorApplications";

    public string? GetValidationError()
    {
        if (ApplicationScope is not (LinkedApplications or ConnectorApplications))
            return "Debe elegir un alcance de Aplicaciones válido para sincronizar.";
        if (AccountIds is { Count: 0 } || AccountIds?.Any(id => id == Guid.Empty) == true)
            return "Debe seleccionar al menos una Cuenta válida o elegir todas las Cuentas.";
        return null;
    }
}
