using System.Text.Json.Serialization;

namespace SATAxis.Application.Operations;

[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ReportValueKind
{
    Text,
    Semantic,
    Boolean,
    Date,
    DateTime,
    Number,
    List,
    Technical
}
