using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed class FormalOrganizationRelationshipLifecycleService
    : IFormalOrganizationRelationshipLifecycleService
{
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAccessImpactPopulationQuery _population;
    private readonly IAccessImpactService _impact;
    private readonly IApplicationConnectorAccountRecipientAccessService? _recipients;
    private readonly ICurrentSysUserService? _currentSysUser;
    private readonly IResourcePermissionEvaluator? _permissions;

    public FormalOrganizationRelationshipLifecycleService(
        SataxisDbContext db,
        IAuditWriter audit,
        IAccessChangeTaskApplicationService tasks,
        IAccessImpactPopulationQuery population,
        IAccessImpactService impact,
        IApplicationConnectorAccountRecipientAccessService? recipients = null,
        ICurrentSysUserService? currentSysUser = null,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _audit = audit;
        _tasks = tasks;
        _population = population;
        _impact = impact;
        _recipients = recipients;
        _currentSysUser = currentSysUser;
        _permissions = permissions;
    }

    public Task<UseCaseResponse> SavePositionLaborRoleAsync(
        Guid? id, SavePositionLaborRoleRequest request, CancellationToken cancellationToken = default)
    {
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var boundary = new RelationshipPublicBoundaryService(_db);
            var resolved = await boundary.ResolveAsync(request, ct);
            if (resolved.Status != OperationStatus.Success)
                return UseCaseResponse.BadRequest(resolved.Error ?? "No se pudo resolver la relación Posición–Rol Laboral.");
            var proposed = resolved.Value!;
            var entity = id.HasValue
                ? await _db.PositionLaborRoles.SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct)
                : null;
            if (id.HasValue && entity is null) return UseCaseResponse.NotFound("No se encontró la relación Posición–Rol Laboral.");
            if (entity is not null)
            {
                await _db.Entry(entity).ReloadAsync(ct);
                var freshVersion = await _db.PositionLaborRoles.AsNoTracking().Where(link => link.PublicId == id)
                    .Select(link => link.RowVersion).SingleAsync(ct);
                var expectedVersion = Convert.ToBase64String(request.RowVersion ?? []);
                UpdateVersion.RequireMatch(expectedVersion, freshVersion);
                _db.Entry(entity).Property(link => link.RowVersion).OriginalValue = UpdateVersion.RequireMatch(expectedVersion, entity.RowVersion);
            }
            if (entity is not null && (await boundary.ToResponseAsync(entity, ct)).DeletionPending)
                return UseCaseResponse.Conflict("La relación tiene una baja pendiente y no puede modificarse.");
            if (entity is not null && await HasPendingRelationshipChangeAsync(nameof(PositionLaborRole), entity.Id, ct))
                return UseCaseResponse.Conflict("La relación ya tiene una propuesta pendiente o fallida. Resolver esa tarea antes de registrar otro cambio.");
            if (await FormalPositionModelPendingQuery.AnyAsync(_db, new[] { entity?.PositionId ?? proposed.PositionId, proposed.PositionId }, null, ct))
                return UseCaseResponse.Conflict("La Posición o una Unidad que utiliza su modelo tiene un cambio pendiente; espere su resolución.");
            if (await _db.PositionLaborRoles.AnyAsync(x => !x.IsDeleted
                && x.PositionId == proposed.PositionId && x.LaborRoleId == proposed.LaborRoleId
                && (!id.HasValue || x.PublicId != id), ct))
                return UseCaseResponse.Conflict("El Rol Laboral ya está asociado a esa Posición.");

            var creating = entity is null || entity.Status == "Pending";
            var proposedStatus = proposed.Status.Trim();
            var intent = creating ? null : PartialUpdateContract<PutPositionLaborRoleRequest>.Describe(
                PutPositionLaborRoleRequest.From(await boundary.ToResponseAsync(entity!, ct)),
                new PutPositionLaborRoleRequest { PositionId = request.PositionId, LaborRoleId = request.LaborRoleId,
                    Status = proposedStatus, RowVersion = request.RowVersion! },
                new JsonSerializerOptions(JsonSerializerDefaults.Web), request.RequestedProperties);
            var changed = entity is null || entity.PositionId != proposed.PositionId
                || entity.LaborRoleId != proposed.LaborRoleId
                || !string.Equals(entity.Status.Trim(), proposedStatus, StringComparison.OrdinalIgnoreCase);
            if (!changed) return UseCaseResponse.Ok(await boundary.ToResponseAsync(entity!, ct));
            IReadOnlyList<string>? requiredPermissions = null;
            if (_permissions is not null)
            {
                var keys = new List<string> { PositionPermissions.Read };
                var replacesLink = !creating && (entity!.PositionId != proposed.PositionId || entity.LaborRoleId != proposed.LaborRoleId);
                if (creating || replacesLink || proposedStatus.Equals("Active", StringComparison.OrdinalIgnoreCase))
                    keys.Add(PositionPermissions.AddLaborRole);
                if (!creating && (replacesLink || !proposedStatus.Equals("Active", StringComparison.OrdinalIgnoreCase)))
                    keys.Add(PositionPermissions.RemoveLaborRole);
                await _permissions.RequireAsync(keys, ct);
                requiredPermissions = keys;
            }
            var beforeJson = creating ? "{}" : JsonSerializer.Serialize(Snapshot(entity!));
            IReadOnlyList<ModelChangePolicyScope> scopes;
            if (creating) scopes = [new(nameof(PositionLaborRole), ExecutionOperationTypes.Create)];
            else
            {
                using var scopePayload = JsonDocument.Parse(JsonSerializer.Serialize(new
                {
                    beforeJson,
                    afterJson = JsonSerializer.Serialize(new { proposed.PositionId, proposed.LaborRoleId, Status = proposedStatus })
                }));
                scopes = ModelBusinessActionScopes.Resolve(
                    [new(nameof(PositionLaborRole), ExecutionOperationTypes.UpdateAttributes)], scopePayload.RootElement);
            }
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db, scopes, false, ct);
            var operationReason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode);
            if (entity is null)
            {
                entity = proposed;
                entity.Status = "Pending";
                _db.PositionLaborRoles.Add(entity);
                await _db.SaveChangesAsync(ct);
            }
            var afterJson = JsonSerializer.Serialize(new
            {
                entity.Id,
                entity.PublicId,
                proposed.PositionId,
                proposed.LaborRoleId,
                Status = proposedStatus,
                IsDeleted = false,
                DeletedAt = (DateTimeOffset?)null
            });
            var personIds = new HashSet<long>();
            foreach (var positionId in FormalRoleLinkChangeScope.ReadPositionIds(beforeJson, afterJson))
            {
                var population = await _population.GetForPositionChangeByInternalIdAsync(positionId, ct);
                if (population is not null) personIds.UnionWith(population.PersonIds);
            }
            var registration = await _tasks.PrepareEntityAsync(new PrepareEntityAccessChangeTaskRequest(
                nameof(PositionLaborRole), entity.Id, ExecutionQueueTypes.AccessModelReconciliation,
                creating ? ExecutionOperationTypes.Create : ExecutionOperationTypes.UpdateAttributes,
                "Reconciliar cambio de Rol Laboral en Posición",
                operationReason,
                beforeJson, afterJson, personIds.Order().ToArray(),
                Execute: true,
                OperationVariant: FormalOrganizationModelProposalVariants.PositionLaborRole,
                ModelDefinitionJson: JsonSerializer.Serialize(PositionLaborRoleDefinition.From(request)),
                UpdateIntent: intent,
                BaseRowVersion: creating ? null : Convert.ToBase64String(request.RowVersion!),
                RequiredResourcePermissionKeys: requiredPermissions), ct);
            if ((int)registration.Status >= 400)
                throw new InvalidOperationException("No se pudo registrar el impacto del vínculo; se revirtieron los cambios.");
            if (registration.Value is not AccessChangeTaskDto prepared)
                throw new InvalidOperationException("La propuesta del vínculo no conserva su tarea gobernada.");
            var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(x => x.PublicId == prepared.Id).Select(x => x.Id).SingleAsync(ct);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<PositionLaborRole>(_db, taskId, entity.Id, ct);

            await _audit.WriteCapturedChangeAsync(id.HasValue ? "Update" : "Create", nameof(PositionLaborRole), entity.PublicId,
                JsonNode.Parse(beforeJson)!.AsObject(), JsonNode.Parse(afterJson)!.AsObject(), new { Intent = intent },
                justification: operationReason ?? string.Empty, cancellationToken: ct, module: "Organización formal", category: "Relaciones",
                required: requirements.EffectiveMode == OperationReasonMode.Required,
                message: id.HasValue
                    ? "Se registró la propuesta de la relación Posición–Rol Laboral; el vínculo efectivo no cambió."
                    : "Se registró un borrador inerte de la relación Posición–Rol Laboral; será efectivo sólo cuando lo aplique el Worker.");
            var response = await boundary.ToResponseAsync(entity, ct);
            return id.HasValue ? UseCaseResponse.Ok(response) : UseCaseResponse.Created(response);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<UseCaseResponse> ApplyPositionLaborRoleChangeByInternalIdAsync(
        long internalId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct);
            if (task is null || task.Status != ExecutionQueueStatuses.Running
                             || task.EntityType != ModelActionExecutionPolicies.PositionLaborRoleEntityType
                             || task.EntityId != internalId
                             || task.OperationType is not (ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateAttributes))
                return UseCaseResponse.Conflict("La propuesta del vínculo no corresponde a una tarea en ejecución.");
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (!payload.RootElement.TryGetProperty("operationVariant", out var variant)
                || variant.GetString() != FormalOrganizationModelProposalVariants.PositionLaborRole)
                return UseCaseResponse.Conflict("La tarea no contiene una propuesta reconocida de vínculo Posición–Rol Laboral.");

            var snapshot = await _db.AccessChangeEntitySnapshots.SingleOrDefaultAsync(
                x => x.ExecutionQueueItemId == task.Id
                     && x.EntityType == task.EntityType
                     && x.EntityId == internalId
                     && !x.IsDeleted,
                ct);
            if (snapshot is null)
                return UseCaseResponse.Conflict("La tarea no conserva la fotografía aprobada del vínculo.");
            var populations = new ModelPopulationReconciliationCheckpointService(_db);
            (task, snapshot) = await populations.ReadCommandAsync(task.Id, nameof(PositionLaborRole), internalId, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, executionQueueItemId,
                nameof(PositionLaborRole), internalId, ExecutionQueueTypes.AccessModelReconciliation, afterJson,
                [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes], ct);
            var update = GovernedModelUpdateIntent.Require<PutPositionLaborRoleRequest>(task, snapshot, payload.RootElement);
            GovernedModelUpdateIntent.RequireSameJson(afterJson, snapshot.AfterJson);
            if (snapshot.AppliedAt.HasValue)
            {
                ModelPopulationReconciliationCheckpointService.RequireAppliedScope(task, snapshot);
                return UseCaseResponse.Ok(new { applied = false, reason = "already-applied", executionQueueItemId });
            }

            var entity = await _db.PositionLaborRoles.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == internalId && !x.IsDeleted, ct);
            if (entity is null)
                return UseCaseResponse.NotFound("No se encontró la relación Posición–Rol Laboral que debe aplicarse.");
            await _db.Entry(entity).ReloadAsync(ct);
            checkpoint.RequireVersion(entity.RowVersion);
            checkpoint.RequireOperations([update.Version is null ? ExecutionOperationTypes.Create : ExecutionOperationTypes.UpdateAttributes]);
            if (update.Version is not null) checkpoint.RequireBaseVersion(update.Version);
            if (update.Version is not null)
            {
                var freshVersion = await _db.PositionLaborRoles.AsNoTracking().Where(link => link.Id == internalId)
                    .Select(link => link.RowVersion).SingleAsync(ct);
                UpdateVersion.RequireMatch(update.Version, freshVersion);
                _db.Entry(entity).Property(link => link.RowVersion).OriginalValue = UpdateVersion.RequireMatch(update.Version, entity.RowVersion);
            }
            if (!IsEmptyObject(snapshot.BeforeJson)
                && !JsonNode.DeepEquals(JsonNode.Parse(snapshot.BeforeJson), JsonNode.Parse(JsonSerializer.Serialize(Snapshot(entity)))))
                return UseCaseResponse.Conflict("La relación cambió desde la propuesta; no se sobrescribió el vínculo vigente.");
            if (IsEmptyObject(snapshot.BeforeJson)
                && !string.Equals(entity.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                return UseCaseResponse.Conflict("El borrador de la relación cambió antes de aplicar su alta.");

            using var proposedDocument = JsonDocument.Parse(afterJson);
            var proposed = proposedDocument.RootElement;
            var positionId = ReadRequiredLong(proposed, "PositionId");
            var laborRoleId = ReadRequiredLong(proposed, "LaborRoleId");
            var status = ReadRequiredString(proposed, "Status");
            if (await FormalPositionModelPendingQuery.AnyAsync(_db, new[] { entity.PositionId, positionId }, executionQueueItemId, ct))
                return UseCaseResponse.Conflict("Otro cambio pendiente afecta al modelo de la Posición; no se aplicó el vínculo.");
            if (!await _db.Positions.IgnoreQueryFilters().AnyAsync(x => x.Id == positionId && !x.IsDeleted, ct)
                || !await _db.LaborRoles.IgnoreQueryFilters().AnyAsync(x => x.Id == laborRoleId && !x.IsDeleted, ct))
                return UseCaseResponse.Conflict("La Posición o el Rol Laboral de la propuesta ya no están disponibles.");
            if (await _db.PositionLaborRoles.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && x.Id != internalId && x.PositionId == positionId && x.LaborRoleId == laborRoleId, ct))
                return UseCaseResponse.Conflict("El Rol Laboral ya está asociado a esa Posición.");

            await populations.ResolveAsync(task, snapshot, ct);
            var before = JsonSerializer.SerializeToNode(Snapshot(entity))!.AsObject();
            var previousPositionId = entity.PositionId;
            var previousRoleId = entity.LaborRoleId;
            entity.PositionId = positionId;
            entity.LaborRoleId = laborRoleId;
            entity.Status = status;
            entity.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            await checkpoint.CompleteAsync(_db,
                ModelPopulationReconciliationCheckpointService.RequireAppliedScope(task, snapshot).PersonScopes.Keys, ct);
            await WriteAppliedReasonAuditAsync(
                task.OperationType == ExecutionOperationTypes.Create ? "ApplyPositionLaborRoleCreate" : "ApplyPositionLaborRoleUpdate",
                nameof(PositionLaborRole),
                entity.PublicId,
                before,
                JsonSerializer.SerializeToNode(Snapshot(entity))!.AsObject(),
                new { Intent = update.Intent },
                task, ct,
                message: "El Worker aplicó la propuesta aprobada de la relación Posición–Rol Laboral.");
            var position = await _db.Positions.IgnoreQueryFilters().SingleAsync(position => position.Id == entity.PositionId, ct);
            string[] noticeOperations = update.Version is null ? [ExecutionOperationTypes.AddLaborRole]
                : previousPositionId != positionId || previousRoleId != laborRoleId
                    ? [ExecutionOperationTypes.RemoveLaborRole, ExecutionOperationTypes.AddLaborRole]
                    : string.Equals(status, "Active", StringComparison.OrdinalIgnoreCase)
                        ? [ExecutionOperationTypes.AddLaborRole] : [ExecutionOperationTypes.RemoveLaborRole];
            await FormalCatalogNotice.CaptureAsync(_db, position, noticeOperations,
                ModelPopulationReconciliationCheckpointService.RequireAppliedScope(task, snapshot).PersonScopes.Keys.ToArray(), ct, task.Id,
                relatedPositionIds: new[] { previousPositionId, positionId }.Distinct().ToArray(), relationship: entity);
            return UseCaseResponse.Ok(new { applied = true, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private Task WriteAppliedReasonAuditAsync<TSnapshot, TContext>(string action, string entityType, Guid? publicId,
        TSnapshot? before, TSnapshot? after, TContext auditContext,
        ExecutionQueueItem task, CancellationToken ct, string message, string? eventType = null)
        where TSnapshot : class
        where TContext : notnull
    {
        var appliedReason = OperationReasonContinuation.FromPayload(task.PayloadJson, task.PublicId)
            ?? throw new InvalidOperationException("La tarea de relación formal no conserva la procedencia de Motivo.");
        return _audit.WriteOperationChangeAsync(action, entityType, publicId, before, after, auditContext,
            appliedReason.Reason, appliedReason.Context, ct, module: "Organización formal", category: "Relaciones",
            severity: "Information", eventType: eventType, message: message);
    }


    public Task<UseCaseResponse> DeletePositionLaborRoleByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default, string? operationReason = null
    )
    {
        return RequestHardDeleteAsync<PositionLaborRole>(
            internalId,
            ModelActionExecutionPolicies.PositionLaborRoleEntityType,
            "Eliminar Rol Laboral de la Posición",
            operationReason,
            Snapshot,
            async (entity, ct) =>
                (await _population.GetForPositionByInternalIdAsync(entity.PositionId, ct))?.PersonIds
                ?? Array.Empty<long>(),
            cancellationToken);
    }

    public Task<UseCaseResponse> DeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default, string? operationReason = null
    )
    {
        return RequestHardDeleteAsync<OrganizationUnitPositionLaborRole>(
            internalId,
            ModelActionExecutionPolicies.OrganizationUnitPositionLaborRoleEntityType,
            "Quitar Rol Laboral contextual",
            operationReason,
            Snapshot,
            ResolveOrganizationUnitPositionPeopleAsync,
            cancellationToken);
    }

    public async Task<UseCaseResponse> DeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(
        long internalId,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var assignment = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == internalId, ct);
            if (assignment is null) return UseCaseResponse.NotFound("No se encontró la asignación adicional de Rol Laboral.");
            await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, assignment.PersonId, ct);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(nameof(PersonAdditionalLaborRoleAssignment), ExecutionOperationTypes.Delete)], false, ct);
            try { operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode); }
            catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
            var mode = await _tasks.ResolveActionExecutionModeAsync(nameof(PersonAdditionalLaborRoleAssignment), ExecutionOperationTypes.Delete, ct);
            return mode == ActionExecutionModes.Immediate
                ? await ApplyDeletePersonAdditionalLaborRoleAssignmentAsync(internalId, null, ct, operationReason,
                    CreateImmediateReasonContext(operationReason, requirements))
                : await AdditionalLaborRoleRemovalRegistration.PrepareAsync(_db, _tasks, assignment,
                    operationReason ?? string.Empty, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<FormalOrganizationRelationshipDeletionResult> ApplyDeletePositionLaborRoleByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyGovernedHardDeleteAsync<PositionLaborRole>(
            internalId,
            executionQueueItemId,
            Snapshot,
            async (entity, ct) =>
                (await _population.GetForPositionByInternalIdAsync(entity.PositionId, ct))?.PersonIds
                ?? Array.Empty<long>(),
            cancellationToken);
    }

    public Task<FormalOrganizationRelationshipDeletionResult> ApplyDeleteOrganizationUnitPositionLaborRoleByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyGovernedHardDeleteAsync<OrganizationUnitPositionLaborRole>(
            internalId,
            executionQueueItemId,
            Snapshot,
            ResolveOrganizationUnitPositionPeopleAsync,
            cancellationToken);
    }

    public Task<UseCaseResponse> ApplyDeletePersonAdditionalLaborRoleAssignmentByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeletePersonAdditionalLaborRoleAssignmentAsync(internalId, executionQueueItemId, cancellationToken);
    }

    private async Task<UseCaseResponse> RequestHardDeleteAsync<TEntity>(
        long internalId,
        string entityType,
        string summary,
        string? reason,
        Func<TEntity, object> snapshot,
        Func<TEntity, CancellationToken, Task<IReadOnlyList<long>>> resolvePersonIds,
        CancellationToken cancellationToken
    )
        where TEntity : BaseEntity
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            IReadOnlyList<string>? requiredPermissions = null;
            if (typeof(TEntity) == typeof(PositionLaborRole) && _permissions is not null)
            {
                requiredPermissions = [PositionPermissions.Read, PositionPermissions.RemoveLaborRole];
                await _permissions.RequireAsync(requiredPermissions, ct);
            }
            if (await HasPendingRelationshipChangeAsync(entityType, internalId, ct))
                return UseCaseResponse.Conflict("La relación tiene una propuesta pendiente o fallida. Resuelva esa tarea antes de retirarla.");
            await ModelChangeAdmissionGuard.RequireWriteAsync(_db, entityType, internalId, ct);
            OperationReasonRequirements? requirements = null;
            if (await _db.Set<TEntity>().IgnoreQueryFilters().AnyAsync(x => x.Id == internalId && !x.IsDeleted, ct))
            {
                requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(entityType, ExecutionOperationTypes.Delete)], false, ct);
                reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode);
            }
            var mode = await _tasks.ResolveActionExecutionModeAsync(entityType, ExecutionOperationTypes.Delete, ct);
            return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyHardDeleteAsync(
                internalId,
                null,
                snapshot,
                resolvePersonIds,
                ct, reason, CreateImmediateReasonContext(reason, requirements))
            : await PrepareHardDeleteAsync(
                internalId,
                entityType,
                summary,
                reason,
                snapshot,
                resolvePersonIds,
                ct, requiredPermissions);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private OperationReasonContext CreateImmediateReasonContext(string? reason, OperationReasonRequirements? requirements)
    {
        var actor = _currentSysUser?.SysUserPublicId;
        var hasReason = !string.IsNullOrWhiteSpace(reason);
        return new(hasReason ? actor.HasValue ? "HumanCaptured" : "Unknown" : "Absent",
            actor.HasValue ? "Human" : "Unknown", actor,
            hasReason ? actor.HasValue ? "Human" : "Unknown" : "None", hasReason ? actor : null,
            null, requirements?.EffectiveMode == OperationReasonMode.Required);
    }

    private async Task<UseCaseResponse> PrepareHardDeleteAsync<TEntity>(
        long internalId,
        string entityType,
        string summary,
        string? reason,
        Func<TEntity, object> snapshot,
        Func<TEntity, CancellationToken, Task<IReadOnlyList<long>>> resolvePersonIds,
        CancellationToken cancellationToken, IReadOnlyList<string>? requiredPermissions = null
    )
        where TEntity : BaseEntity
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var entity = await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == internalId, ct);
            if (entity is null)
            {
                return UseCaseResponse.NotFound($"No se encontró la relación {typeof(TEntity).Name}.");
            }
            if (entity.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, reason = "already-deleted" });
            }

            var before = DeletionSnapshot(entity, snapshot);
            var people = await resolvePersonIds(entity, ct);
            return await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    entityType,
                    entity.Id,
                    ExecutionQueueTypes.FormalOrganizationLifecycle,
                    ExecutionOperationTypes.Delete,
                    summary,
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(before),
                    people,
                    Execute: true,
                    DryRun: false,
                    BaseRowVersion: Convert.ToBase64String(entity.RowVersion),
                    RequiredResourcePermissionKeys: requiredPermissions),
                ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyHardDeleteAsync<TEntity>(
        long internalId,
        long? executionQueueItemId,
        Func<TEntity, object> snapshot,
        Func<TEntity, CancellationToken, Task<IReadOnlyList<long>>> resolvePersonIds,
        CancellationToken cancellationToken, string? operationReason = null, OperationReasonContext? reasonContext = null
    )
        where TEntity : BaseEntity
    {
        TEntity? removedEntity = null;
        try
        {
            return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                var entity = await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == internalId, ct);
                if (entity is null)
                {
                    return executionQueueItemId.HasValue
                        ? UseCaseResponse.Ok(new { deleted = false, physical = true, executionQueueItemId, reason = "already-removed" })
                        : UseCaseResponse.NotFound($"No se encontró la relación {typeof(TEntity).Name}.");
                }
                if (entity.IsDeleted)
                {
                    return executionQueueItemId.HasValue
                        ? UseCaseResponse.Ok(new
                        {
                            deleted = false,
                            physical = false,
                            executionQueueItemId,
                            reason = "deleted-with-aggregate"
                        })
                        : UseCaseResponse.Conflict("La relación ya forma parte de una baja lógica de su agregado y no puede retirarse aisladamente.");
                }

                var personIds = (await resolvePersonIds(entity, ct))
                    .Where(id => id > 0)
                    .Distinct()
                    .OrderBy(id => id)
                    .ToArray();
                var oldValues = snapshot(entity);
                var scope = await ResolveDeletedRelationshipScopeAsync(entity, ct);
                AccessChangeEntitySnapshot? continuation = null;
                AccessChangeTaskDto? continuationReceipt = null;
                var causeId = executionQueueItemId;
                if (!causeId.HasValue && personIds.Length > 0
                    && entity is PositionLaborRole or OrganizationUnitPositionLaborRole)
                {
                    // La baja sigue siendo inmediata. Este trabajo procesa sus
                    // consecuencias reales desde el alcance anterior a retirarla.
                    var prepared = await PrepareHardDeleteAsync(internalId, typeof(TEntity).Name,
                        "Reconciliar accesos por retiro de vínculo formal", operationReason, snapshot, resolvePersonIds, ct);
                    continuationReceipt = GovernedCatalogCommand.RequireTask(prepared,
                        "No se pudo registrar la reconciliación del vínculo; no se aplicó la baja.");
                    var queued = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                        .SingleAsync(item => item.PublicId == continuationReceipt.Id && !item.IsDeleted, ct);
                    if (queued.EntityType != typeof(TEntity).Name || queued.EntityId != internalId
                        || queued.JobType != ExecutionQueueTypes.FormalOrganizationLifecycle || queued.OperationType != ExecutionOperationTypes.Delete)
                        throw new InvalidOperationException("La continuación no corresponde al vínculo que se está retirando.");
                    causeId = queued.Id;
                    continuation = await _db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == queued.Id, ct);
                    if (continuation.AppliedAt.HasValue)
                        throw new InvalidOperationException("La continuación ya conserva otra baja aplicada.");
                    continuation.ApplicationCheckpointJson = new PolicyAccessReconciliationCheckpoint(typeof(TEntity).Name, internalId,
                        personIds.ToDictionary(id => id, _ => scope), PopulationScope: scope).Write(continuation.ApplicationCheckpointJson);
                }
                removedEntity = entity;
                var affected = await _db.HardDeleteAsync<TEntity>(new[] { internalId }, ct);
                if (affected != 1)
                {
                    throw new DbUpdateConcurrencyException(
                        $"La relación {typeof(TEntity).Name} cambió durante su eliminación.");
                }

                foreach (var personId in continuation is null ? personIds : [])
                {
                    var result = await _impact.ReconcilePersonAccessByInternalIdAsync(
                        personId,
                        new AccessImpactRequest(
                            Execute: true,
                            DryRun: false,
                            Reason: operationReason ?? string.Empty,
                            Force: false,
                            IdempotencyKey: $"formal-relationship-delete:{typeof(TEntity).Name}:{internalId}:{executionQueueItemId?.ToString() ?? "immediate"}:{personId}",
                            InternalOriginExecutionQueueItemId: executionQueueItemId,
                            ReconciliationScope: scope, InternalOperationReasonContext: reasonContext),
                        ct);
                    if (result is null || !result.Success)
                    {
                        throw new RelationshipAccessReconciliationException(
                            personId,
                            result?.Message ?? "No se pudo resolver la Identidad afectada por la relación.");
                    }
                }

                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(typeof(TEntity).Name, ExecutionOperationTypes.Delete)], false, ct);
                await _audit.WriteCapturedOperationReasonAsync(
                    "Delete",
                    typeof(TEntity).Name,
                    entity is PublicEntity publicEntity ? publicEntity.PublicId : null,
                    oldValues,
                    new { deleted = true, physical = true, executionQueueItemId, affectedPersons = personIds.Length,
                        ReconciliationTaskId = continuationReceipt?.Id },
                    justification: operationReason ?? string.Empty,
                    required: requirements.EffectiveMode == OperationReasonMode.Required,
                    cancellationToken: ct,
                    module: "Organización formal",
                    category: "Relaciones",
                    severity: "Information",
                    eventType: "FormalOrganizationRelationshipDeleted",
                    message: continuation is null
                        ? $"Se eliminó físicamente la relación {typeof(TEntity).Name} después de reconciliar {personIds.Length} Identidad(s) afectada(s)."
                        : $"Se eliminó físicamente la relación {typeof(TEntity).Name}; su tarea procesará las consecuencias de {personIds.Length} Identidad(s) desde el alcance confirmado.");
                await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, continuation, ct);
                if (personIds.Length == 0 || continuation is not null)
                    await CaptureRelationshipDeletionNoticeAsync(entity, personIds, causeId, ct);
                return UseCaseResponse.Ok(new
                {
                    deleted = true,
                    physical = true,
                    executionQueueItemId,
                    affectedPersons = personIds.Length
                });
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (RelationshipAccessReconciliationException ex)
        {
            if (!_db.Database.IsRelational() && removedEntity is not null)
            {
                _db.Set<TEntity>().Add(removedEntity);
                await _db.SaveChangesAsync(cancellationToken);
                _db.ChangeTracker.Clear();
            }

            return UseCaseResponse.Conflict(
                $"No se pudo reconciliar el acceso de la Identidad interna {ex.PersonId}. La relación no fue eliminada. {ex.Message}");
        }
    }

    private async Task<FormalOrganizationRelationshipDeletionResult> ApplyGovernedHardDeleteAsync<TEntity>(
        long internalId,
        long executionQueueItemId,
        Func<TEntity, object> snapshot,
        Func<TEntity, CancellationToken, Task<IReadOnlyList<long>>> resolvePersonIds,
        CancellationToken cancellationToken
    )
        where TEntity : BaseEntity
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var application = await GovernedLifecycleCheckpoint.ReadAsync(_db, executionQueueItemId, typeof(TEntity).Name,
                internalId, ExecutionQueueTypes.FormalOrganizationLifecycle, null, ct);
            if (application.AppliedAt.HasValue)
            {
                var persisted = PolicyAccessReconciliationCheckpoint.Read(application.ApplicationCheckpointJson);
                if (persisted is null || !persisted.PopulationResolved || persisted.EntityType != typeof(TEntity).Name || persisted.EntityId != internalId)
                    throw new InvalidOperationException("La baja aplicada no conserva la población y los destinos de su reconciliación.");
                return new(UseCaseResponse.Ok(new { deleted = false, physical = true, reason = "already-removed" }),
                    persisted.PersonScopes.Keys.Order().ToArray());
            }
            var entity = await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == internalId, ct);
            if (entity is null)
            {
                return new(UseCaseResponse.Conflict("La relación ya no existe y esta propuesta no conserva un comprobante aplicado de su baja."), []);
            }
            if (entity.IsDeleted)
            {
                application.ApplicationCheckpointJson = new PolicyAccessReconciliationCheckpoint(typeof(TEntity).Name, internalId,
                    new Dictionary<long, PolicyAccessReconciliationScope>()).Write(null);
                await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, application, ct);
                return new(UseCaseResponse.Ok(new { deleted = false, physical = false, reason = "deleted-with-aggregate" }), []);
            }

            GovernedLifecycleCheckpoint.RequireOriginalState(application, entity.RowVersion, DeletionSnapshot(entity, snapshot));

            var personIds = (await resolvePersonIds(entity, ct))
                .Where(id => id > 0)
                .Distinct()
                .OrderBy(id => id)
                .ToArray();
            var queueItem = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct);
            if (queueItem is null)
            {
                return new FormalOrganizationRelationshipDeletionResult(
                    UseCaseResponse.Conflict("No se encontró la tarea gobernada que debe conservar el checkpoint de la población afectada."),
                    Array.Empty<long>());
            }

            var registered = PolicyAccessReconciliationCheckpoint.Read(queueItem.ResultJson);
            if (registered is null || registered.EntityType != typeof(TEntity).Name || registered.EntityId != internalId
                || registered.PopulationScope is not { } scope || scope.RequestedTechnicalRoleIds.Count > 0
                || (scope.RemovedRequestedTechnicalRoleIds?.Count ?? 0) > 0)
                throw new InvalidOperationException("La propuesta no conserva los destinos físicos originales de la baja.");
            var currentScope = await ResolveDeletedRelationshipScopeAsync(entity, ct);
            if (!scope.TechnicalRoleIds.ToHashSet().SetEquals(currentScope.TechnicalRoleIds)
                || !scope.TechnicalPermissionIds.ToHashSet().SetEquals(currentScope.TechnicalPermissionIds))
                throw new ResourceVersionConflictException("Cambió la composición técnica del Rol Laboral. Revise una propuesta nueva con sus destinos actuales.");
            application.ApplicationCheckpointJson = new PolicyAccessReconciliationCheckpoint(typeof(TEntity).Name, internalId,
                personIds.ToDictionary(id => id, _ => scope)).Write(null);
            var oldValues = JsonSerializer.SerializeToNode(snapshot(entity))!.AsObject();
            var affected = await _db.HardDeleteAsync<TEntity>(new[] { internalId }, ct);
            if (affected != 1)
            {
                throw new DbUpdateConcurrencyException(
                    $"La relación {typeof(TEntity).Name} cambió durante su eliminación.");
            }

            await WriteAppliedReasonAuditAsync(
                "Delete",
                typeof(TEntity).Name,
                entity is PublicEntity publicEntity ? publicEntity.PublicId : null,
                oldValues,
                null,
                new { deleted = true, physical = true, executionQueueItemId, affectedPersons = personIds.Length },
                queueItem, ct,
                message: $"Se eliminó físicamente la relación {typeof(TEntity).Name} y se fijó la población de {personIds.Length} Identidad(s) para su reconciliación durable.",
                eventType: "FormalOrganizationRelationshipDeleted");
            await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, application, ct);
            await CaptureRelationshipDeletionNoticeAsync(entity, personIds, executionQueueItemId, ct);
            return new FormalOrganizationRelationshipDeletionResult(
                UseCaseResponse.Ok(new
                {
                    deleted = true,
                    physical = true,
                    executionQueueItemId,
                    affectedPersons = personIds.Length
                }),
                personIds);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task CaptureRelationshipDeletionNoticeAsync(BaseEntity entity, long[] people, long? taskId, CancellationToken ct)
    {
        if (entity is PositionLaborRole link)
        {
            var position = await _db.Positions.IgnoreQueryFilters().SingleAsync(position => position.Id == link.PositionId, ct);
            await FormalCatalogNotice.CaptureAsync(_db, position, [ExecutionOperationTypes.RemoveLaborRole], people, ct, taskId, relationship: link);
        }
        else if (entity is OrganizationUnitPositionLaborRole contextual)
        {
            var pair = await _db.OrganizationUnitPositions.IgnoreQueryFilters().SingleAsync(pair => pair.Id == contextual.OrganizationUnitPositionId, ct);
            await FormalCatalogNotice.CaptureAsync(_db, pair, [ExecutionOperationTypes.RemoveContextualLaborRole], people, ct, taskId, relationship: contextual);
        }
    }

    internal static JsonObject DeletionSnapshot<TEntity>(TEntity entity, Func<TEntity, object> snapshot)
        where TEntity : BaseEntity
    {
        var result = JsonSerializer.SerializeToNode(snapshot(entity))!.AsObject();
        result[nameof(entity.RowVersion)] = JsonSerializer.SerializeToNode(entity.RowVersion);
        return result;
    }

    private async Task<UseCaseResponse> ApplyDeletePersonAdditionalLaborRoleAssignmentAsync(
        long internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        OperationReasonContext? reasonContext = null
    )
    {
        try
        {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
        AccessChangeEntitySnapshot? checkpoint = null;
        PolicyAccessReconciliationCheckpoint? accessCheckpoint = null;
        if (executionQueueItemId.HasValue)
        {
            checkpoint = await GovernedLifecycleCheckpoint.ReadAsync(_db, executionQueueItemId.Value,
                nameof(PersonAdditionalLaborRoleAssignment), internalId, ExecutionQueueTypes.FormalOrganizationLifecycle, null, ct);
            GovernedModelUpdateIntent.RequireSameJson(checkpoint.BeforeJson, checkpoint.AfterJson);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == executionQueueItemId, ct);
            using var taskPayload = JsonDocument.Parse(task.PayloadJson);
            operationReason = taskPayload.RootElement.TryGetProperty("reason", out var savedReason)
                && savedReason.ValueKind == JsonValueKind.String ? savedReason.GetString() : null;
            reasonContext = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId);
            accessCheckpoint = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson);
            using var before = JsonDocument.Parse(checkpoint.BeforeJson);
            if (accessCheckpoint is null || accessCheckpoint.EntityType != nameof(PersonAdditionalLaborRoleAssignment)
                || accessCheckpoint.EntityId != internalId || accessCheckpoint.PersonScopes.Count != 1
                || !accessCheckpoint.PersonScopes.ContainsKey(before.RootElement.GetProperty("PersonId").GetInt64()))
                throw new InvalidOperationException("La baja del Rol Laboral adicional no conserva la Identidad y los destinos aprobados.");
            if (checkpoint.AppliedAt.HasValue)
                return UseCaseResponse.Ok(new { deleted = false, physical = true, executionQueueItemId, reason = "already-applied" });
        }
        var assignment = await _db.PersonAdditionalLaborRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == internalId && !x.IsDeleted, ct);
        if (assignment is null)
        {
            return UseCaseResponse.NotFound("No se encontró la asignación adicional de Rol Laboral.");
        }
        if (checkpoint is not null)
            GovernedLifecycleCheckpoint.RequireOriginalState(checkpoint, assignment.RowVersion, AdditionalLaborRoleRemovalRegistration.Snapshot(assignment));

        var result = await _impact.RemoveLaborRoleAssignmentByInternalIdAsync(
            assignment.PersonId,
            assignment.Id,
            new AccessImpactRequest(
                Execute: true,
                DryRun: false,
                Reason: operationReason ?? string.Empty,
                InternalOriginExecutionQueueItemId: executionQueueItemId,
                ReconciliationScope: accessCheckpoint?.PersonScopes[assignment.PersonId],
                InternalOperationReasonContext: reasonContext),
            ct);
        if (result is null)
        {
            return UseCaseResponse.NotFound("No se pudo resolver la asignación adicional de Rol Laboral.");
        }
        if (!result.Success) throw new RelationshipAccessReconciliationException(assignment.PersonId, result.Message);
        await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
        return UseCaseResponse.Ok(result);
        }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (RelationshipAccessReconciliationException exception)
        {
            return UseCaseResponse.Conflict(exception.Message);
        }
    }

    private async Task<PolicyAccessReconciliationScope> ResolveDeletedRelationshipScopeAsync(
        BaseEntity entity, CancellationToken cancellationToken)
    {
        var laborRoleId = entity switch
        {
            PositionLaborRole general => general.LaborRoleId,
            OrganizationUnitPositionLaborRole contextual => contextual.LaborRoleId,
            _ => throw new InvalidOperationException("La relación formal no tiene un alcance de Rol Laboral conocido.")
        };
        var scope = (await new PolicyAccessReconciliationScopeService(_db).ForLaborRoleModelAsync(laborRoleId, cancellationToken))
            with { GrantTechnicalRoleIds = [], GrantTechnicalPermissionIds = [] };
        return _recipients is null ? await new PolicyAccessReconciliationScopeMaterializer(_db).MaterializeAsync(scope, cancellationToken)
            : await _recipients.MaterializePolicyReconciliationScopeAsync(scope, cancellationToken);
    }

    private async Task<IReadOnlyList<long>> ResolveOrganizationUnitPositionPeopleAsync(
        OrganizationUnitPositionLaborRole entity,
        CancellationToken cancellationToken
    )
    {
        return await _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
            .OperationallyEffectiveAt(_db, DateTimeOffset.UtcNow)
            .Where(x => x.OrganizationUnitPositionId == entity.OrganizationUnitPositionId)
            .Select(x => x.PersonId)
            .Distinct()
            .OrderBy(x => x)
            .ToListAsync(cancellationToken);
    }

    internal static object Snapshot(
        PositionLaborRole entity
    )
    {
        return new
        {
            entity.Id, entity.PublicId, entity.PositionId, entity.LaborRoleId,
            entity.Status,
            entity.IsDeleted, entity.DeletedAt
        };
    }

    private async Task<bool> HasPendingRelationshipChangeAsync(
        string entityType, long entityId,
        CancellationToken cancellationToken
    )
    {
        return await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.EntityType == entityType
                           && x.EntityId == entityId
                           && (x.Status == ExecutionQueueStatuses.Paused
                               || x.Status == ExecutionQueueStatuses.Scheduled
                               || x.Status == ExecutionQueueStatuses.Queued
                               || x.Status == ExecutionQueueStatuses.Retry
                               || x.Status == ExecutionQueueStatuses.Running
                               || x.Status == ExecutionQueueStatuses.Failed), cancellationToken);
    }

    private static bool IsEmptyObject(string json)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        return document.RootElement.ValueKind == JsonValueKind.Object
               && !document.RootElement.EnumerateObject().Any();
    }

    private static long ReadRequiredLong(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || !value.TryGetInt64(out var result) || result <= 0)
            throw new InvalidOperationException($"La propuesta no conserva un valor válido para {name}.");
        return result;
    }

    private static string ReadRequiredString(JsonElement root, string name)
    {
        if (!root.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(value.GetString()))
            throw new InvalidOperationException($"La propuesta no conserva un valor válido para {name}.");
        return value.GetString()!.Trim();
    }

    internal static object Snapshot(
        OrganizationUnitPositionLaborRole entity
    )
    {
        return new
    {
        entity.Id, entity.OrganizationUnitPositionId, entity.LaborRoleId, entity.ValidFrom, entity.ValidTo,
        entity.Status, entity.IsDeleted, entity.DeletedAt
    };
    }

    private static object Snapshot(
        LaborRoleTechnicalRoleRequirement entity
    )
    {
        return new
    {
        entity.Id, entity.LaborRoleId, entity.TechnicalRoleId,
        entity.IsDeleted, entity.DeletedAt
    };
    }

    private static object Snapshot(
        LaborRoleTechnicalPermissionRequirement entity
    )
    {
        return new
    {
        entity.Id, entity.LaborRoleId, entity.TechnicalPermissionId,
        entity.IsDeleted, entity.DeletedAt
    };
    }

    private sealed class RelationshipAccessReconciliationException(
        long personId,
        string message
    )
        : InvalidOperationException(message)
    {
        public long PersonId { get; } = personId;
    }
}
