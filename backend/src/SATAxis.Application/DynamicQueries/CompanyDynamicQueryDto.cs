namespace SATAxis.Application.DynamicQueries;

public sealed class CompanyDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string LegalName { get; init; } = string.Empty;
    public string? TaxId { get; init; }
    public string Description { get; init; } = string.Empty;
    public IReadOnlyCollection<OrganizationUnitTypeDynamicQueryDto>? OrganizationUnitTypes { get; init; }
    public IReadOnlyCollection<BusinessProcessDynamicQueryDto>? BusinessProcesses { get; init; }
    public IReadOnlyCollection<OrganizationUnitDynamicQueryDto>? OrganizationUnits { get; init; }
    public IReadOnlyCollection<CostCenterDynamicQueryDto>? CostCenters { get; init; }
    public IReadOnlyCollection<PersonDynamicQueryDto>? Persons { get; init; }
}
