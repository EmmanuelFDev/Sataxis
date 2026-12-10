using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationCampaignExecutionPage(
    IReadOnlyList<CertificationCampaignRunSummary> Items,
    int Page,
    int PageSize,
    int TotalCount,
    int TotalPages,
    DateTimeOffset StartedFrom,
    DateTimeOffset StartedToExclusive,
    int VerifiedCount,
    int RunningCount,
    int CurrentDeviationCount,
    int CampaignsWithoutCurrentResultCount,
    int PeriodDeviationCount,
    int PeriodHighRiskDeviationCount
);
