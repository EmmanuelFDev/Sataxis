namespace SATAxis.Application.DynamicQueries;

public sealed class DetectedTechnicalAccessDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid ConnectorRunId { get; init; }
    public Guid? AccountId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public Guid? PersonId { get; init; }
    public Guid? TechnicalPermissionId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public Guid? TechnicalRoleId { get; init; }
    public string ExternalTechnicalAccessId { get; init; } = string.Empty;
    public string TechnicalAccessCode { get; init; } = string.Empty;
    public string TechnicalAccessName { get; init; } = string.Empty;
    public string Source { get; init; } = string.Empty;
}
