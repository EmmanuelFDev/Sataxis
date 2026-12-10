using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ConnectorTestResultDto(
    bool Success,
    string Message,
    IReadOnlyDictionary<string, object?> Details
);
