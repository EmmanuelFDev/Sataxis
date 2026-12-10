using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Clasifica el comando del productor, antes de resolver alias de aprobación.</summary>
internal static class LocalModelChangeCatalog
{
    internal static Guid? SubmissionKey(IAccessChangeTaskApplicationService? tasks)
        => (tasks as AccessChangeTaskApplicationService)?.ModelSubmissionKey;

    internal static bool Matches(PrepareEntityAccessChangeTaskRequest request)
    {
        var applicationDefinition = request.EntityType == nameof(BusinessApplication)
            && request.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
            && request.OperationVariant == BusinessApplicationManagementService.ModelVariant;
        if (!request.Execute || request.DryRun || request.EntityId <= 0
            || request.InternalParentExecutionQueueItemId.HasValue || request.LinkedUserCommandJson is not null
            || request.InternalAdmissionOriginTaskIds is { Count: > 0 } || request.ModelDependencyTaskIds is { Count: > 0 }
            || request.GovernanceEntityType is not null || !applicationDefinition && (request.ApprovalTargetScopes is not null || request.PolicyScopes is not null)
            || request.Resources is { Count: > 0 } || request.AddedRoles is { Count: > 0 } || request.RemovedRoles is { Count: > 0 }
            || request.AddedPermissions is { Count: > 0 } || request.RemovedPermissions is { Count: > 0 }
            || request.PersonIds is { Count: > 0 } && request.EntityType is not (nameof(CostCenter) or nameof(AccessDeviation))
                && !(request.EntityType == nameof(Account) && request.OperationVariant == AccountDiscovery.MainAccountService.OperationVariant)) return false;

        var operations = request.OperationTypes ?? [request.OperationType];
        if (operations.Count == 0 || operations[0] != request.OperationType
            || operations.Distinct(StringComparer.Ordinal).Count() != operations.Count
            || operations.Count > 1 && (operations.Contains("Delete") || operations.Contains("Create")
                || operations.Contains("Activate") && operations.Contains("Deactivate"))) return false;

        var deletion = request.OperationType == "Delete";
        // Las bajas de Grupo y Rol son anteriores a CatalogDeletion. El resto de las
        // definiciones de seguridad usa SecurityDefinition sólo para esos dos tipos.
        var variant = request.OperationVariant;
        if (applicationDefinition)
            return request.ModelDefinitionJson is not null && request.BaseRowVersion is not null
                && request.PolicyScopes is { Count: > 0 } scopes && scopes.All(BusinessApplicationManagementService.IsLocalDefinitionScope)
                && operations.ToHashSet(StringComparer.Ordinal).SetEquals(scopes.Select(scope => scope.OperationType))
                && (request.ApprovalTargetScopes ?? []).All(target => scopes.Contains(target.Scope));
        if (variant == LocalDescriptiveModelChange.Variant)
            return request.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                && operations.SequenceEqual([ExecutionOperationTypes.UpdateAttributes])
                && LocalDescriptiveModelChange.Matches(request.EntityType, request.UpdateIntent);
        if (variant == TechnicalAccessModelService.LocalOperationsVariant)
            return (request.EntityType, request.JobType) is (nameof(TechnicalRole), ExecutionQueueTypes.RoleModelApplication)
                or (nameof(TechnicalPermission), ExecutionQueueTypes.PermissionModelApplication)
                && operations.SequenceEqual([ExecutionOperationTypes.UpdateAttributes])
                && request.ModelDefinitionJson is not null && request.BaseRowVersion is not null
                && TechnicalAccessModelService.IsLocalOperationsIntent(request.UpdateIntent);
        if (variant == AgileEnterpriseService.LocalStructureProfileVariant)
            return request.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                && operations.SequenceEqual([ExecutionOperationTypes.UpdateAttributes])
                && AgileEnterpriseService.IsLocalStructureProfile(request.EntityType, request.UpdateIntent);
        return (request.JobType, request.EntityType) switch
        {
            (ExecutionQueueTypes.AccessModelReconciliation, nameof(Account)) =>
                variant == AccountDiscovery.MainAccountService.OperationVariant
                    && operations.SequenceEqual([ExecutionOperationTypes.UpdateMainAccount]),
            (ExecutionQueueTypes.OperationalCatalogLifecycle, nameof(BusinessApplication)) =>
                variant == BusinessApplicationManagementService.LocalProfileVariant
                    && operations.SequenceEqual([ExecutionOperationTypes.UpdateAttributes])
                    && BusinessApplicationManagementService.IsLocalProfile(request.UpdateIntent),
            (ExecutionQueueTypes.TechnicalCatalogLifecycle, nameof(Connector)) =>
                variant == ConnectorOperationConfigurationService.ModelOperationVariant
                    && operations.Count == 1 && request.OperationType == ExecutionOperationTypes.UpdateAttributes,
            (ExecutionQueueTypes.OperationalCatalogLifecycle, nameof(AccessDeviation)) =>
                variant == ManualBusinessActionService.Variant && operations.Count == 1
                    && request.OperationType is ExecutionOperationTypes.AcceptRisk or ExecutionOperationTypes.MarkFalsePositive,
            (ExecutionQueueTypes.TechnicalCatalogLifecycle, nameof(TechnicalPlatform)) =>
                variant == (deletion ? "TechnicalPlatformDeletion" : "TechnicalPlatformModel") && operations.All(IsLifecycle),
            (ExecutionQueueTypes.TechnicalCatalogLifecycle, nameof(BusinessApplicationConnector)) =>
                variant == TechnicalCatalogLifecycleService.LocalConnectorUnlinkVariant
                    && operations.SequenceEqual([ExecutionOperationTypes.Delete]),
            (ExecutionQueueTypes.OperationalCatalogLifecycle, nameof(CertificationCampaign)) =>
                operations.Count == 1 && (deletion ? variant is null
                    : variant == "CampaignDraft" && request.OperationType is "Create" or "UpdateAttributes"),
            (ExecutionQueueTypes.OperationalCatalogLifecycle, nameof(ActionGovernancePolicy)) =>
                variant == "CatalogDefinition" && operations.All(IsLifecycle),
            (ExecutionQueueTypes.OperationalCatalogLifecycle, nameof(AccessGovernancePolicy)) =>
                variant == "CatalogDefinition" && operations.Count == 1 && IsLocalAccessDefinition(request),
            (ExecutionQueueTypes.OperationalCatalogLifecycle, nameof(SysRole) or nameof(SysGroup)) =>
                variant == (deletion ? null : "SecurityDefinition") && operations.All(op =>
                    IsLifecycle(op) || op == "UpdateSystemAssignments" ||
                    (request.EntityType == nameof(SysGroup) ? op == "UpdateSystemRoles" :
                        op is "UpdateSystemGroups" or "UpdateSystemPermissions")),
            (ExecutionQueueTypes.OperationalCatalogLifecycle, nameof(SysUser)) =>
                variant == (deletion ? "CatalogDeletion" : "CatalogDefinition")
                    && operations.All(op => IsLifecycle(op) || op == "UpdateSystemAssignments"),
            (ExecutionQueueTypes.FormalOrganizationLifecycle, nameof(Company)) =>
                variant is null && operations.Count == 1 && request.OperationType == "UpdateAttributes",
            (ExecutionQueueTypes.FormalOrganizationLifecycle, nameof(Person)) =>
                variant == AccessChangeTaskApplicationService.LocalPersonProfileVariant && operations.SequenceEqual([ExecutionOperationTypes.UpdateAttributes])
                    && AccessChangeTaskApplicationService.IsLocalPersonProfile(request.UpdateIntent),
            (ExecutionQueueTypes.FormalOrganizationLifecycle, nameof(OrganizationUnit)) =>
                variant == OrganizationTreeAdministrationService.LocalProfileVariant
                    && operations.All(operation => operation is ExecutionOperationTypes.UpdateAttributes or ExecutionOperationTypes.Move)
                    && OrganizationTreeAdministrationService.IsLocalProfile(request.UpdateIntent),
            (ExecutionQueueTypes.FormalOrganizationLifecycle, nameof(BusinessProcess) or nameof(OrganizationUnitType) or nameof(CostCenter)) =>
                variant == (deletion ? "CatalogDeletion" : null) && operations.All(IsLifecycle),
            (ExecutionQueueTypes.OperationalCatalogLifecycle, nameof(MatrixGroup) or nameof(MatrixTemplate)) =>
                variant == (deletion ? "CatalogDeletion" : "CatalogDefinition")
                    && operations.All(op => op is "Create" or "UpdateAttributes" or "Delete"),
            (ExecutionQueueTypes.OperationalCatalogLifecycle, nameof(SecurityMatrix)) =>
                operations.Count == 1 && (deletion && variant is null
                    || variant == "CatalogDefinition" && request.OperationType is "Create" or "UpdateAttributes"),
            (ExecutionQueueTypes.OperationalCatalogLifecycle, nameof(SoDRule) or nameof(ReportDefinition) or nameof(ScheduledJob)) =>
                variant == (deletion ? "CatalogDeletion" : "CatalogDefinition") && operations.All(IsLifecycle),
            _ => false
        };
    }

    private static bool IsLocalAccessDefinition(PrepareEntityAccessChangeTaskRequest request)
    {
        if (request.AfterJson is null || request.BeforeJson is null) return false;
        try
        {
            using var after = JsonDocument.Parse(request.AfterJson);
            var status = after.RootElement.GetProperty("status").GetString();
            if (request.OperationType == ExecutionOperationTypes.Create) return status == "Inactive";
            if (request.OperationType != ExecutionOperationTypes.UpdateAttributes || request.UpdateIntent is null)
                return false;
            using var before = JsonDocument.Parse(request.BeforeJson);
            return before.RootElement.GetProperty("status").GetString() == status
                && (status == "Inactive" || status == "Active"
                    && ApprovalPolicyFlowValidation.OnlyApprovalChanges(request.UpdateIntent.ChangedProperties));
        }
        catch (Exception error) when (error is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }

    private static bool IsLifecycle(string operation)
        => operation is "Create" or "UpdateAttributes" or "Activate" or "Deactivate" or "Delete";
}
