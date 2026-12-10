using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record GenerateReportRequest(
    string ReportCode,
    string Format = "CSV",
    DateTimeOffset? DateFrom = null,
    DateTimeOffset? DateTo = null,
    string FiltersJson = "{}"
);
