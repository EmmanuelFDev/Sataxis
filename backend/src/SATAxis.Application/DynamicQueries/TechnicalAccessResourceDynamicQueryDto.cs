namespace SATAxis.Application.DynamicQueries;

public class TechnicalAccessResourceCatalogQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public Guid TechnicalConnectionId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public Guid? ParentTechnicalAccessResourceId { get; init; }
    public string ResourceType { get; init; } = string.Empty;
    public string ExternalReference { get; init; } = string.Empty;
    public string ExternalReferenceType { get; init; } = string.Empty;
    public string? ExternalScope { get; init; }
    public string? ResourcePath { get; init; }
    public string ResolvedExternalReference { get; init; } = string.Empty;
    public string ResolvedExternalReferenceType { get; init; } = string.Empty;
    public string? ResolvedResourcePath { get; init; }
}

public sealed class TechnicalAccessResourceDynamicQueryDto : TechnicalAccessResourceCatalogQueryDto
{
    public TechnicalConnectionDynamicQueryDto? TechnicalConnection { get; init; }
    public BusinessApplicationDynamicQueryDto? BusinessApplication { get; init; }
    public TechnicalAccessResourceDynamicQueryDto? ParentTechnicalAccessResource { get; init; }
    public IReadOnlyCollection<TechnicalAccessResourceDynamicQueryDto>? ChildTechnicalAccessResources { get; init; }
    public IReadOnlyCollection<TechnicalRoleDynamicQueryDto>? TechnicalRoles { get; init; }
    public IReadOnlyCollection<TechnicalPermissionDynamicQueryDto>? TechnicalPermissions { get; init; }
}
