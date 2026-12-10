namespace SATAxis.Application.Certification;

public sealed record CertificationPersonAccessDetail(
    Guid RunId,
    CertificationPersonResult PersonResult,
    IReadOnlyList<CertificationEvaluation> Accesses,
    IReadOnlyList<CertificationPersonIncident>? Incidents = null
)
{
    public IReadOnlyList<CertificationEvaluation> Evaluations { get; init; } = [];
    public IReadOnlyList<CertificationAccessDeviationView> AccessDeviations { get; init; } = [];
    public long MaxEvidenceAttachmentBytes { get; init; } = 50L * 1024L * 1024L;
}
