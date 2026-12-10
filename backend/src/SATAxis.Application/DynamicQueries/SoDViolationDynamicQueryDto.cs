namespace SATAxis.Application.DynamicQueries;

public sealed class SoDViolationDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid SoDRuleId { get; init; }
    public Guid? AccessDeviationId { get; init; }
    public Guid? AccountId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public Guid? PersonId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public string Severity { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset DetectedAt { get; init; }
    public string Details { get; init; } = string.Empty;
}
