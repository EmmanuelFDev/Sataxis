using System.Text.Json;
using System.Text.Json.Serialization;

namespace SATAxis.Application.DynamicQueries;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QueryFilterParamDto
{
    public string? Field { get; init; }
    public QueryFilterOperator? Operator { get; init; }
    public JsonElement Value { get; init; }
}
