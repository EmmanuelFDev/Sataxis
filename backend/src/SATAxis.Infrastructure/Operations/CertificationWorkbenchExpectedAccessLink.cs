namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchExpectedAccessLink(
    long PersonId,
    long? TechnicalRoleId,
    long? TechnicalPermissionId
);
