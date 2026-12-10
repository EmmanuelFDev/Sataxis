namespace SATAxis.Infrastructure.Services.Sap;

/// <summary>Cambio de un rol directo o de un período exacto; no representa una autorización de ejecución.</summary>
public sealed record SapRoleChangeRequest(string AccountName, string RoleName, string Operation, string ValidFrom, string ValidTo)
{
    public SapRoleChangeScope Scope { get; init; } = SapRoleChangeScope.ExactPeriod;
    // Ámbito canónico de ConnectorAccountIdentification; no proviene de texto libre del formulario.
    public string AccountSourceScope { get; init; } = "";
    public SapRoleChangePrecondition? ExpectedState { get; init; }
}
