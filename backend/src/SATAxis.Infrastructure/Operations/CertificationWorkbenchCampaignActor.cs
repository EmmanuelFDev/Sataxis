namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchCampaignActor(
    long? PersonId,
    long? CompanyId,
    bool HasActiveIdentity = true
);
