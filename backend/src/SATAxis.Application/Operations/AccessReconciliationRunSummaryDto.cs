using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record AccessReconciliationRunSummaryDto(
    Guid RunId,
    string RunNumber,
    string Status,
    int TotalComparedAccesses,
    int MatchingAccesses,
    int NonMatchingAccesses,
    int DeviationCount,
    decimal MatchRatePercentage,
    decimal DeviationRatePercentage
);
