using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ConnectorPreviewResultDto(
    bool Success,
    string Message,
    int RecordsRead,
    IReadOnlyList<IReadOnlyDictionary<string, string>> SampleRows,
    IReadOnlyList<string> Activity,
    IReadOnlyDictionary<string, object?> Details
);
