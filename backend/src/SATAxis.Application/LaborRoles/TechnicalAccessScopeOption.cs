using System.Text.Json.Serialization;

namespace SATAxis.Application.LaborRoles;

public sealed record TechnicalAccessScopeOption(
    Guid TechnicalPlatformPublicId,
    string TechnicalPlatformName,
    Guid BusinessApplicationPublicId,
    string ApplicationName,
    Guid ConnectorPublicId,
    string ConnectorName,
    [property: JsonIgnore] long InternalTechnicalPlatformId,
    [property: JsonIgnore] long InternalBusinessApplicationId,
    [property: JsonIgnore] long InternalConnectorId
)
{
    [JsonIgnore]
    public long TechnicalPlatformId => InternalTechnicalPlatformId;

    [JsonIgnore]
    public long BusinessApplicationId => InternalBusinessApplicationId;

    [JsonIgnore]
    public long ConnectorId => InternalConnectorId;
}
