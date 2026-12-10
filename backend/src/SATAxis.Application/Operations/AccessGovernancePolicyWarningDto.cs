using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessGovernancePolicyWarningDto(
    string Code,
    string Message
);
