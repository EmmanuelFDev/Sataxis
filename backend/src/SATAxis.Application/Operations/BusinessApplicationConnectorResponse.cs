using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record BusinessApplicationConnectorResponse(
    Guid Id,
    Guid BusinessApplicationId,
    Guid ConnectorId,
    bool DeletionPending,
    Guid? DeletionTaskId
)
{
    public Guid? ModelChangeTaskId { get; init; }
    public string? ModelChangeStatus { get; init; }
    public byte[] RowVersion { get; init; } = [];

    public byte[] ConfigurationRowVersion { get; init; } = [];
    public string ExternalApplicationIdentifier { get; init; } = string.Empty;
    public bool HasTechnicalAccesses { get; init; }

    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
}
