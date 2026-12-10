using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AccessReconciliationRunPublicResponse(
    Guid Id,
    Guid? SecurityMatrixId,
    Guid? SecurityMatrixVersionId,
    Guid? ConnectorRunId,
    string RunNumber,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    int TotalComparedAccesses,
    int MatchingAccesses,
    int NonMatchingAccesses,
    int DeviationCount,
    string Summary
);
