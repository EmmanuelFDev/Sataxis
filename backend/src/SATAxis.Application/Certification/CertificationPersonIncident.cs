using SATAxis.Application.Diagnostics;

namespace SATAxis.Application.Certification;

public sealed record CertificationPersonIncident(
    string Id,
    string ReasonCode,
    string Title,
    string Message,
    string Severity,
    bool AffectsResult,
    string AccountName,
    string ConnectorName,
    IReadOnlyList<string> Applications,
    int AffectedAccessCount,
    Guid? ConnectorId = null)
{
    public ExternalOperationErrorDiagnostic? Diagnostic { get; init; }
}
