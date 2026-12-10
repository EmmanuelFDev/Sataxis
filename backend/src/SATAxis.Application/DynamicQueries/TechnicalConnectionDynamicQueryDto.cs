namespace SATAxis.Application.DynamicQueries;

public sealed class TechnicalConnectionDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string Type { get; init; } = string.Empty;
    public Guid TechnicalPlatformId { get; init; }
    public string Status { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public TechnicalPlatformDynamicQueryDto? TechnicalPlatform { get; init; }
    public IReadOnlyCollection<ConnectorDynamicQueryDto>? Connectors { get; init; }
    public IReadOnlyCollection<AccountTechnicalConnectionDynamicQueryDto>? AccountTechnicalConnections { get; init; }
    public IReadOnlyCollection<TechnicalAccessResourceDynamicQueryDto>? TechnicalAccessResources { get; init; }
}
