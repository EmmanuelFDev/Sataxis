namespace SATAxis.Application.DynamicQueries;

public sealed class DetectedIdentityDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid ConnectorRunId { get; init; }
    public Guid? PersonId { get; init; }
    public string ExternalId { get; init; } = string.Empty;
    public string EmployeeNumber { get; init; } = string.Empty;
    public string DisplayName { get; init; } = string.Empty;
    public string Email { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
}
