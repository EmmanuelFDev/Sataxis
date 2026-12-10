using SATAxis.Application.Lookups;

using System.Text.Json.Serialization;

namespace SATAxis.Application.Positions;

public sealed record PositionLaborRoleModelReadModel(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string Criticality,
    string Status,
    string RowVersion,
    IReadOnlyList<PositionLaborRoleLookupItem> LaborRoles,
    int ImpactedPeople,
    int PendingChanges,
    IReadOnlyList<SATAxis.Application.Operations.GovernedOperationSummaryDto> GovernedOperations,
    IReadOnlyList<SATAxis.Application.Operations.GovernedOperationSummaryDto> RelationshipGovernedOperations,
    [property: JsonIgnore] long InternalId,
    Guid? ReconciliationTaskId = null
)
{
    public Guid? ResponsiblePersonId { get; init; }
    public string? ResponsiblePersonName { get; init; }
    public SATAxis.Application.Operations.AccessChangeTaskDto? GovernedTask { get; init; }
    public IReadOnlyList<SATAxis.Application.Operations.GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
