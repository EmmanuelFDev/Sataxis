using SATAxis.Application.Configuration;

namespace SATAxis.Application.Certification;

public sealed record CertificationRecurrenceDueWindow(
    CertificationRecurrenceOccurrence? LatestDue,
    CertificationRecurrenceOccurrence? Next,
    int SkippedBeforeLatest
);
