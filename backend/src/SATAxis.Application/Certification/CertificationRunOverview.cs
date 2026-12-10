namespace SATAxis.Application.Certification;

public sealed record CertificationRunOverview(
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
    IReadOnlyList<CertificationRunIncidentGroup> IncidentGroups
);
