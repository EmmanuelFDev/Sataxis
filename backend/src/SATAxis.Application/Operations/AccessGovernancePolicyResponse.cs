using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessGovernancePolicyResponse(
    Guid Id,
    string Code,
    string Name,
    int RequiredApprovalCount,
    bool RequiresEvidence,
    bool AppliesToGrant,
    bool AppliesToRevoke,
    string MinimumCriticality,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    string ConnectorType,
    string TechnicalAction,
    Guid? TechnicalRoleId,
    Guid? TechnicalPermissionId,
    string Status,
    DateTimeOffset CreatedAt,
    Guid? CreatedBySysUserPublicId,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBySysUserPublicId,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBySysUserPublicId,
    bool IsDeleted,
    byte[] RowVersion,
    Guid? ConnectorId = null,
    List<ApprovalLevelDefinition>? ApprovalLevels = null
)
{
    public List<ApprovalPolicyFlowDefinition> Flows { get; init; } = [];
    public bool CreationPending { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
