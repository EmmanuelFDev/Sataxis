using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ReportRunDto(
    Guid Id,
    string RunNumber,
    string ReportCode,
    string Format,
    string Status,
    string ContentType,
    string Error
);
