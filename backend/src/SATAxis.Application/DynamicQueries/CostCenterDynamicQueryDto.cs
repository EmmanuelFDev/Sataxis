namespace SATAxis.Application.DynamicQueries;

public sealed class CostCenterDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public Guid? CompanyId { get; init; }
    public string Status { get; init; } = string.Empty;
    public CompanyDynamicQueryDto? Company { get; init; }
    public IReadOnlyCollection<PersonDynamicQueryDto>? Persons { get; init; }
}
