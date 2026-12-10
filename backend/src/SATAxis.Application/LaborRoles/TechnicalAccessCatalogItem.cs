using System.Text.Json.Serialization;

namespace SATAxis.Application.LaborRoles;

public sealed record TechnicalAccessCatalogItem(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string Status,
    string Criticality,
    Guid? TechnicalPlatformPublicId,
    string? TechnicalPlatformName,
    Guid? BusinessApplicationPublicId,
    string? ApplicationName,
    Guid? ConnectorPublicId,
    string? ConnectorName,
    string Kind,
    [property: JsonIgnore] long InternalId,
    [property: JsonIgnore] long? InternalTechnicalPlatformId,
    [property: JsonIgnore] long? InternalBusinessApplicationId,
    [property: JsonIgnore] long? InternalConnectorId
)
{
    public string? MaterializationMode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Action { get; init; }
    public IReadOnlyList<TechnicalAccessDestination> Destinations { get; init; } = [];

    [JsonIgnore]
    public long? TechnicalPlatformId => InternalTechnicalPlatformId;

    [JsonIgnore]
    public long? BusinessApplicationId => InternalBusinessApplicationId;

    [JsonIgnore]
    public long? ConnectorId => InternalConnectorId;
}
