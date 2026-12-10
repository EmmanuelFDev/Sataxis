using SATAxis.Application.Lookups;

using System.Text.Json.Serialization;

namespace SATAxis.Application.Positions;

public sealed record PositionLaborRoleLookupItem(
    Guid Id,
    Guid RelationId,
    string Code,
    string Name,
    string Secondary,
    string Description,
    string Status,
    string Kind,
    bool DeletionPending,
    Guid? DeletionTaskId,
    IReadOnlyList<SATAxis.Application.Operations.GovernedOperationSummaryDto> GovernedOperations
);
