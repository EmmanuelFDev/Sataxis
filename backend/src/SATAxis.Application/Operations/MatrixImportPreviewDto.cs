using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record MatrixImportPreviewDto(
    Guid BatchId,
    string Status,
    IReadOnlyList<string> Columns,
    IReadOnlyList<IReadOnlyDictionary<string, string>> Rows,
    int TotalRows,
    int ErrorRows,
    int WarningRows,
    int Page = 1,
    int PageSize = 50,
    string Sheet = ""
);
