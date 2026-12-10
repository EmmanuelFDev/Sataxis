namespace SATAxis.Application.DynamicQueries;

public sealed class ReportRunDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid? ReportDefinitionId { get; init; }
    public string RunNumber { get; init; } = string.Empty;
    public string ReportCode { get; init; } = string.Empty;
    public string Format { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public string ContentType { get; init; } = string.Empty;
    public DateTimeOffset RequestedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; init; }
    public DateTimeOffset? DateFrom { get; init; }
    public DateTimeOffset? DateTo { get; init; }
}
