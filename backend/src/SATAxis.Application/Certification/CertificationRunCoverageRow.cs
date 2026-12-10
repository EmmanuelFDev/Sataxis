namespace SATAxis.Application.Certification;

public sealed record CertificationRunCoverageRow(
    string Id,
    string Label,
    int People,
    int CompletelyEvaluatedPeople,
    int CoverageIncompletePeople,
    int ApplicableAccesses,
    int EvaluatedAccesses,
    int CompliantAccesses,
    int NotEvaluableAccesses,
    int AccessFindings,
    int AccountFindings,
    bool HasIncompleteEvidence
);
