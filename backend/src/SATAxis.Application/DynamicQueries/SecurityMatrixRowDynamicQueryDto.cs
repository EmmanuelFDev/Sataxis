namespace SATAxis.Application.DynamicQueries;

public sealed class SecurityMatrixRowDynamicQueryDto : DynamicRelatedEntityDto
{
    public Guid SecurityMatrixVersionId { get; init; }
    public int RowNumber { get; init; }
    public Guid? PersonId { get; init; }
    public Guid? OrganizationUnitId { get; init; }
    public Guid? PositionId { get; init; }
    public Guid? AccountId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public Guid? TechnicalAccessResourceId { get; init; }
    public Guid? TechnicalRoleId { get; init; }
    public Guid? TechnicalPermissionId { get; init; }
    public string ExpectedAccessType { get; init; } = string.Empty;
    public string MatrixPattern { get; init; } = string.Empty;
    public DateTimeOffset? ValidFrom { get; init; }
    public DateTimeOffset? ValidTo { get; init; }
    public string SourceFile { get; init; } = string.Empty;
    public string SourceSheet { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
}
