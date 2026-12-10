namespace SATAxis.Application.Operations;

public sealed record ReportExportRequest(
    Guid RequestId,
    string ReportCode,
    string Format,
    DateTimeOffset? DateFrom = null,
    DateTimeOffset? DateTo = null,
    string FiltersJson = "{}"
);

public sealed record ReportExportResult(
    Guid ReportId,
    Guid QueueItemId,
    string Status,
    string Message,
    string Format,
    string ContentType
);
