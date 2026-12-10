using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationObservedSource(
    string SourceType,
    long? ConnectorId,
    long? ConnectorRunId,
    string ExternalReference,
    string SourceName,
    DateTimeOffset? ObservedAt,
    string RawReference
);
