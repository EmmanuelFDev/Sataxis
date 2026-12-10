using SATAxis.Application.Common;

namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitPositionLaborRoleItem(
    Guid LaborRoleId,
    string Code,
    string Name,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    string Status,
    Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations
);
