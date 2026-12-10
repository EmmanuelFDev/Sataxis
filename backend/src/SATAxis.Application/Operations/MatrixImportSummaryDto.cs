using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record MatrixImportSummaryDto(
    Guid BatchId,
    string ImportNumber,
    string Status,
    int TotalRows,
    int ValidRows,
    int ErrorRows,
    int WarningRows,
    Guid? CreatedVersionId,
    string Summary
);
