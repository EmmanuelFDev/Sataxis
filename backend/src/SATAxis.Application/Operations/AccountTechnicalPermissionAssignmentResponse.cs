using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccountTechnicalPermissionAssignmentResponse(
    Guid Id,
    Guid AccountId,
    Guid TechnicalPermissionId,
    string SourceSummary,
    DateTimeOffset? GrantedAt,
    string DesiredState,
    string ObservedState,
    DateTimeOffset? LastObservedAt,
    DateTimeOffset? LastVerifiedAt,
    string EvidenceReference,
    string Status,
    DateTimeOffset CreatedAt,
    Guid? CreatedBySysUserPublicId,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBySysUserPublicId,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBySysUserPublicId,
    bool IsDeleted,
    byte[] RowVersion
);
