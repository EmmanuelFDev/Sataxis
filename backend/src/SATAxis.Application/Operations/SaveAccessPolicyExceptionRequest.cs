using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SaveAccessPolicyExceptionRequest(
    Guid? CertificationCampaignId,
    Guid? CertificationItemId,
    Guid? AccessDeviationId,
    string Justification,
    DateTimeOffset ExpiresAt,
    string? OperationReason = null
);
