using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record AgileStructureListItem(
    Guid Id,
    string Kind,
    string Code,
    string Name,
    string ParentName,
    string OwnerName,
    string Status,
    DateTimeOffset? ValidFrom,
    DateTimeOffset? ValidTo,
    int MemberCount,
    int StructureRoleConfigurationCount,
    int PendingChangeCount,
    [property: JsonIgnore] long InternalId,
    string? ProductOwnerName = null,
    string? TechnicalLeadName = null,
    string? FunctionalOwnerName = null
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
