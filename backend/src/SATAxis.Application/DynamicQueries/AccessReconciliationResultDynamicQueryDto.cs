namespace SATAxis.Application.DynamicQueries;

public sealed class AccessReconciliationResultDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid AccessReconciliationRunId { get; init; }
    public Guid? AccountId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public Guid? PersonId { get; init; }
    public string ResultType { get; init; } = string.Empty;
    public string Severity { get; init; } = string.Empty;
    public string Details { get; init; } = string.Empty;
    public Guid? TechnicalPermissionId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public Guid? TechnicalRoleId { get; init; }
}
