using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record AgileRoleCatalogItem(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string Status,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    int TechnicalRoleCount,
    int TechnicalPermissionCount,
    int StructureConfigurationCount,
    int AssignedPeople,
    int PendingChangeCount,
    [property: JsonIgnore] long InternalId
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
