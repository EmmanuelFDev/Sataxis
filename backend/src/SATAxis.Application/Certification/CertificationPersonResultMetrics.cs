namespace SATAxis.Application.Certification;

public sealed record CertificationPersonResultMetrics(
    string Status,
    int TotalItems,
    int EvaluatedCount,
    int CompliantCount,
    int FindingCount,
    int NotEvaluableCount,
    bool EvidenceComplete,
    bool WithoutApplicableAccess,
    int NotApplicableCount = 0,
    string EvaluationCoverage = CertificationPersonEvaluationCoverageStatuses.Complete,
    bool SourceEvidenceComplete = true,
    bool RecipientCoverageComplete = true
)
{
    public int AccountFindingCount { get; init; }
    public int TotalDeviationCount => FindingCount + AccountFindingCount;
}
