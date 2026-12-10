using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SoDViolationResponse(
    Guid Id,
    Guid SoDRuleId,
    Guid? PersonId,
    Guid? AccountId,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    string Status,
    string Severity,
    string Details,
    Guid? AccessDeviationId,
    DateTimeOffset DetectedAt,
    DateTimeOffset CreatedAt,
    Guid? CreatedBySysUserPublicId,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBySysUserPublicId,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBySysUserPublicId,
    bool IsDeleted,
    byte[] RowVersion
);
