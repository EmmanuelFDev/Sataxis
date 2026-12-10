namespace SATAxis.Infrastructure.Operations;

internal sealed record AccessPolicyExceptionImpactTarget(
    long? PersonId, long? AccountId, long? TechnicalRoleId, long? TechnicalPermissionId);
