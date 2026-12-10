using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record CertificationCampaignEventPublicResponse(
    Guid CertificationCampaignId,
    Guid? CertificationCampaignRunId,
    DateTimeOffset OccurredAt,
    string Stage,
    string Level,
    string Message,
    string DetailsJson
);
