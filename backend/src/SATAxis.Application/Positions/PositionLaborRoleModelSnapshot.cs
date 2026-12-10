namespace SATAxis.Application.Positions;

public sealed record PositionLaborRoleModelSnapshot(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string Criticality,
    string Status,
    IReadOnlyList<Guid> LaborRoleIds,
    Guid? ResponsiblePersonId = null
);
