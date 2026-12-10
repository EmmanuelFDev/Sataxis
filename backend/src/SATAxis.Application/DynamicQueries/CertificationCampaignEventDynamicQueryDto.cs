namespace SATAxis.Application.DynamicQueries;

public sealed class CertificationCampaignEventDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid CertificationCampaignId { get; init; }
    public Guid? CertificationCampaignRunId { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public string Stage { get; init; } = string.Empty;
    public string Level { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
}
