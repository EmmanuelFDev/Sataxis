using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record PersonAgileRoleAssignmentItem(
    Guid Id,
    Guid PersonId,
    string PersonName,
    string EmployeeNumber,
    string Email,
    string PositionName,
    string OrganizationUnitName,
    string AssignmentMode,
    string StructureType,
    Guid StructureId,
    string StructureName,
    Guid AgileRoleId,
    string AgileRoleCode,
    string AgileRoleName,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    DateTimeOffset? RemovalRequestedAt,
    DateTimeOffset? RemovalCompletedAt,
    DateTimeOffset? RemovalFailedAt,
    string RemovalReason,
    string RemovalFailure,
    string Status,
    int DerivedTechnicalPermissionCount,
    int UnexpectedTechnicalPermissionCount,
    int SoDConflictCount,
    Guid? ExecutionQueueItemId,
    string ExecutionQueueItemStatus,
    [property: JsonIgnore] long InternalId
)
{
    public string RowVersion { get; init; } = string.Empty;
    public int RequiredApprovalCount { get; init; }
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];

    /// <summary>Período común con el contexto habilitado. El estado operativo de la asignación se informa por separado.</summary>
    public AgileValidityPeriod? EffectiveValidity { get; init; }
}
