using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Matrices;

public sealed record SecurityMatrixVersionResponse(
    Guid Id,
    Guid SecurityMatrixId,
    int VersionNumber,
    string Status,
    Guid? CreatedFromVersionId,
    string ChangeSummary,
    int RowCount,
    string Hash,
    DateTimeOffset? SubmittedAt,
    Guid? SubmittedBySysUserId,
    DateTimeOffset? ApprovedAt,
    Guid? ApprovedBySysUserId,
    DateTimeOffset? PublishedAt,
    Guid? PublishedBySysUserId,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    byte[] RowVersion
);
