using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record BusinessApplicationAccountTechnicalRoleResponse(
    Guid AccountId,
    Guid TechnicalRoleId
);
