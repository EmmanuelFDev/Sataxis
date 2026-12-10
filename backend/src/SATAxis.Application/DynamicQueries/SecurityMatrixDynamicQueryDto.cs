namespace SATAxis.Application.DynamicQueries;

public sealed class SecurityMatrixDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string MatrixType { get; init; } = string.Empty;
    public Guid MatrixGroupId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public Guid? OrganizationUnitId { get; init; }
    public Guid? OwnerPersonId { get; init; }
    public Guid? CurrentVersionId { get; init; }
    public Guid? PublishedVersionId { get; init; }
    public string Status { get; init; } = string.Empty;
    public bool IsBaseline { get; init; }
    public DateTimeOffset? EffectiveFrom { get; init; }
    public DateTimeOffset? EffectiveTo { get; init; }
    public string Notes { get; init; } = string.Empty;
    public MatrixGroupDynamicQueryDto? MatrixGroup { get; init; }
    public BusinessApplicationDynamicQueryDto? BusinessApplication { get; init; }
    public TechnicalPlatformDynamicQueryDto? TechnicalPlatform { get; init; }
    public OrganizationUnitDynamicQueryDto? OrganizationUnit { get; init; }
    public PersonDynamicQueryDto? OwnerPerson { get; init; }
    public SecurityMatrixVersionDynamicQueryDto? CurrentVersion { get; init; }
    public SecurityMatrixVersionDynamicQueryDto? PublishedVersion { get; init; }
    public IReadOnlyCollection<SecurityMatrixVersionDynamicQueryDto>? Versions { get; init; }
}
