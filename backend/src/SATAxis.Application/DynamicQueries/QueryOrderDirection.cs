using System.Text.Json.Serialization;

namespace SATAxis.Application.DynamicQueries;

[JsonConverter(typeof(StrictQueryEnumJsonConverter<QueryOrderDirection>))]
public enum QueryOrderDirection
{
    ASC,
    DESC
}
