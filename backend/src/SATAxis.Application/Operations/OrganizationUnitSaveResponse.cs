namespace SATAxis.Application.Operations;

public sealed record OrganizationUnitSaveResponse(bool Saved, string Type, Guid Id, Guid? ReconciliationTaskId,
    AccessChangeTaskDto? GovernedTask = null,
    OrganizationUnitPositionEditorSnapshotResponse? PositionSnapshot = null);
