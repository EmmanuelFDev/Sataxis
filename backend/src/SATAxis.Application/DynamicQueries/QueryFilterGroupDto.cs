using System.Text.Json.Serialization;

namespace SATAxis.Application.DynamicQueries;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed class QueryFilterGroupDto
{
    [JsonConverter(typeof(StrictQueryEnumJsonConverter<QueryLogicalOperator>))]
    public QueryLogicalOperator Operator { get; init; } = QueryLogicalOperator.AND;
    public QueryFilterParamDto[]? Filters { get; init; } = Array.Empty<QueryFilterParamDto>();
    public QueryFilterGroupDto[]? Groups { get; init; } = Array.Empty<QueryFilterGroupDto>();
}
