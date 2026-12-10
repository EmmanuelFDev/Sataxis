using System.Text.Json.Serialization;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Operations;

public sealed record PrepareEntityAccessChangeTaskRequest(
    string EntityType,
    long EntityId,
    string JobType,
    string OperationType,
    string Summary,
    string? Reason,
    string? BeforeJson,
    string? AfterJson,
    IReadOnlyList<long>? PersonIds,
    bool Execute = true,
    bool DryRun = false,
    IReadOnlyList<AccessChangeItem>? AddedRoles = null,
    IReadOnlyList<AccessChangeItem>? RemovedRoles = null,
    IReadOnlyList<AccessChangeItem>? AddedPermissions = null,
    IReadOnlyList<AccessChangeItem>? RemovedPermissions = null,
    IReadOnlyList<AccessChangeExecutionResource>? Resources = null,
    string? OperationVariant = null,
    string? ModelDefinitionJson = null,
    UpdateIntent? UpdateIntent = null,
    string? BaseRowVersion = null,
    [property: JsonIgnore] IReadOnlyList<Guid>? ModelDependencyTaskIds = null,
    IReadOnlyList<string>? OperationTypes = null,
    [property: JsonIgnore] string? GovernanceEntityType = null,
    [property: JsonIgnore] IReadOnlyList<ModelChangePolicyScope>? PolicyScopes = null,
    [property: JsonIgnore] DateTimeOffset? AvailableAt = null,
    [property: JsonIgnore] OperationReasonContext? InternalOperationReasonContext = null,
    [property: JsonIgnore] IReadOnlyList<ModelApprovalTargetScope>? ApprovalTargetScopes = null,
    [property: JsonIgnore] string? LinkedUserCommandJson = null,
    [property: JsonIgnore] long? InternalParentExecutionQueueItemId = null,
    [property: JsonIgnore] IReadOnlyList<Guid>? InternalAdmissionOriginTaskIds = null,
    [property: JsonIgnore] IReadOnlyList<string>? RequiredResourcePermissionKeys = null
);

public sealed record ModelApprovalTargetScope(ModelChangePolicyScope Scope, IReadOnlyList<ModelApprovalTechnicalTarget> Targets);
public sealed record ModelApprovalTechnicalTarget(long ApplicationId, long ConnectorId);
