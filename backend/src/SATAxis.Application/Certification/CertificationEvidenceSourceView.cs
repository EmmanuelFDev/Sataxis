using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationEvidenceSourceView(
    Guid ConnectorId,
    string ConnectorCode,
    string ConnectorName,
    string ConnectorType,
    string Status,
    Guid? ConnectorRunId,
    bool EvidenceAvailable,
    bool Inherited,
    int RecordsRead,
    int RecordsNormalized,
    int ErrorCount,
    int WarningCount,
    DateTimeOffset? CapturedAt,
    string Message,
    int IdentityCount = 0,
    int AccountCount = 0,
    int AssignmentCount = 0,
    int TechnicalAccessCount = 0,
    int? TargetAccountCount = null
);
