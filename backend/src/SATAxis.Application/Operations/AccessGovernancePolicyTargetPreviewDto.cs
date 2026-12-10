using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record AccessGovernancePolicyTargetPreviewDto(
    string TargetType,
    Guid TargetId,
    string Code,
    string Name
);
