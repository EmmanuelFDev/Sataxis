using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record BusinessApplicationAccountTechnicalPermissionResponse(
    Guid AccountId,
    Guid TechnicalPermissionId
);
