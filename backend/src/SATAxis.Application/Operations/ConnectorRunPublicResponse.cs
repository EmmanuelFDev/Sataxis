using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ConnectorRunPublicResponse(
    Guid Id,
    Guid? ConnectorId,
    string RunNumber,
    string Status,
    string TriggeredBy,
    bool DryRun,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    int RecordsRead,
    int RecordsNormalized,
    int ErrorCount,
    int WarningCount,
    string Summary,
    IReadOnlyList<ConnectorRunWarningPublicResponse>? Warnings = null
);
