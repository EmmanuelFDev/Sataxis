using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.LaborRoles;

public sealed record LaborRoleModelReadModel(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string Criticality,
    string Status,
    string RowVersion,
    IReadOnlyList<TechnicalAccessCatalogItem> TechnicalRoles,
    IReadOnlyList<TechnicalAccessCatalogItem> TechnicalPermissions,
    bool DeletionPending,
    Guid? DeletionTaskId,
    bool ModelChangePending,
    Guid? ModelChangeTaskId,
    IReadOnlyList<Guid> TechnicalRoleRemovalPendingIds,
    IReadOnlyList<Guid> TechnicalPermissionRemovalPendingIds,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    [property: JsonIgnore] long InternalId
)
{
    public AccessChangeTaskDto? GovernedTask { get; init; }
    public IReadOnlyList<SATAxis.Application.Operations.GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
