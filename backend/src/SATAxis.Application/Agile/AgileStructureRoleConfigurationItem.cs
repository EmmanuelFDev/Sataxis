using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record AgileStructureRoleConfigurationItem(
    Guid Id,
    Guid AgileRoleId,
    string AgileRoleCode,
    string AgileRoleName,
    string StructureType,
    Guid StructureId,
    string StructureName,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    string Status,
    IReadOnlyList<Guid> TechnicalRoleIds,
    IReadOnlyList<Guid> TechnicalPermissionIds,
    int AssignedPeople,
    Guid? ExecutionQueueItemId,
    string ExecutionQueueItemStatus,
    [property: JsonIgnore] long InternalId
)
{
    public int TechnicalRoleCount { get; init; } = TechnicalRoleIds.Count;
    public int TechnicalPermissionCount { get; init; } = TechnicalPermissionIds.Count;
    public string RowVersion { get; init; } = string.Empty;
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
