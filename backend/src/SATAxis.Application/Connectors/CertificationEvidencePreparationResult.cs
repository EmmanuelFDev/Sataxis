using SATAxis.Application.Certification;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Connectors;

public sealed record CertificationEvidencePreparationResult(
    bool Succeeded,
    DateTimeOffset CapturedAt,
    IReadOnlyList<CertificationEvidenceSourceResult> Sources,
    IReadOnlyList<string> Errors,
    IReadOnlyList<string> Warnings
)
{
    public int RecordsRead => Sources.Sum(x => x.RecordsRead);
    public int RecordsNormalized => Sources.Sum(x => x.RecordsNormalized);
}
