using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record RunCertificationProcessRequest(
    Guid ConnectorId,
    Guid? SecurityMatrixId = null,
    Guid? SecurityMatrixVersionId = null,
    string CampaignName = "",
    DateTimeOffset? DueDate = null,
    bool StartCampaign = true
);
