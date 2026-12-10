using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

internal sealed record ReportColumnSchema(
    string Key,
    string Label,
    ReportValueKind ValueKind,
    ReportValueDomain? ValueDomain = null,
    string EmptyValue = "—",
    bool Technical = false)
{
    public ReportColumnDto ToDto() => new(
        Key,
        Label,
        ValueKind,
        ValueDomain,
        EmptyValue,
        Technical);
}
