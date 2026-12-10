using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchCampaignOwnership(
    long? OwnerPersonId,
    long? CompanyId,
    UseCaseResponse? Error
);
