namespace SATAxis.Application.Operations;

public sealed record AccessPolicyExceptionChangeSnapshot(
    Guid Id,
    long? CertificationCampaignId,
    long? CertificationItemId,
    long? AccessDeviationId,
    string Justification,
    DateTimeOffset ExpiresAt,
    long? ApprovedBySysUserId,
    string Status,
    string Source,
    IReadOnlyList<long> AccessRemediationTaskIds,
    IReadOnlyList<long> AccessDeviationIds,
    string? EvidenceReference,
    string? RevocationReason = null
)
{
    public string? BaseRowVersion { get; init; }
    public SATAxis.Application.Common.UpdateIntent? UpdateIntent { get; init; }
}
