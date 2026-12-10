using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public interface IAccessGovernancePolicyDefinitionValidator
{
    Task<AccessGovernancePolicy> NormalizeDefinitionAsync(AccessGovernancePolicy definition, long? excludedId, CancellationToken ct);
}
