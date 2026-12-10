namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitPositionEditorSnapshotResponse(
    Guid OrganizationUnitId,
    IReadOnlyList<OrganizationUnitPositionEditorItem> Positions
);
