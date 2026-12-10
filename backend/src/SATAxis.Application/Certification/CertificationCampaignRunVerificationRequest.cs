using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignRunVerificationRequest(
    string? Comment,
    string? RowVersion
);
