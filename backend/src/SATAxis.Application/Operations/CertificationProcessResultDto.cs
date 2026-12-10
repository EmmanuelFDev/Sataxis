using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record CertificationProcessResultDto(
    Guid ConnectorRunId,
    string ConnectorRunNumber,
    Guid AccessReconciliationRunId,
    string AccessReconciliationRunNumber,
    Guid CampaignId,
    string CampaignCode,
    int CertificationItemsCreated,
    int DeviationsCreated,
    string Summary
);
