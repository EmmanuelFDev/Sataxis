using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record MatrixImportSheetAnalysisDto(
    string Name,
    int RowCount,
    int ColumnCount,
    string MainPattern,
    IReadOnlyList<string> Patterns,
    IReadOnlyList<string> Columns
);
