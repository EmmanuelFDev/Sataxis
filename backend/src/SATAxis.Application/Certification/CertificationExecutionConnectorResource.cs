using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationExecutionConnectorResource(
    long ConnectorId,
    Guid ConnectorPublicId,
    string ConnectorCode,
    string ConnectorName
);
