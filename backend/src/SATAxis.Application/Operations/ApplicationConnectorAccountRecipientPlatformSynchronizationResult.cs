namespace SATAxis.Application.Operations;

public sealed record ApplicationConnectorAccountRecipientPlatformSynchronizationResult(
    int QueriedRoleCount,
    int PresentRoleCount,
    int AbsentRoleCount,
    int QueriedPermissionCount,
    int PresentPermissionCount,
    int AbsentPermissionCount,
    int GeneratedTaskCount
);
