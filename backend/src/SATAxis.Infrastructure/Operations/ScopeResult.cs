using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Operations;

internal sealed record ScopeResult(
    string Name,
    List<long> PersonIds,
    List<long> AccountIds,
    List<long> ConnectorIds,
    List<Dictionary<string, object?>> Persons,
    List<Dictionary<string, object?>> Accounts,
    List<Dictionary<string, object?>> ExpectedRows,
    List<Dictionary<string, object?>> Connectors,
    List<Dictionary<string, object?>> BusinessApplications,
    List<Dictionary<string, object?>> Roles,
    List<Dictionary<string, object?>> Permissions,
    List<string> Warnings,
    CertificationScopeDefinition? Definition = null
)
{
    public bool HasPhysicalRoles { get; init; }
}
