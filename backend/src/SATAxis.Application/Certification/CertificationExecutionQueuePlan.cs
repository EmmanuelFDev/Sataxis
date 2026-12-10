using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationExecutionQueuePlan(
    long CampaignId,
    Guid CampaignPublicId,
    IReadOnlyList<CertificationExecutionConnectorResource> Connectors
);
