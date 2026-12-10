using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchRunVerificationRequest(
    string? Comment,
    string? ExpectedRowVersion,
    UseCaseResponse? Error
);
