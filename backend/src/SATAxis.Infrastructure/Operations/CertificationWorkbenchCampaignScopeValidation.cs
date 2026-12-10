using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchCampaignScopeValidation(
    ScopeResult? Scope,
    UseCaseResponse? Error
);
