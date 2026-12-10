using System.Text.Json.Serialization;

namespace SATAxis.Application.DynamicQueries;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QueryOrderDto
{
    public string? Field { get; init; }
    public QueryOrderDirection? Direction { get; init; }
}
