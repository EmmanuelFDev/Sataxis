namespace SATAxis.Application.DynamicQueries;

public sealed class TechnicalPlatformDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Criticality { get; init; } = string.Empty;
    public Guid? TechnicalOwnerPersonId { get; init; }
    public Guid? FunctionalOwnerPersonId { get; init; }
    public Guid? SecurityOwnerPersonId { get; init; }
    public string Environment { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public PersonDynamicQueryDto? TechnicalOwnerPerson { get; init; }
    public PersonDynamicQueryDto? FunctionalOwnerPerson { get; init; }
    public PersonDynamicQueryDto? SecurityOwnerPerson { get; init; }
    public IReadOnlyCollection<TechnicalConnectionDynamicQueryDto>? TechnicalConnections { get; init; }
    public IReadOnlyCollection<AccountDynamicQueryDto>? Accounts { get; init; }
}
