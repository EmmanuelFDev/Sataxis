using System.Text.Json.Serialization;

namespace SATAxis.Application.DynamicQueries;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class EntityGetSingleDto
{
    public string[]? Fields { get; init; } = new[] { "*" };
    public string[]? Expand { get; init; } = Array.Empty<string>();
    public bool IncludeDeleted { get; init; }
    public bool IncludeDeletedReferencedEntities { get; init; }
}
