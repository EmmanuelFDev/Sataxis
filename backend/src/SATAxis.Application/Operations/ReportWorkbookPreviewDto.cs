namespace SATAxis.Application.Operations;

public sealed record ReportWorkbookPreviewDto(
    IReadOnlyList<string> SheetNames,
    int SheetIndex,
    int Page,
    int PageSize,
    int Total,
    int ColumnCount,
    IReadOnlyList<IReadOnlyList<string>> Rows);
