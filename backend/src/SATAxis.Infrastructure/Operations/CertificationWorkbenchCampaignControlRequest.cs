using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchCampaignControlRequest(
    string? Reason,
    string? ExpectedRowVersion,
    UseCaseResponse? Error
);
