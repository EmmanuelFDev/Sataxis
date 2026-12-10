using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessGovernancePolicyOverlapDto(
    Guid PolicyId,
    string Code,
    string Name,
    bool AppliesToGrant,
    bool AppliesToRevoke
);
