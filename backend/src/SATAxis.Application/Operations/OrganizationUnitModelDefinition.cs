namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitModelDefinition(string Code, string Name, string Description, string Status,
    Guid OrganizationUnitTypeId, Guid? ParentId, Guid? CompanyId, Guid? ResponsiblePersonId,
    IReadOnlyList<OrganizationUnitPositionDefinition> Positions);
