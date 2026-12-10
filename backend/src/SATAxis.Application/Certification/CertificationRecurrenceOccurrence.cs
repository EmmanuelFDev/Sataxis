using SATAxis.Application.Configuration;

namespace SATAxis.Application.Certification;

public sealed record CertificationRecurrenceOccurrence(
    int SequenceNumber,
    DateTime LocalDateTime,
    DateTimeOffset OccursAtUtc
);
