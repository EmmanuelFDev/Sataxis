using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AccessImpactOperationDto(
    string Operation,
    [property: JsonIgnore] long? InternalTechnicalRoleId,
    string RoleCode,
    string RoleName,
    [property: JsonIgnore] long? InternalAccountId,
    string Username,
    [property: JsonIgnore] long? InternalConnectorId,
    string ConnectorCode,
    string PlatformType,
    bool Planned,
    bool Executed,
    bool Verified,
    bool DryRun,
    string Status,
    string Message,
    string RenderedCommand,
    [property: JsonIgnore] long? InternalAccessRemediationTaskId,
    string EvidenceReference,
    string? FailureCode = null
)
{
    public bool? ObservedAccessPresent { get; init; }
    public AccessRetryEvidence? RetryEvidence { get; init; }
}
