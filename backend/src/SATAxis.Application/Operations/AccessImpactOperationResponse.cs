using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessImpactOperationResponse(
    string Operation,
    Guid? TechnicalRoleId,
    string RoleCode,
    string RoleName,
    Guid? AccountId,
    string Username,
    Guid? ConnectorId,
    string ConnectorCode,
    string PlatformType,
    bool Planned,
    bool Executed,
    bool Verified,
    bool DryRun,
    string Status,
    string Message,
    string RenderedCommand,
    Guid? AccessRemediationTaskId,
    string EvidenceReference
);
