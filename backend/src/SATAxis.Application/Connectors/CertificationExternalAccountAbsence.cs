namespace SATAxis.Application.Connectors;

// Evidencia de identidad de esta captura; no es ausencia de filas de permisos.
public sealed record CertificationExternalAccountAbsence(
    long AccountId,
    long? PersonId,
    string AccountName,
    string ExternalAccountId,
    string ExternalAccountIdType,
    string ExternalScope,
    DateTimeOffset CapturedAt,
    string EvidenceJson);
