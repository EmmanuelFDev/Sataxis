using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationExceptionResult(
    Guid RunId,
    int Requested,
    int Created,
    DateTimeOffset ExpiresAt,
    string Message
);
