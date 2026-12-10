using SATAxis.Application.Certification;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Connectors;

public sealed record CertificationEvidenceSourceResult(
    Guid ConnectorId,
    string ConnectorCode,
    string ConnectorName,
    string ConnectorType,
    string Status,
    Guid? RunId,
    int RecordsRead,
    int RecordsNormalized,
    int ErrorCount,
    int WarningCount,
    DateTimeOffset? CapturedAt,
    string Message,
    bool Inherited = false,
    int IdentityCount = 0,
    int AccountCount = 0,
    int AssignmentCount = 0,
    int TechnicalAccessCount = 0,
    bool? AbsenceEvidenceComplete = null,
    int? TargetAccountCount = null,
    IReadOnlyList<long>? AbsenceAccountIds = null,
    IReadOnlyList<CertificationExternalAccountAbsence>? ConfirmedAbsentAccounts = null
);
