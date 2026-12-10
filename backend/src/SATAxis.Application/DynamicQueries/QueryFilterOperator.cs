using System.Text.Json.Serialization;

namespace SATAxis.Application.DynamicQueries;

[JsonConverter(typeof(StrictQueryEnumJsonConverter<QueryFilterOperator>))]
public enum QueryFilterOperator
{
    EQUAL,
    NOTEQUAL,
    GREATER,
    GREATEREQ,
    LESS,
    LESSEQ,
    BETWEEN,
    NOTBETWEEN,
    IN,
    NOTIN,
    CONTAINS,
    NOTCONTAINS,
    LIKE,
    NOTLIKE,
    STARTSWITH,
    ENDSWITH
}
