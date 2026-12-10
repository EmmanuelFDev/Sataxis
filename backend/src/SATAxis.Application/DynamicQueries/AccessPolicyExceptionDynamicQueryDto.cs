namespace SATAxis.Application.DynamicQueries;

public sealed class AccessPolicyExceptionDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid? AccessDeviationId { get; init; }
    public Guid? ApprovedBySysUserId { get; init; }
    public Guid? CertificationCampaignId { get; init; }
    public Guid? CertificationItemId { get; init; }
    public string Justification { get; init; } = string.Empty;
    public DateTimeOffset ExpiresAt { get; init; }
    public string Status { get; init; } = string.Empty;
}
