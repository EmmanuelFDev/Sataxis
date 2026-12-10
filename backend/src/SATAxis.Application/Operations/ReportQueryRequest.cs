namespace SATAxis.Application.Operations;

public sealed record ReportQueryRequest(
    string ReportCode,
    DateTimeOffset? DateFrom = null,
    DateTimeOffset? DateTo = null,
    string FiltersJson = "{}",
    int Page = 1,
    int PageSize = 25,
    string? SortBy = null,
    string? SortDir = null
);

public sealed record ReportColumnDto(
    string Key,
    string Label,
    ReportValueKind ValueKind,
    ReportValueDomain? ValueDomain,
    string EmptyValue,
    bool Technical
);

public sealed record ReportPageDto(
    string ReportCode,
    string Title,
    DateTimeOffset GeneratedAt,
    string TimeZone,
    DateTimeOffset? DateFrom,
    DateTimeOffset? DateTo,
    IReadOnlyDictionary<string, string> Kpis,
    IReadOnlyList<ReportColumnDto> Columns,
    IReadOnlyList<ReportColumnDto> AvailableColumns,
    IReadOnlyList<IReadOnlyDictionary<string, string>> Items,
    int Total,
    int Page,
    int PageSize,
    ReportExportCapabilitiesDto ExportCapabilities
);
