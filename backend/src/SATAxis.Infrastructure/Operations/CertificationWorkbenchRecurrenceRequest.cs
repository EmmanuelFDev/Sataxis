using SATAxis.Application.Certification;

namespace SATAxis.Infrastructure.Operations;

internal sealed record CertificationWorkbenchRecurrenceRequest(
    CertificationRecurrenceDefinition? Definition,
    CertificationRecurrenceOccurrence? FirstOccurrence,
    string? Error
);
