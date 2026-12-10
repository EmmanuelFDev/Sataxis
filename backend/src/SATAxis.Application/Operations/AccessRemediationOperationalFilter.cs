using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AccessRemediationOperationalFilter(
    DateTimeOffset? From = null,
    DateTimeOffset? To = null,
    Guid? RunId = null,
    Guid? CertificationCampaignId = null,
    int Take = 1000,
    string? Search = null,
    string? Status = null,
    string? SortBy = null,
    string? SortDir = null,
    string? RemediationType = null,
    Guid? PersonId = null,
    Guid? AccessDeviationId = null
);
