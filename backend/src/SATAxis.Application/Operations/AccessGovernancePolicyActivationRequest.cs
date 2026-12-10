using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessGovernancePolicyActivationRequest(
    bool ConfirmGlobalScope
);
