namespace SATAxis.Application.DynamicQueries;

public sealed class SoDRuleDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public Guid? BusinessApplicationId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public Guid? FirstTechnicalRoleId { get; init; }
    public Guid? FirstTechnicalPermissionId { get; init; }
    public Guid? SecondTechnicalRoleId { get; init; }
    public Guid? SecondTechnicalPermissionId { get; init; }
    public string IncompatibilityType { get; init; } = string.Empty;
    public string Severity { get; init; } = string.Empty;
    public bool RequiresAccessException { get; init; }
    public string Status { get; init; } = string.Empty;
    public DateTimeOffset? ValidFrom { get; init; }
    public DateTimeOffset? ValidTo { get; init; }
    public string DefinitionSource { get; init; } = string.Empty;
    public Guid? SuggestedBySecurityMatrixVersionId { get; init; }
    public BusinessApplicationDynamicQueryDto? BusinessApplication { get; init; }
    public TechnicalPlatformDynamicQueryDto? TechnicalPlatform { get; init; }
    public TechnicalRoleDynamicQueryDto? FirstTechnicalRole { get; init; }
    public TechnicalPermissionDynamicQueryDto? FirstTechnicalPermission { get; init; }
    public TechnicalRoleDynamicQueryDto? SecondTechnicalRole { get; init; }
    public TechnicalPermissionDynamicQueryDto? SecondTechnicalPermission { get; init; }
    public SecurityMatrixVersionDynamicQueryDto? SuggestedBySecurityMatrixVersion { get; init; }
}
