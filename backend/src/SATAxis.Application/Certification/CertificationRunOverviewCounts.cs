namespace SATAxis.Application.Certification;

/// <summary>Contadores globales de una ejecución; no contiene filas de detalle.</summary>
public sealed record CertificationRunOverviewCounts(
    int TotalPeople,
    int CertifiedPeople,
    int PeopleWithFindings,
    int CoverageIncompletePeople,
    int NoApplicableAccessPeople,
    int CompletelyEvaluatedPeople,
    int TotalAccesses,
    int EvaluatedAccesses,
    int CompliantAccesses,
    int AccessFindings,
    int NotEvaluableAccesses,
    int NotApplicableAccesses,
    int MissingAccesses,
    int ExcessAccesses,
    int ForbiddenAccesses,
    int OrphanAccesses,
    int UnmappedAccesses,
    int NonAccessFindings,
    int CompleteEvidenceSources,
    int PartialEvidenceSources,
    int UnavailableEvidenceSources,
    int NotApplicableEvidenceSources,
    int IncidentCount);
