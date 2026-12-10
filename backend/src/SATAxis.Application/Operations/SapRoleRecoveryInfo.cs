namespace SATAxis.Application.Operations;

public sealed record SapRoleRecoveryInfo(Guid AttemptId, DateTimeOffset? ResolvedAt);
