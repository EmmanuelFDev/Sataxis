using System.Text.Json.Serialization;

namespace SATAxis.Application.DynamicQueries;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QueryPaginationDto
{
    public int? Page { get; init; }
    public int? Size { get; init; }
}
