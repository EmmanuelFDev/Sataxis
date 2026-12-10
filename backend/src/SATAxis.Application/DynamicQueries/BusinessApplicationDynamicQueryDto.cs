namespace SATAxis.Application.DynamicQueries;

public sealed class BusinessApplicationDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Criticality { get; init; } = string.Empty;
    public Guid? FunctionalOwnerPersonId { get; init; }
    public Guid? TechnicalOwnerPersonId { get; init; }
    public string Status { get; init; } = string.Empty;
    public string CertificationFrequency { get; init; } = string.Empty;
    public PersonDynamicQueryDto? FunctionalOwnerPerson { get; init; }
    public PersonDynamicQueryDto? TechnicalOwnerPerson { get; init; }
    public IReadOnlyCollection<BusinessApplicationBusinessProcessDynamicQueryDto>? BusinessProcessLinks { get; init; }
    public IReadOnlyCollection<BusinessApplicationConnectorDynamicQueryDto>? ConnectorLinks { get; init; }
    public IReadOnlyCollection<TechnicalAccessResourceDynamicQueryDto>? TechnicalAccessResources { get; init; }
    public IReadOnlyCollection<TechnicalRoleDynamicQueryDto>? TechnicalRoles { get; init; }
    public IReadOnlyCollection<TechnicalPermissionDynamicQueryDto>? TechnicalPermissions { get; init; }
}
