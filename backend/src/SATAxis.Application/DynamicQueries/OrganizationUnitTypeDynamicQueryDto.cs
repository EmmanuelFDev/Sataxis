namespace SATAxis.Application.DynamicQueries;

public sealed class OrganizationUnitTypeDynamicQueryDto : DynamicPublicEntityDto
{
    public Guid? CompanyId { get; init; }
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public CompanyDynamicQueryDto? Company { get; init; }
    public IReadOnlyCollection<OrganizationUnitDynamicQueryDto>? OrganizationUnits { get; init; }
}
