using System.Text.Json.Serialization;

namespace SATAxis.Application.DynamicQueries;

[JsonConverter(typeof(StrictQueryEnumJsonConverter<QueryLogicalOperator>))]
public enum QueryLogicalOperator
{
    AND,
    OR
}
