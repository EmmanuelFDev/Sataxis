namespace SATAxis.Application.DynamicQueries;

public sealed class ConnectorDynamicQueryDto : DynamicPublicEntityDto
{
    public string Code { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public Guid TechnicalConnectionId { get; init; }
    public string Description { get; init; } = string.Empty;
    public string Status { get; init; } = string.Empty;
    public bool SupportsRemediation { get; init; }
    public bool ReadOnlyMode { get; init; }
    public TechnicalConnectionDynamicQueryDto? TechnicalConnection { get; init; }
    public IReadOnlyCollection<BusinessApplicationConnectorDynamicQueryDto>? BusinessApplicationConnectors { get; init; }
    public IReadOnlyCollection<TechnicalRoleDynamicQueryDto>? TechnicalRoles { get; init; }
    public IReadOnlyCollection<TechnicalPermissionDynamicQueryDto>? TechnicalPermissions { get; init; }
}
