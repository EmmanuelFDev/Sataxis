namespace SATAxis.Application.Operations;

public sealed record OrganizationTreeNodeCommand(
    string? Code,
    string? Name,
    string? Description,
    string? Status,
    Guid OrganizationUnitTypeId,
    Guid? ParentId,
    Guid? CompanyId,
    Guid? ResponsiblePersonId,
    byte[]? RowVersion = null,
    [property: System.Text.Json.Serialization.JsonIgnore] IReadOnlyList<string>? RequestedProperties = null,
    IReadOnlyList<OrganizationUnitPositionDefinition>? Positions = null,
    IReadOnlyList<OrganizationUnitPositionVersion>? PositionVersions = null,
    string? OperationReason = null
);
