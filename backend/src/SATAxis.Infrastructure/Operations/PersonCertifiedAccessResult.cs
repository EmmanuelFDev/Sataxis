namespace SATAxis.Infrastructure.Operations;

public sealed record PersonCertifiedAccessResult(
    Guid? TechnicalRoleId,
    Guid? TechnicalPermissionId,
    Guid? AccountId,
    string? AccountName,
    string AccessKind,
    string ComparisonResult,
    DateTimeOffset? EvaluatedAt,
    string RunNumber,
    string RunStatus
);
