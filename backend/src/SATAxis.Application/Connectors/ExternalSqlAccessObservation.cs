namespace SATAxis.Application.Connectors;

public sealed record ExternalSqlAccessObservation(
    string UserName,
    string ApplicationCode,
    string AccessCode,
    string Evidence,
    string? ExternalReferenceType = null,
    string? ExternalScope = null
)
{
    public string AccessRight { get; init; } = "";
    public bool DirectPresent { get; init; } = true;
    public bool InheritedPresent { get; init; }
    public string ExternalAccountId { get; init; } = "";
    public Guid? AccessMechanismId { get; init; }
    public bool CoverageComplete { get; init; }
}
