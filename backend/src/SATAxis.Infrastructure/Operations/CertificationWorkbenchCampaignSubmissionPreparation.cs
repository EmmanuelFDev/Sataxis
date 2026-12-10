using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchCampaignSubmissionPreparation(
    ScopeResult? Scope,
    CertificationWorkbenchCampaignOwnership? Ownership,
    UseCaseResponse? Error
);
