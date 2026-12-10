using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Operations;

public sealed record ConnectorRunSummaryDto(
    Guid RunId,
    string RunNumber,
    string Status,
    int RecordsRead,
    int RecordsNormalized,
    int ErrorCount,
    int WarningCount,
    string Summary,
    int IdentityCount = 0,
    int AccountCount = 0,
    int AssignmentCount = 0,
    int TechnicalAccessCount = 0
);
