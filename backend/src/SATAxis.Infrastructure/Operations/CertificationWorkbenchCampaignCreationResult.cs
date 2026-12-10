using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchCampaignCreationResult(
    CertificationCampaign? Campaign,
    bool Created,
    UseCaseResponse? Error
);
