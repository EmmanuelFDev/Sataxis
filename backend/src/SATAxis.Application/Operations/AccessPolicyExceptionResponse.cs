using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessPolicyExceptionResponse(
    Guid Id,
    Guid? CertificationCampaignId,
    Guid? CertificationItemId,
    Guid? AccessDeviationId,
    string Justification,
    DateTimeOffset ExpiresAt,
    Guid? ApprovedBySysUserId,
    string Status,
    DateTimeOffset CreatedAt,
    Guid? CreatedBySysUserPublicId,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBySysUserPublicId,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBySysUserPublicId,
    bool IsDeleted,
    byte[] RowVersion,
    bool IsExpired,
    bool IsEffective,
    bool RevocationPending,
    Guid? RevocationTaskId,
    bool ChangePending,
    Guid? ChangeTaskId,
    string? ChangeOperationType,
    bool CanRevoke,
    string RevokeBlockReason,
    Guid? ReconciliationTaskId = null,
    Guid? ExpirationReconciliationTaskId = null
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
}
