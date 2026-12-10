using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record MatrixImportAnalysisDto(
    Guid BatchId,
    string Status,
    int TotalRows,
    int ValidRows,
    int ErrorRows,
    int WarningRows,
    int SheetCount,
    IReadOnlyList<MatrixImportSheetAnalysisDto> Sheets,
    IReadOnlyList<MatrixImportColumnAnalysisDto> Columns,
    string SuggestedNextAction
);
