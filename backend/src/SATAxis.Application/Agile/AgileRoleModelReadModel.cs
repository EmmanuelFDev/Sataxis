using System.Text.Json.Serialization;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Agile;

public sealed record AgileRoleModelReadModel(
    Guid Id,
    string Code,
    string Name,
    string Description,
    string Status,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    int AssignmentCount,
    IReadOnlyList<SATAxis.Application.LaborRoles.TechnicalAccessCatalogItem> TechnicalRoles,
    IReadOnlyList<SATAxis.Application.LaborRoles.TechnicalAccessCatalogItem> TechnicalPermissions,
    [property: JsonIgnore] long InternalId
)
{
    public string RowVersion { get; init; } = string.Empty;
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public AccessChangeTaskDto? GovernedTask { get; init; }
}
