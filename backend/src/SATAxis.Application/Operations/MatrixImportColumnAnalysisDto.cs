using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record MatrixImportColumnAnalysisDto(
    string Name,
    string Label,
    int FilledRows,
    int EmptyRows,
    bool Required,
    bool Technical,
    IReadOnlyList<string> Samples
);
