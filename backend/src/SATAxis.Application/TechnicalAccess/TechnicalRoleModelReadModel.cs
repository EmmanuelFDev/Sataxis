using System.Text.Json.Serialization;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;

namespace SATAxis.Application.TechnicalAccess;

public sealed record TechnicalRoleModelReadModel(
    Guid Id,
    string Code,
    string Name,
    Guid? TechnicalPlatformId,
    Guid? BusinessApplicationId,
    Guid? ConnectorId,
    string Description,
    string Criticality,
    string Status,
    string RowVersion,
    IReadOnlyList<TechnicalAccessCatalogItem> TechnicalPermissions,
    IReadOnlyList<TechnicalAccessCatalogItem> IncludedRoles,
    int ImpactedPeople,
    int PendingChanges,
    string MaterializationMode = "LogicalContainer",
    string DefaultTargetScope = "ContentsOnly",
    Guid? TechnicalAccessResourceId = null,
    TechnicalAccessResourceDefinitionModel? Resource = null,
    IReadOnlyList<TechnicalRoleRelationModel>? RoleRelations = null,
    IReadOnlyList<TechnicalRoleOperationModel>? Operations = null,
    bool DeletionPending = false,
    Guid? DeletionTaskId = null
)
{
    public IReadOnlyList<TechnicalAccessDestination> Destinations { get; init; } = [];

    public IReadOnlyList<string> AllowedActions { get; init; } = [];
    public string Action { get; init; } = string.Empty;
    public string AccessRight { get; init; } = string.Empty;
    public Guid? AccessMechanismId { get; init; }
    public Guid? ModelChangeTaskId { get; init; }
    public AccessChangeTaskDto? GovernedTask { get; init; }

    public IReadOnlyList<GovernedOperationSummaryDto> GovernedOperations { get; init; } = [];
    public IReadOnlyList<GovernedOperationSummaryDto> PendingOperations { get; init; } = [];

    public ConfiguredEffectiveState EffectiveState { get; init; } = new("Inactive", "Inactive", []);

    [JsonIgnore]
    public long InternalId { get; init; }

    [JsonIgnore]
    public long? InternalTechnicalPlatformId { get; init; }

    [JsonIgnore]
    public long? InternalBusinessApplicationId { get; init; }

    [JsonIgnore]
    public long? InternalConnectorId { get; init; }

    [JsonIgnore]
    public long? InternalTechnicalAccessResourceId { get; init; }
}
