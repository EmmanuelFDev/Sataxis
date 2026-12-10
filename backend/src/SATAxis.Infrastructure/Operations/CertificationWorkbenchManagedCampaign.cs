using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchManagedCampaign(
    CertificationCampaign? Campaign,
    UseCaseResponse? Error
);
