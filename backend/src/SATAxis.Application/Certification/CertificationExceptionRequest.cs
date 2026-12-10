using System.Text.Json;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Certification;

public sealed record CertificationExceptionRequest(
    string Reason,
    IReadOnlyList<Guid> ItemIds,
    int ExpiresInDays = 90
);
