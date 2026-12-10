using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record SaveCostCenterRequest(
    string Code,
    string Name,
    Guid? CompanyId,
    string Status,
    IReadOnlyCollection<Guid>? PersonIds = null,
    string? OperationReason = null
);
