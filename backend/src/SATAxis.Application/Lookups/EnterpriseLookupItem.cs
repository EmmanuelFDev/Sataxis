using System.Text.Json.Serialization;

namespace SATAxis.Application.Lookups;

public sealed record EnterpriseLookupItem(
    [property: JsonIgnore] long InternalId,
    Guid Id,
    string Code,
    string Name,
    string Secondary,
    string Description,
    string Status,
    string Kind,
    [property: JsonIgnore] long? InternalParentId,
    [property: JsonIgnore] long? InternalTechnicalPlatformId,
    [property: JsonIgnore] long? InternalBusinessApplicationId,
    [property: JsonIgnore] long? InternalPersonId
)
{
    public Guid? ParentId { get; init; }
    public Guid? TechnicalPlatformId { get; init; }
    public Guid? BusinessApplicationId { get; init; }
    public Guid? PersonId { get; init; }
}
