namespace SATAxis.Application.DynamicQueries;

public sealed class AccessRemediationEvidenceDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid AccessRemediationTaskId { get; init; }
    public string FileName { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public string ContentHash { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
}
