using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchRunVerificationContext(
    CertificationCampaignRun? Run,
    CertificationCampaign? Campaign,
    long? ActorSysUserId,
    UseCaseResponse? Error
);
