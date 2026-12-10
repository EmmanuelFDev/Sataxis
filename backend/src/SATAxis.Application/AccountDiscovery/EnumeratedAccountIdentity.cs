namespace SATAxis.Application.AccountDiscovery;

/// <summary>Identidad mínima observada. No contiene permisos ni es una Cuenta persistida.</summary>
public sealed record EnumeratedAccountIdentity(string ExternalId, string Name, string Kind = "Account")
{
    public string ContinuityEvidenceJson { get; init; } = "{}";
}
