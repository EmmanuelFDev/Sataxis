namespace SATAxis.Application.Operations;

public sealed record GovernedEntityStateDto(
    Guid EntityId,
    bool IsDeleted,
    IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations
)
{
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public bool? CreationPending { get; init; }
}
