using System.Text.Json.Serialization;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record CostCenterResponse(
    Guid Id,
    string Code,
    string Name,
    Guid? CompanyId,
    string Status,
    DateTimeOffset CreatedAt,
    Guid? CreatedBy,
    DateTimeOffset? UpdatedAt,
    Guid? UpdatedBy,
    DateTimeOffset? DeletedAt,
    Guid? DeletedBy,
    bool IsDeleted,
    bool DeletionPending,
    Guid? DeletionTaskId,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations,
    byte[] RowVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<PersonSummaryResponse>? Persons = null
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    public AccessChangeTaskDto? GovernedTask { get; init; }
    public bool CreationPending { get; init; }
}
