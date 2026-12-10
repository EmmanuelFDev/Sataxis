namespace SATAxis.Application.Operations;

public sealed record SaveOrganizationUnitTypeRequest(
    Guid? CompanyId,
    string Code,
    string Name,
    string Description,
    string Status,
    string? OperationReason = null
);
