using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationAccessSource(
    string SourceType,
    long? SourceId,
    string SourceCode,
    string SourceName,
    string Reason,
    string ExpectedState = CertificationExpectedStates.Required
);
