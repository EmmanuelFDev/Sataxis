namespace SATAxis.Application.Certification;

public sealed record CertificationRunIncidentGroup(
    string Id,
    string ReasonCode,
    string Title,
    Guid? ConnectorId,
    string ConnectorName,
    string Severity,
    int IncidentCount,
    int AffectedPeople,
    int KnownAffectedAccesses,
    string NextStep
);
