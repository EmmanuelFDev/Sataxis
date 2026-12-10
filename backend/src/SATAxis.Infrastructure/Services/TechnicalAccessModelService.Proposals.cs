using SATAxis.Application.Abstractions;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;
using SATAxis.Domain.Common;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    internal const string ModelProposalVariant = "TechnicalModelProposal";

    private IResourcePermissionEvaluator? SubmissionPermissions => _db.ApplicationDefinitionExecution?.TaskId is null ? _permissions : null;

    private static bool HasCustomOperations(IReadOnlyList<TechnicalRoleOperationModel>? operations) =>
        operations?.Any(operation => TechnicalRoleOperationConfigurationSources.Normalize(operation.ConfigurationSource)
            != TechnicalRoleOperationConfigurationSources.Inherited || operation.Status != "Active"
            || operation.CommandTemplate is not null || operation.ExecutionMode is not null || operation.TargetScope is not null
            || operation.TimeoutSeconds.HasValue || operation.MaxRetries.HasValue || operation.IdempotencyMode is not null) == true;

    private static bool HasCustomOperations(IReadOnlyList<TechnicalPermissionOperationModel>? operations) =>
        operations?.Any(operation => !string.Equals(operation.ExecutionMode, TechnicalPermissionExecutionModes.InheritConnector, StringComparison.OrdinalIgnoreCase)
            || operation.Status != "Active" || operation.CommandTemplate is not null
            || operation.TimeoutSeconds.HasValue || operation.MaxRetries.HasValue || operation.IdempotencyMode is not null) == true;

    private static IEnumerable<string> TechnicalCreationActions(bool hasOperations, bool hasComposition = false)
    {
        yield return ExecutionOperationTypes.Create;
        if (hasOperations) yield return "ConfigureOperations";
        if (hasComposition) yield return ExecutionOperationTypes.ChangeTechnicalComposition;
    }

    private async Task<Guid?> PendingModelTaskIdAsync(string entityType, long entityId, CancellationToken ct)
        => await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityType == entityType && x.EntityId == entityId
                && (PendingStatuses.Contains(x.Status) || x.Status == ExecutionQueueStatuses.Failed)
                && (x.JobType == ExecutionQueueTypes.RoleModelApplication || x.JobType == ExecutionQueueTypes.PermissionModelApplication))
            .OrderByDescending(x => x.Id).Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(ct);

    private async Task ValidateProposalRegistrationAsync(string entityType, long entityId, string rowVersion,
        string? requestedRowVersion, CancellationToken ct, bool creating = false)
    {
        if (await PendingDeletionTaskIdAsync(entityType, entityId, ct) is not null)
            throw new InvalidOperationException("La ficha tiene una eliminación pendiente.");
        if (await PendingModelTaskIdAsync(entityType, entityId, ct) is not null)
            throw new InvalidOperationException("La ficha ya tiene una propuesta pendiente o fallida. Resolver esa tarea antes de registrar otro cambio.");
        if (!creating || requestedRowVersion is not null)
            UpdateVersion.RequireMatch(requestedRowVersion, Convert.FromBase64String(rowVersion));
    }

    private async Task<TechnicalRoleModelReadModel> ProposeTechnicalRoleAsync(TechnicalRoleModelReadModel before,
        SaveTechnicalRoleModelRequest request, bool creating, CancellationToken cancellationToken,
        Func<IReadOnlyList<string>, string, string, CancellationToken, Task>? preview = null)
    {
        var key = !creating && preview is null && _db.Database.CurrentTransaction is null
            ? LocalModelChangeCatalog.SubmissionKey(_tasks) : null;
        AccessChangeTaskDto? local = null;
        var localLimits = false;
        var model = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            // Releer dentro de la transacción: la fotografía aprobable debe corresponder al estado persistido.
            var current = await GetTechnicalRoleByInternalIdAsync(before.InternalId, ct)
                ?? throw new InvalidOperationException("No se encontró el Rol Técnico de la propuesta.");
            await ValidateProposalRegistrationAsync("TechnicalRole", current.InternalId, current.RowVersion,
                request.RowVersion, ct, creating);
            if (creating && current.Status != "Pending")
                throw new InvalidOperationException("El Rol Técnico ya no conserva un borrador de alta pendiente.");
            TechnicalRoleModelReadModel proposed;
            if (PreservesLegacyRoleDestination(current, request))
            {
                proposed = current with
                {
                    Name = Required(request.Name, "Nombre", 180),
                    Description = Clean(request.Description),
                    Criticality = Clean(request.Criticality, "Medium")
                };
            }
            else
            {
                var scope = await ResolveRoleScopeAsync(request, ct);
                var mode = TechnicalRoleMaterializationModes.Normalize(request.MaterializationMode);
                var relations = ResolveRoleRelations(request);
                var children = relations.Select(x => x.InternalContributingTechnicalRoleId).ToArray();
                var permissions = NormalizeIds(request.InternalTechnicalPermissionIds, 1000, "permisos técnicos");
                if (children.Contains(current.InternalId))
                    throw new InvalidOperationException("Un Rol Técnico no puede relacionarse consigo mismo.");
                await ValidateRoleTargetsAsync(permissions, children, scope, ct);
                await ValidateNoRoleCycleAsync(current.InternalId, children, ct);
                var proposedScopes = await ValidateRoleCompositionAsync(current.InternalId, request, ct);
                var proposedDestinations = await new TechnicalAccessCatalogService(_db).ReadScopeDestinationsAsync(proposedScopes, ct);
                var connector = scope is null ? null : await _db.Connectors.IgnoreQueryFilters().FirstAsync(x => x.Id == scope.ConnectorId && !x.IsDeleted, ct);
                ValidateRoleOperations(request.Operations ?? [], connector?.TechnicalConnection.Type ?? string.Empty, mode);
                if (connector is not null) ConnectorAccessMechanisms.Resolve(connector, request.AccessMechanismId, request.Action);
                if (mode == TechnicalRoleMaterializationModes.LogicalContainer && request.AccessMechanismId.HasValue)
                    throw new InvalidOperationException("Un Rol lógico no utiliza un mecanismo físico.");
                if (scope is not null)
                    await ValidatePreviewRoleResourceAsync(request, scope, connector!.TechnicalConnection.Type, mode,
                        Required(request.Code, "Código", 64), Required(request.Name, "Nombre", 180), ct);
                if (await _db.TechnicalRoles.IgnoreQueryFilters().AnyAsync(x => x.Id != current.InternalId
                    && x.BusinessApplicationId == request.InternalBusinessApplicationId && x.ConnectorId == request.InternalConnectorId && x.Code == request.Code.Trim(), ct))
                    throw new InvalidOperationException("Ya existe un Rol Técnico con el mismo código.");
                if (!creating && (current.BusinessApplicationId != request.BusinessApplicationId || current.ConnectorId != request.ConnectorId
                    || current.MaterializationMode != mode || current.Action != request.Action || current.AccessRight != request.AccessRight
                    || current.TechnicalAccessResourceId != request.TechnicalAccessResourceId
                    || current.AccessMechanismId != request.AccessMechanismId)
                    && await HasRoleDestinationDependenciesAsync(current.InternalId, ct)
                    && !await CanCorrectRoleResourceAsync(current, request, ct))
                    throw new InvalidOperationException("El Rol Técnico conserva asignaciones o dependencias. No se puede cambiar su destino físico; retirar esas dependencias mediante su ciclo gobernado.");
                await ValidateUnchangedResourceIdentityAsync(request.ResolvedResource, ct);
                if (creating) request = request with { RowVersion = current.RowVersion };
                var resource = request.ResolvedResource ?? (request.InternalTechnicalAccessResourceId.HasValue
                    ? ToResourceModel(await ResolveSelectedTechnicalAccessResourceAsync(request.InternalTechnicalAccessResourceId, scope!, ct), false) : null);
                proposed = current with
                {
                    Destinations = proposedDestinations.Values.OrderBy(value => value.ApplicationName, StringComparer.Ordinal)
                        .ThenBy(value => value.ConnectorName, StringComparer.Ordinal).ThenBy(value => value.ConnectorId).ToArray(),
                    Code = request.Code.Trim(), Name = request.Name.Trim(), Description = Clean(request.Description),
                    Action = request.Action, AccessRight = request.AccessRight,
                    AccessMechanismId = request.AccessMechanismId,
                    Criticality = Clean(request.Criticality, "Medium"), Status = Clean(request.Status, "Active"),
                    BusinessApplicationId = request.BusinessApplicationId, ConnectorId = request.ConnectorId,
                    InternalBusinessApplicationId = scope?.BusinessApplicationId, InternalConnectorId = scope?.ConnectorId,
                    InternalTechnicalPlatformId = scope?.TechnicalPlatformId,
                    TechnicalPlatformId = scope is null ? null : await _db.TechnicalPlatforms.IgnoreQueryFilters()
                        .Where(platform => platform.Id == scope.TechnicalPlatformId)
                        .Select(platform => (Guid?)platform.PublicId).SingleAsync(ct),
                    MaterializationMode = mode, DefaultTargetScope = mode == TechnicalRoleMaterializationModes.LogicalContainer
                        ? TechnicalRoleOperationTargetScopes.ContentsOnly : TechnicalRoleOperationTargetScopes.Normalize(request.DefaultTargetScope),
                    TechnicalAccessResourceId = resource?.Id, InternalTechnicalAccessResourceId = resource?.InternalId, Resource = resource,
                    TechnicalPermissions = await _catalog.GetTechnicalPermissionsByInternalIdsAsync(permissions, ct),
                    IncludedRoles = await _catalog.GetTechnicalRolesByInternalIdsAsync(children, ct), RoleRelations = relations,
                    Operations = request.Operations ?? []
                };
            }
            var intent = TechnicalModelUpdateContract.Describe(current, proposed, request.RequestedProperties);
            if (!creating && intent.ChangedProperties.Count == 0) return current;
            IReadOnlyList<string> changeOperations = creating ? [ExecutionOperationTypes.Create]
                : ModelChangeOperations.ForUpdate(intent, proposed.Status, "technicalPermissionIds", "roleRelations");
            var permissionActions = creating
                ? TechnicalCreationActions(HasCustomOperations(request.Operations), proposed.TechnicalPermissions.Count > 0 || proposed.RoleRelations is { Count: > 0 })
                : intent.ChangedProperties.Contains("operations", StringComparer.Ordinal) ? changeOperations.Append("ConfigureOperations") : changeOperations;
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(SubmissionPermissions, nameof(TechnicalRole), permissionActions, ct);
            var beforeJson = creating ? "{}" : AccessChangeSnapshotJson.Serialize(current);
            var afterJson = AccessChangeSnapshotJson.Serialize(proposed);
            if (preview is not null)
            {
                await preview(changeOperations, beforeJson, afterJson, ct);
                return current;
            }
            if (key is Guid limitsKey && IsLocalOperationsIntent(intent) && current.InternalConnectorId is long connectorId
                && current.InternalBusinessApplicationId is long applicationId && current.InternalTechnicalAccessResourceId is long resourceId)
            {
                var entity = await _db.TechnicalRoles.SingleAsync(x => x.Id == current.InternalId, ct);
                local = await PrepareLocalLimitsAsync(entity, connectorId, applicationId, resourceId,
                    RoleOperationDefinitions(current.Operations ?? []), RoleOperationDefinitions(proposed.Operations ?? []),
                    intent, request.Reason, limitsKey, ct);
                if (local is not null) { localLimits = true; return current; }
            }
            if (key is Guid submissionKey && LocalDescriptiveModelChange.Matches(nameof(TechnicalRole), intent)
                && (!intent.ChangedProperties.Contains("name")
                    || !await TechnicalTemplateDependency.UsesAsync(_db, current.InternalConnectorId, "roleName", ct)))
            {
                var entity = await _db.TechnicalRoles.SingleAsync(x => x.Id == current.InternalId, ct);
                local = await LocalDescriptiveModelChange.PrepareAsync(_db, _tasks, _audit, entity,
                    proposed.Name, proposed.Description, intent, request.Reason, submissionKey, ct, criticality: proposed.Criticality);
                return current;
            }
            var people = await _population.GetForTechnicalRoleByInternalIdAsync(current.InternalId, ct);
            var result = await _tasks.PrepareEntityAsync(new("TechnicalRole", current.InternalId,
                ExecutionQueueTypes.RoleModelApplication, changeOperations[0],
                $"Aplicar propuesta del Rol Técnico '{proposed.Name}'", request.Reason,
                beforeJson, afterJson,
                people?.PersonIds ?? [], OperationVariant: ModelProposalVariant, ModelDefinitionJson: JsonSerializer.Serialize(TechnicalRoleDefinition.From(request)),
                UpdateIntent: creating ? null : intent, BaseRowVersion: creating ? null : request.RowVersion,
                ModelDependencyTaskIds: _applicationDraftDependencies,
                OperationTypes: changeOperations, RequiredResourcePermissionKeys: requiredPermissions), ct);
            if (result.Status is not (UseCaseHttpStatus.Created or UseCaseHttpStatus.Ok))
                throw new InvalidOperationException("No se pudo registrar la propuesta del Rol Técnico; el cambio fue revertido.");
            if (creating) await CaptureCreationAsync<TechnicalRole>(result, current.InternalId, ct);
            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                changeOperations.Select(operation => new ModelChangePolicyScope(nameof(TechnicalRole), operation)).ToArray(), false, ct);
            await _audit.WriteCapturedOperationReasonAsync("ProposeTechnicalRoleModel", nameof(TechnicalRole), current.Id, current,
                new { Model = proposed, UpdateIntent = creating ? null : intent, BaseRowVersion = creating ? null : request.RowVersion },
                justification: request.Reason?.Trim() ?? string.Empty,
                required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: ct, message: "Propuesta registrada; el modelo efectivo se conserva hasta su aplicación gobernada.");
            return await GetTechnicalRoleByInternalIdAsync(current.InternalId, ct) ?? throw new InvalidOperationException("No se pudo recuperar la ficha.");
        }, cancellationToken, IsolationLevel.Serializable);
        if (local is null) return model;
        if (local.ApplicationStatus == ModelChangeRequestStatuses.Accepted)
            local = localLimits ? await GovernedCatalogCommand.ApplyAcceptedAsync(_db, _tasks, local, ApplyLocalLimitsAsync, cancellationToken)
                : await LocalDescriptiveModelChange.CompleteAsync(_db, _tasks, _audit, local, cancellationToken);
        model = await GetTechnicalRoleByInternalIdAsync(before.InternalId, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo recuperar la ficha.");
        return model with { GovernedTask = local };
    }

    private async Task<TechnicalPermissionModelReadModel> ProposeTechnicalPermissionAsync(TechnicalPermissionModelReadModel before,
        SaveTechnicalPermissionModelRequest request, bool creating, CancellationToken cancellationToken,
        Func<IReadOnlyList<string>, string, string, CancellationToken, Task>? preview = null)
    {
        var key = !creating && preview is null && _db.Database.CurrentTransaction is null
            ? LocalModelChangeCatalog.SubmissionKey(_tasks) : null;
        AccessChangeTaskDto? local = null;
        var localLimits = false;
        var model = await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var current = await GetTechnicalPermissionByInternalIdAsync(before.InternalId, ct)
                ?? throw new InvalidOperationException("No se encontró el Permiso Técnico de la propuesta.");
            await ValidateProposalRegistrationAsync("TechnicalPermission", current.InternalId, current.RowVersion,
                request.RowVersion, ct, creating);
            if (creating && current.Status != "Pending")
                throw new InvalidOperationException("El Permiso Técnico ya no conserva un borrador de alta pendiente.");
            var scope = await ResolveTechnicalAccessScopeAsync(request.InternalBusinessApplicationId, request.InternalConnectorId, ct);
            var connector = await _db.Connectors.IgnoreQueryFilters().FirstAsync(x => x.Id == scope.ConnectorId && !x.IsDeleted, ct);
            var action = ConnectorOperationConfigurationService.NormalizePermissionAction(connector.TechnicalConnection.Type, request.Action);
            ConnectorAccessMechanisms.Resolve(connector, request.AccessMechanismId, action);
            var operations = ResolveOperationRequests(request);
            ValidateOperations(operations, connector.TechnicalConnection.Type);
            await ValidateResourceDefinitionAsync(request.ResolvedResource, request.InternalTechnicalAccessResourceId, scope,
                connector.TechnicalConnection.Type, Required(request.Code, "Código", 64), Required(request.Name, "Nombre", 180), ct);
            if (await _db.TechnicalPermissions.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted && x.Id != current.InternalId
                && x.BusinessApplicationId == scope.BusinessApplicationId && x.ConnectorId == scope.ConnectorId && x.Code == request.Code.Trim(), ct))
                throw new InvalidOperationException("Ya existe un Permiso Técnico con el mismo código.");
            if (!creating && (current.BusinessApplicationId != request.BusinessApplicationId || current.ConnectorId != request.ConnectorId
                || current.TechnicalAccessResourceId != request.TechnicalAccessResourceId || current.Action != action
                || current.AccessRight != request.AccessRight || current.AccessMechanismId != request.AccessMechanismId)
                && await HasPermissionDestinationDependenciesAsync(current.InternalId, ct)
                && !await CanCorrectPermissionResourceAsync(current, request, ct))
                throw new InvalidOperationException("El Permiso Técnico conserva asignaciones o dependencias. No se puede cambiar su destino físico; retirar esas dependencias mediante su ciclo gobernado.");
            await ValidateUnchangedResourceIdentityAsync(request.ResolvedResource, ct);
            if (creating) request = request with { RowVersion = current.RowVersion };
            var resource = request.ResolvedResource ?? ToResourceModel(await ResolveSelectedTechnicalAccessResourceAsync(request.InternalTechnicalAccessResourceId, scope, ct), false);
            var proposed = current with
            {
                Code = request.Code.Trim(), Name = request.Name.Trim(), Description = Clean(request.Description),
                Criticality = Clean(request.Criticality, "Medium"), Status = Clean(request.Status, "Active"), Action = action,
                AccessRight = NormalizeAccessRight(action, request.AccessRight),
                AccessMechanismId = request.AccessMechanismId,
                BusinessApplicationId = request.BusinessApplicationId, ConnectorId = request.ConnectorId,
                InternalBusinessApplicationId = scope.BusinessApplicationId, InternalConnectorId = scope.ConnectorId,
                TechnicalAccessResourceId = resource.Id ?? Guid.Empty, InternalTechnicalAccessResourceId = resource.InternalId ?? 0,
                Resource = resource, Operations = operations
            };
            var intent = TechnicalModelUpdateContract.Describe(current, proposed, request.RequestedProperties);
            if (!creating && intent.ChangedProperties.Count == 0) return current;
            IReadOnlyList<string> changeOperations = creating ? [ExecutionOperationTypes.Create] : ModelChangeOperations.ForUpdate(intent, proposed.Status);
            var permissionActions = creating ? TechnicalCreationActions(HasCustomOperations(request.Operations))
                : intent.ChangedProperties.Contains("operations", StringComparer.Ordinal) ? changeOperations.Append("ConfigureOperations") : changeOperations;
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(SubmissionPermissions, nameof(TechnicalPermission), permissionActions, ct);
            var beforeJson = creating ? "{}" : AccessChangeSnapshotJson.Serialize(current);
            var afterJson = AccessChangeSnapshotJson.Serialize(proposed);
            if (preview is not null)
            {
                await preview(changeOperations, beforeJson, afterJson, ct);
                return current;
            }
            if (key is Guid limitsKey && IsLocalOperationsIntent(intent))
            {
                var entity = await _db.TechnicalPermissions.SingleAsync(x => x.Id == current.InternalId, ct);
                local = await PrepareLocalLimitsAsync(entity, current.InternalConnectorId, current.InternalBusinessApplicationId,
                    current.InternalTechnicalAccessResourceId, PermissionOperationDefinitions(current.Operations),
                    PermissionOperationDefinitions(proposed.Operations), intent, request.Reason, limitsKey, ct);
                if (local is not null) { localLimits = true; return current; }
            }
            if (key is Guid submissionKey && LocalDescriptiveModelChange.Matches(nameof(TechnicalPermission), intent)
                && (!intent.ChangedProperties.Contains("name")
                    || !await TechnicalTemplateDependency.UsesAsync(_db, current.InternalConnectorId, "permissionName", ct)))
            {
                var entity = await _db.TechnicalPermissions.SingleAsync(x => x.Id == current.InternalId, ct);
                local = await LocalDescriptiveModelChange.PrepareAsync(_db, _tasks, _audit, entity,
                    proposed.Name, proposed.Description, intent, request.Reason, submissionKey, ct, criticality: proposed.Criticality);
                return current;
            }
            var people = await _population.GetForTechnicalPermissionByInternalIdAsync(current.InternalId, ct);
            var result = await _tasks.PrepareEntityAsync(new("TechnicalPermission", current.InternalId,
                ExecutionQueueTypes.PermissionModelApplication, changeOperations[0],
                $"Aplicar propuesta del Permiso Técnico '{proposed.Name}'", request.Reason,
                beforeJson, afterJson, people?.PersonIds ?? [],
                Resources: [new($"technical-resource:{current.InternalConnectorId:D20}:{current.InternalTechnicalAccessResourceId:D20}", $"el Recurso Técnico '{current.Resource.ExternalReference}'")],
                OperationVariant: ModelProposalVariant, ModelDefinitionJson: JsonSerializer.Serialize(TechnicalPermissionDefinition.From(request)),
                UpdateIntent: creating ? null : intent, BaseRowVersion: creating ? null : request.RowVersion,
                OperationTypes: changeOperations, RequiredResourcePermissionKeys: requiredPermissions), ct);
            if (result.Status is not (UseCaseHttpStatus.Created or UseCaseHttpStatus.Ok))
                throw new InvalidOperationException("No se pudo registrar la propuesta del Permiso Técnico; el cambio fue revertido.");
            if (creating) await CaptureCreationAsync<TechnicalPermission>(result, current.InternalId, ct);
            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                changeOperations.Select(operation => new ModelChangePolicyScope(nameof(TechnicalPermission), operation)).ToArray(), false, ct);
            await _audit.WriteCapturedOperationReasonAsync("ProposeTechnicalPermissionModel", nameof(TechnicalPermission), current.Id, current,
                new { Model = proposed, UpdateIntent = creating ? null : intent, BaseRowVersion = creating ? null : request.RowVersion },
                justification: request.Reason?.Trim() ?? string.Empty,
                required: reasonRequirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: ct, message: "Propuesta registrada; el modelo efectivo se conserva hasta su aplicación gobernada.");
            return await GetTechnicalPermissionByInternalIdAsync(current.InternalId, ct) ?? throw new InvalidOperationException("No se pudo recuperar la ficha.");
        }, cancellationToken, IsolationLevel.Serializable);
        if (local is null) return model;
        if (local.ApplicationStatus == ModelChangeRequestStatuses.Accepted)
            local = localLimits ? await GovernedCatalogCommand.ApplyAcceptedAsync(_db, _tasks, local, ApplyLocalLimitsAsync, cancellationToken)
                : await LocalDescriptiveModelChange.CompleteAsync(_db, _tasks, _audit, local, cancellationToken);
        model = await GetTechnicalPermissionByInternalIdAsync(before.InternalId, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo recuperar la ficha.");
        return model with { GovernedTask = local };
    }

    private async Task<bool> HasRoleDestinationDependenciesAsync(long id, CancellationToken ct)
        => await _db.AccountTechnicalRoleAssignments.IgnoreQueryFilters().AnyAsync(x => x.TechnicalRoleId == id, ct)
            || await _db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(x => x.TechnicalRoleId == id, ct)
            || await _db.CertificationItems.IgnoreQueryFilters().AnyAsync(x => x.TechnicalRoleId == id, ct)
            || await _db.AccessDeviations.IgnoreQueryFilters().AnyAsync(x => x.TechnicalRoleId == id, ct)
            || await _db.PlatformAccessChangeEvidence.IgnoreQueryFilters().AnyAsync(x => x.TechnicalRoleId == id, ct)
            || await _db.LaborRoleTechnicalRoleRequirements.IgnoreQueryFilters().AnyAsync(x => x.TechnicalRoleId == id, ct)
            || await _db.TechnicalRoleCompositions.IgnoreQueryFilters().AnyAsync(x => x.ContributingTechnicalRoleId == id, ct)
            || (await _population.GetForTechnicalRoleByInternalIdAsync(id, ct))?.PersonIds.Count > 0;

    private async Task<bool> HasPermissionDestinationDependenciesAsync(long id, CancellationToken ct)
        => await _db.AccountTechnicalPermissionAssignments.IgnoreQueryFilters().AnyAsync(x => x.TechnicalPermissionId == id, ct)
            || await _db.AccessRemediationTasks.IgnoreQueryFilters().AnyAsync(x => x.TechnicalPermissionId == id, ct)
            || await _db.CertificationItems.IgnoreQueryFilters().AnyAsync(x => x.TechnicalPermissionId == id, ct)
            || await _db.AccessDeviations.IgnoreQueryFilters().AnyAsync(x => x.TechnicalPermissionId == id, ct)
            || await _db.PlatformAccessChangeEvidence.IgnoreQueryFilters().AnyAsync(x => x.TechnicalPermissionId == id, ct)
            || await _db.TechnicalRolePermissions.IgnoreQueryFilters().AnyAsync(x => x.TechnicalPermissionId == id, ct)
            || await _db.LaborRoleTechnicalPermissionRequirements.IgnoreQueryFilters().AnyAsync(x => x.TechnicalPermissionId == id, ct)
            || (await _population.GetForTechnicalPermissionByInternalIdAsync(id, ct))?.PersonIds.Count > 0;

    private async Task ValidateUnchangedResourceIdentityAsync(TechnicalAccessResourceDefinitionModel? definition, CancellationToken ct)
    {
        if (definition?.InternalId is not > 0) return;
        var existing = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .SingleAsync(x => x.Id == definition.InternalId && !x.IsDeleted, ct);
        if (!string.Equals(Clean(existing.ExternalReference), Clean(definition.ExternalReference), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Clean(existing.ExternalReferenceType), Clean(definition.ExternalReferenceType), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Clean(existing.ExternalScope), Clean(definition.ExternalScope), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(Clean(existing.ResourcePath), Clean(definition.ResourcePath), StringComparison.OrdinalIgnoreCase)
            || !string.Equals(existing.ResourceType, definition.ResourceType, StringComparison.OrdinalIgnoreCase)
            || !string.IsNullOrWhiteSpace(definition.Code) && existing.Code != definition.Code.Trim())
            throw new InvalidOperationException("La definición de un Recurso Técnico existente no puede cambiar desde esta ficha. Crear otro recurso y resolver las dependencias del destino anterior.");
    }

    public async Task<IReadOnlyList<long>> PrepareActivationPopulationCheckpointByInternalTaskIdAsync(
        long executionQueueItemId,
        CancellationToken cancellationToken = default)
    {
        return await SataxisEfTransaction.ExecuteAsync<IReadOnlyList<long>>(_db, async ct =>
        {
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .SingleAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (task.Status != ExecutionQueueStatuses.Running
                || !ContainsTechnicalActivation(task, payload.RootElement)
                || task.EntityId is not > 0
                || task.EntityType == nameof(TechnicalRole) && task.JobType != ExecutionQueueTypes.RoleModelApplication
                || task.EntityType == nameof(TechnicalPermission) && task.JobType != ExecutionQueueTypes.PermissionModelApplication
                || task.EntityType is not (nameof(TechnicalRole) or nameof(TechnicalPermission)))
                throw new InvalidOperationException(
                    "Sólo una activación técnica en ejecución puede preparar su población SoD.");

            var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(x =>
                x.ExecutionQueueItemId == task.Id && x.EntityType == task.EntityType
                && x.EntityId == task.EntityId && !x.IsDeleted && x.RevertedAt == null, ct);
            var accessCheckpoint = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson);
            if (accessCheckpoint is not null)
            {
                if (accessCheckpoint.EntityType != task.EntityType || accessCheckpoint.EntityId != task.EntityId)
                    throw new InvalidOperationException(
                        "El alcance persistido no corresponde a la propuesta técnica de activación.");
                return accessCheckpoint.PersonScopes.Keys.Order().ToArray();
            }

            var existing = PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson);
            if (existing is not null)
            {
                if (existing.EntityType != task.EntityType || existing.EntityId != task.EntityId)
                    throw new InvalidOperationException(
                        "La población SoD persistida corresponde a otra activación técnica.");
                return existing.PersonIds.Order().ToArray();
            }

            if (!payload.RootElement.TryGetProperty("operationVariant", out var variant)
                || variant.GetString() != ModelProposalVariant)
                throw new InvalidOperationException(
                    "La tarea no contiene una propuesta técnica reconocida.");
            if (snapshot.AppliedAt.HasValue)
                throw new InvalidOperationException(
                    "La propuesta técnica aplicada no conserva el alcance completo de su activación.");

            var affectedPeople = await ResolveProposalPopulationAsync(task, snapshot, payload.RootElement, ct);
            var personIds = affectedPeople.Where(id => id > 0).Distinct().Order().ToArray();
            snapshot.ApplicationCheckpointJson = new PolicyActivationPopulationCheckpoint(
                task.EntityType, task.EntityId.Value, personIds).Write(snapshot.ApplicationCheckpointJson);
            await _db.SaveChangesAsync(ct);
            return personIds;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<IReadOnlyList<long>> ApplyProposedModelByInternalTaskIdAsync(long executionQueueItemId, CancellationToken cancellationToken = default)
    {
        return await SataxisEfTransaction.ExecuteAsync<IReadOnlyList<long>>(_db, async ct =>
        {
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .SingleAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct);
            if (task.Status != ExecutionQueueStatuses.Running || task.EntityId is not > 0)
                throw new InvalidOperationException("Sólo una tarea en ejecución puede aplicar la propuesta técnica.");
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (!payload.RootElement.TryGetProperty("operationVariant", out var variant) || variant.GetString() != ModelProposalVariant)
                throw new InvalidOperationException("La tarea no contiene una propuesta técnica reconocida.");
            var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == task.Id
                && x.EntityType == task.EntityType && x.EntityId == task.EntityId && !x.IsDeleted && x.RevertedAt == null, ct);
            var activationPopulation = PolicyActivationPopulationCheckpoint.Read(snapshot.ApplicationCheckpointJson);
            if (activationPopulation is not null
                && (activationPopulation.EntityType != task.EntityType || activationPopulation.EntityId != task.EntityId))
                throw new InvalidOperationException(
                    "La población SoD persistida no corresponde a la propuesta técnica.");
            var definitionJson = payload.RootElement.GetProperty("modelDefinitionJson").GetString()
                ?? throw new InvalidOperationException("Falta la definición técnica aprobada.");
            SaveTechnicalRoleModelRequest? roleRequest = null;
            SaveTechnicalPermissionModelRequest? permissionRequest = null;
            UpdateIntent? updateIntent;
            if (task.EntityType == nameof(TechnicalRole) && task.JobType == ExecutionQueueTypes.RoleModelApplication)
            {
                roleRequest = GovernedModelDefinitionJson.Read<TechnicalRoleDefinition>(definitionJson, "La propuesta del Rol Técnico no es válida.").ToRequest(Convert.ToBase64String(GovernedModelUpdateIntent.ReadVersionForApplication(task, snapshot)));
                updateIntent = ValidateProposalIntent<PutTechnicalRoleRequest>(task, snapshot, payload.RootElement, roleRequest.RowVersion, true);
                roleRequest = await ResolveRoleRequestAsync(roleRequest, ct,
                    await GetTechnicalRoleByInternalIdAsync(task.EntityId.Value, ct));
                ValidateRoleDefinition(snapshot, roleRequest);
            }
            else if (task.EntityType == nameof(TechnicalPermission) && task.JobType == ExecutionQueueTypes.PermissionModelApplication)
            {
                permissionRequest = GovernedModelDefinitionJson.Read<TechnicalPermissionDefinition>(definitionJson, "La propuesta del Permiso Técnico no es válida.").ToRequest(Convert.ToBase64String(GovernedModelUpdateIntent.ReadVersionForApplication(task, snapshot)));
                updateIntent = ValidateProposalIntent<PutTechnicalPermissionRequest>(task, snapshot, payload.RootElement, permissionRequest.RowVersion, false);
                permissionRequest = await ResolvePermissionRequestAsync(permissionRequest, ct);
                ValidatePermissionDefinition(snapshot, permissionRequest);
            }
            else throw new InvalidOperationException("La tarea no corresponde al modelo técnico de la propuesta.");
            ModelChangeOperations.RequireCoverage(payload.RootElement,
                roleRequest is not null
                    ? ModelChangeOperations.ForUpdate(updateIntent, roleRequest.Status ?? "Active", "technicalPermissionIds", "roleRelations")
                    : ModelChangeOperations.ForUpdate(updateIntent, permissionRequest!.Status ?? "Active"), task.OperationType);
            if (ContainsTechnicalActivation(task, payload.RootElement)
                && activationPopulation is null
                && PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson) is null)
                throw new InvalidOperationException(
                    "La activación técnica no conserva la población validada por SoD.");
            if (snapshot.AppliedAt.HasValue)
            {
                var checkpoint = PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson)
                    ?? throw new InvalidOperationException("El modelo aplicado no conserva sus destinos afectados; el reintento no puede ampliar el alcance.");
                if (checkpoint.EntityType != task.EntityType || checkpoint.EntityId != task.EntityId)
                    throw new InvalidOperationException("El alcance persistido no corresponde a la propuesta técnica aplicada.");
                return checkpoint.PersonScopes.Keys.Order().ToArray();
            }
            await ModelChangeApprovalGate.RequireAsync(_db, task.Id, ct);
            var affectedPeople = activationPopulation is null
                ? await ResolveProposalPopulationAsync(task, snapshot, payload.RootElement, ct)
                : activationPopulation.PersonIds.ToHashSet();
            PolicyAccessReconciliationScope? targetChange = null;
            Guid publicId;
            var noticeDestinations = new List<(Guid ApplicationId, Guid ConnectorId)>();
            if (roleRequest is not null)
            {
                var current = await GetTechnicalRoleByInternalIdAsync(task.EntityId.Value, ct)
                    ?? throw new InvalidOperationException("El Rol Técnico de la propuesta ya no está disponible.");
                publicId = current.Id;
                if (task.OperationType == ExecutionOperationTypes.Create)
                    await RequireCreationAsync(task, snapshot, current.RowVersion, current.Status, ct);
                ValidateUnchangedModel(snapshot, AccessChangeSnapshotJson.Serialize(current));
                var request = roleRequest;
                if (task.OperationType != ExecutionOperationTypes.Create)
                    UpdateVersion.RequireMatch(request.RowVersion, Convert.FromBase64String(current.RowVersion));
                await ValidateUnchangedResourceIdentityAsync(request.ResolvedResource, ct);
                var materializer = new PolicyAccessReconciliationScopeMaterializer(_db);
                var wasActive = await _db.TechnicalRoles.IgnoreQueryFilters()
                    .AnyAsync(x => x.Id == task.EntityId && !x.IsDeleted && x.Status == "Active", ct);
                var beforeTargets = wasActive
                    ? await materializer.MaterializeAsync(new([task.EntityId.Value], [], []), ct)
                    : PolicyAccessReconciliationScope.Empty;
                var appliedReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
                    ?? throw new InvalidOperationException("La tarea de Rol Técnico no conserva la procedencia de Motivo.");
                var effective = await SaveTechnicalRoleByInternalIdAsync(task.EntityId.Value, request, ct,
                    applyProposal: true, operationReason: appliedReason);
                noticeDestinations.AddRange(TechnicalCatalogNotice.RoleDestinations(current, effective));
                var isActive = await _db.TechnicalRoles.IgnoreQueryFilters()
                    .AnyAsync(x => x.Id == task.EntityId && !x.IsDeleted && x.Status == "Active", ct);
                var afterTargets = isActive
                    ? await materializer.MaterializeAsync(new([task.EntityId.Value], [], []), ct)
                    : PolicyAccessReconciliationScope.Empty;
                targetChange = new([], beforeTargets.TechnicalRoleIds.Except(afterTargets.TechnicalRoleIds)
                        .Union(afterTargets.TechnicalRoleIds.Except(beforeTargets.TechnicalRoleIds)).ToArray(),
                    beforeTargets.TechnicalPermissionIds.Except(afterTargets.TechnicalPermissionIds)
                        .Union(afterTargets.TechnicalPermissionIds.Except(beforeTargets.TechnicalPermissionIds)).ToArray(),
                    RemovedTechnicalRoleIds: beforeTargets.TechnicalRoleIds.Except(afterTargets.TechnicalRoleIds).ToArray(),
                    RemovedTechnicalPermissionIds: beforeTargets.TechnicalPermissionIds.Except(afterTargets.TechnicalPermissionIds).ToArray(),
                    GrantTechnicalRoleIds: afterTargets.TechnicalRoleIds.Except(beforeTargets.TechnicalRoleIds).ToArray(),
                    GrantTechnicalPermissionIds: afterTargets.TechnicalPermissionIds.Except(beforeTargets.TechnicalPermissionIds).ToArray());
                snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(AccessChangeSnapshotJson.Serialize(effective));
            }
            else
            {
                var current = await GetTechnicalPermissionByInternalIdAsync(task.EntityId.Value, ct)
                    ?? throw new InvalidOperationException("El Permiso Técnico de la propuesta ya no está disponible.");
                publicId = current.Id;
                if (task.OperationType == ExecutionOperationTypes.Create)
                    await RequireCreationAsync(task, snapshot, current.RowVersion, current.Status, ct);
                ValidateUnchangedModel(snapshot, AccessChangeSnapshotJson.Serialize(current));
                var request = permissionRequest!;
                if (task.OperationType != ExecutionOperationTypes.Create)
                    UpdateVersion.RequireMatch(request.RowVersion, Convert.FromBase64String(current.RowVersion));
                await ValidateUnchangedResourceIdentityAsync(request.ResolvedResource, ct);
                var appliedReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
                    ?? throw new InvalidOperationException("La tarea de Permiso Técnico no conserva la procedencia de Motivo.");
                var effective = await SaveTechnicalPermissionByInternalIdAsync(task.EntityId.Value, request, ct,
                    applyProposal: true, operationReason: appliedReason);
                noticeDestinations.Add((current.BusinessApplicationId, current.ConnectorId));
                noticeDestinations.Add((effective.BusinessApplicationId, effective.ConnectorId));
                var wasActive = current.Status == "Active";
                var isActive = effective.Status == "Active";
                targetChange = wasActive != isActive
                    ? new([], [], [task.EntityId.Value],
                        RemovedTechnicalPermissionIds: wasActive ? [task.EntityId.Value] : [],
                        GrantTechnicalRoleIds: [],
                        GrantTechnicalPermissionIds: isActive ? [task.EntityId.Value] : [])
                    : PolicyAccessReconciliationScope.Empty with { GrantTechnicalRoleIds = [], GrantTechnicalPermissionIds = [] };
                snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(AccessChangeSnapshotJson.Serialize(effective));
            }
            // Marca durable en la misma transacción que el modelo; no modifica el payload aprobado.
            snapshot.AppliedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            if (activationPopulation is null)
                affectedPeople.UnionWith(await ResolveProposalPopulationAsync(task, snapshot, payload.RootElement, ct));
            if (targetChange is not null && !HasPhysicalTargetChanges(targetChange))
                affectedPeople.Clear();
            if (targetChange is not null)
            {
                if (PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson) is not null)
                    throw new InvalidOperationException("La propuesta técnica ya conserva un alcance; no debe reemplazarse al aplicarla.");
                var hasGrants = targetChange.GrantTechnicalRoleIds?.Count > 0 || targetChange.GrantTechnicalPermissionIds?.Count > 0;
                var scope = targetChange with { ReconcileAccountSelection = hasGrants };
                snapshot.ApplicationCheckpointJson = new PolicyAccessReconciliationCheckpoint(task.EntityType, task.EntityId.Value,
                    affectedPeople.ToDictionary(id => id, _ => scope)).Write(snapshot.ApplicationCheckpointJson);
                if (hasGrants)
                    snapshot.ApplicationCheckpointJson = await TemporalAccessDestinationBinding.CaptureResultAsync(_db,
                        snapshot.ApplicationCheckpointJson, ct);
                await _db.SaveChangesAsync(ct);
            }
            var oldValues = JsonSerializer.Deserialize<JsonElement>(snapshot.BeforeJson);
            var newValues = new { ExecutionQueueItemId = task.Id,
                BaseRowVersion = task.OperationType != ExecutionOperationTypes.Create ? roleRequest?.RowVersion ?? permissionRequest!.RowVersion : null,
                Profile = JsonSerializer.Deserialize<JsonElement>(snapshot.AfterJson), Intent = updateIntent };
            var auditReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La propuesta técnica no conserva la procedencia de Motivo.");
            await _audit.WriteOperationReasonAsync("ApplyTechnicalModelProposal", task.EntityType, publicId,
                oldValues, newValues, auditReason.Reason, auditReason.Context, ct,
                message: "El Worker aplicó la propuesta técnica conservando su versión base y su intención de edición.");
            PublicEntity noticeEntity = roleRequest is not null
                ? await _db.TechnicalRoles.SingleAsync(row => row.Id == task.EntityId, ct)
                : await _db.TechnicalPermissions.SingleAsync(row => row.Id == task.EntityId, ct);
            IReadOnlyList<string> noticeOperations = task.OperationType == ExecutionOperationTypes.Create ? [ExecutionOperationTypes.Create]
                : ModelChangeOperations.ForUpdate(updateIntent, roleRequest?.Status ?? permissionRequest!.Status ?? "Active",
                    "technicalPermissionIds", "roleRelations");
            await FormalCatalogNotice.CaptureAsync(_db, noticeEntity, noticeOperations, affectedPeople.ToArray(), ct, task.Id,
                contextualRecipients: await TechnicalCatalogNotice.RecipientsAsync(_db, noticeDestinations, ct));
            return affectedPeople.OrderBy(x => x).ToArray();
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task CaptureCreationAsync<TEntity>(UseCaseResponse result, long id, CancellationToken ct) where TEntity : PublicEntity
    {
        var task = result.Value as AccessChangeTaskDto ?? throw new InvalidOperationException("El alta no conserva su tarea de gobierno.");
        var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
        await GovernedCommandApplicationCheckpoint.CaptureAsync<TEntity>(_db, taskId, id, ct);
    }

    private async Task RequireCreationAsync(ExecutionQueueItem task, AccessChangeEntitySnapshot snapshot, string rowVersion, string status, CancellationToken ct)
    {
        var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, task.Id, task.EntityType, task.EntityId!.Value,
            task.JobType, snapshot.AfterJson, [ExecutionOperationTypes.Create], ct);
        checkpoint.RequireOperations([ExecutionOperationTypes.Create]);
        checkpoint.RequireVersion(Convert.FromBase64String(rowVersion));
        if (status != "Pending") throw new InvalidOperationException("El alta técnica ya no conserva su borrador pendiente.");
    }

    private static bool ContainsTechnicalActivation(ExecutionQueueItem task, JsonElement payload) => task.OperationType == ExecutionOperationTypes.Activate
        || payload.TryGetProperty("operationTypes", out var operations) && operations.ValueKind == JsonValueKind.Array
            && operations.EnumerateArray().Any(x => x.GetString() == ExecutionOperationTypes.Activate);

    private static bool HasPhysicalTargetChanges(PolicyAccessReconciliationScope scope)
        => scope.RequestedTechnicalRoleIds.Count > 0
            || scope.TechnicalRoleIds.Count > 0
            || scope.TechnicalPermissionIds.Count > 0
            || (scope.RemovedRequestedTechnicalRoleIds?.Count ?? 0) > 0
            || (scope.RemovedTechnicalRoleIds?.Count ?? 0) > 0
            || (scope.RemovedTechnicalPermissionIds?.Count ?? 0) > 0
            || (scope.GrantTechnicalRoleIds?.Count ?? 0) > 0
            || (scope.GrantTechnicalPermissionIds?.Count ?? 0) > 0;

    private static void ValidateUnchangedModel(AccessChangeEntitySnapshot snapshot, string currentJson)
    {
        if (snapshot.BeforeJson.Trim() != "{}" && !JsonNode.DeepEquals(JsonNode.Parse(snapshot.BeforeJson), JsonNode.Parse(currentJson)))
            throw new DbUpdateConcurrencyException("El modelo o sus relaciones cambiaron desde la propuesta. Revisar el conflicto antes de aplicar; no se sobrescribió el estado vigente.");
    }

    private async Task<HashSet<long>> ResolveProposalPopulationAsync(ExecutionQueueItem task, AccessChangeEntitySnapshot snapshot,
        JsonElement payload, CancellationToken ct)
    {
        var people = payload.GetProperty("personIds").EnumerateArray().Select(x => x.GetInt64()).Where(x => x > 0).ToHashSet();
        if (task.EntityType == "TechnicalRole")
            people.UnionWith((await _population.GetForTechnicalRoleByInternalIdAsync(task.EntityId!.Value, ct))?.PersonIds ?? []);
        else if (task.EntityType == "TechnicalPermission")
        {
            people.UnionWith((await _population.GetForTechnicalPermissionByInternalIdAsync(task.EntityId!.Value, ct))?.PersonIds ?? []);
            using var before = JsonDocument.Parse(snapshot.BeforeJson);
            if (before.RootElement.TryGetProperty("TechnicalRoleIds", out var roles))
            {
                var publicIds = roles.EnumerateArray().Select(x => x.GetGuid()).ToArray();
                var roleIds = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => publicIds.Contains(x.PublicId)).Select(x => x.Id).ToArrayAsync(ct);
                foreach (var roleId in roleIds)
                    people.UnionWith((await _population.GetForTechnicalRoleByInternalIdAsync(roleId, ct))?.PersonIds ?? []);
            }
            var recordedPeople = await (from assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking()
                join account in _db.Accounts.AsNoTracking() on assignment.AccountId equals account.Id
                where assignment.TechnicalPermissionId == task.EntityId && account.PersonId.HasValue
                      && (assignment.DesiredState == TechnicalAccessAssignmentStates.Present
                          || assignment.ObservedState == TechnicalAccessAssignmentStates.Present)
                select account.PersonId!.Value).Distinct().ToArrayAsync(ct);
            people.UnionWith(recordedPeople);
        }
        return people;
    }
}
