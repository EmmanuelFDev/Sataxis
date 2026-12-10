using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalPermissionModelReadModel(
    Guid Id,
    string Code,
    string Name,
    Guid BusinessApplicationId,
    Guid ConnectorId,
    Guid TechnicalAccessResourceId,
    TechnicalAccessResourceDefinitionModel Resource,
    string Action,
    string Description,
    string Criticality,
    string Status,
    string RowVersion,
    int ImpactedPeople,
    int PendingChanges,
    IReadOnlyList<string> AllowedActions,
    IReadOnlyList<Guid> TechnicalRoleIds,
    IReadOnlyList<TechnicalPermissionOperationModel> Operations,
    bool DeletionPending = false,
    Guid? DeletionTaskId = null
)
{
    public Guid? AccessMechanismId { get; init; }
    public string AccessRight { get; init; } = string.Empty;

    public Guid TechnicalPlatformId { get; init; }

    public Guid? ModelChangeTaskId { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }

    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];

    public ConfiguredEffectiveState EffectiveState { get; init; } = new("Inactive", "Inactive", []);

    [JsonIgnore]
    public long InternalId { get; init; }

    [JsonIgnore]
    public long InternalBusinessApplicationId { get; init; }

    [JsonIgnore]
    public long InternalConnectorId { get; init; }

    [JsonIgnore]
    public long InternalTechnicalAccessResourceId { get; init; }
}
