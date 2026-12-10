using System.Text.Json.Serialization;

namespace SATAxis.Application.DynamicQueries;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class EntityGetManyDto
{
    public QueryFilterGroupDto? Filter { get; init; }
    public QueryOrderDto[]? Order { get; init; } = Array.Empty<QueryOrderDto>();
    public QueryPaginationDto? Pagination { get; init; } = new();
    public string[]? Fields { get; init; } = new[] { "*" };
    public string[]? Expand { get; init; } = Array.Empty<string>();
    public bool GetPaginationInfo { get; init; }
    public bool IncludeDeleted { get; init; }
    public bool IncludeDeletedReferencedEntities { get; init; }
}
