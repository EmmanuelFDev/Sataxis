using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using System.Text.Json.Serialization;

namespace SATAxis.Application.Agile;

public sealed record AgileTransverseNode(
    string Key,
    string Kind,
    Guid Id,
    string Code,
    string Name,
    string ParentKey,
    string OwnerName,
    string Status,
    int Members,
    int StructureRoleConfigurationCount,
    int PendingChanges
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
}
