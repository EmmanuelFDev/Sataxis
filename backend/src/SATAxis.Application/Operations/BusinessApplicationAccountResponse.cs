using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record BusinessApplicationAccountResponse(
    Guid Id,
    Guid? PersonId,
    Guid TechnicalPlatformId,
    string Username,
    string Source,
    string Domain,
    string Status
);
