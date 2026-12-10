using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Batch;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class TechnicalCatalogLifecycleService : ITechnicalCatalogLifecycleService
{
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IAccessImpactPopulationQuery _population;
    private readonly IApplicationConnectorAccountRecipientAccessService? _accountLifecycle;
    private readonly ITechnicalAccessModelService _technicalModels;

    public TechnicalCatalogLifecycleService(
        SataxisDbContext db,
        IAuditWriter audit,
        IAccessChangeTaskApplicationService tasks,
        IAccessImpactPopulationQuery population,
        IApplicationConnectorAccountRecipientAccessService? accountLifecycle = null,
        ITechnicalAccessModelService? technicalModels = null
    )
    {
        _db = db;
        _audit = audit;
        _tasks = tasks;
        _population = population;
        _accountLifecycle = accountLifecycle;
        _technicalModels = technicalModels ?? new TechnicalAccessModelService(
            db, new TechnicalAccessCatalogService(db), audit, tasks, population);
    }

    public Task<UseCaseResponse> DeleteTechnicalPlatformAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return DeleteLocalTechnicalPlatformAsync(id, operationReason, key, cancellationToken);
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(nameof(TechnicalPlatform), ExecutionOperationTypes.Delete)], false, ct);
            var mode = await _tasks.ResolveActionExecutionModeAsync(nameof(TechnicalPlatform), ExecutionOperationTypes.Delete, ct);
            return mode == ActionExecutionModes.Immediate
                ? await ApplyDeleteTechnicalPlatformAsync(id, null, null, ct, operationReason, requirements)
                : await PrepareGovernedTechnicalPlatformDeleteAsync(id, operationReason, requirements, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<UseCaseResponse> ApplyDeleteTechnicalPlatformByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteTechnicalPlatformAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    public Task<UseCaseResponse> DeleteBusinessApplicationAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
        => ExecuteApplicationDeleteAsync(id, async ct =>
        {
            var mode = await _tasks.ResolveActionExecutionModeAsync(
                ModelActionExecutionPolicies.BusinessApplicationEntityType, ExecutionOperationTypes.Delete, ct);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(nameof(BusinessApplication), ExecutionOperationTypes.Delete)], false, ct);
            return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
                ? await ApplyDeleteBusinessApplicationAsync(id, null, null, ct, operationReason, requirements)
                : await PrepareGovernedBusinessApplicationDeleteAsync(id, operationReason, requirements, ct);
        }, cancellationToken);

    public Task<UseCaseResponse> ApplyDeleteBusinessApplicationByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteBusinessApplicationAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    public Task<UseCaseResponse> DeleteBusinessApplicationConnectorAsync(
        Guid businessApplicationId,
        Guid connectorId,
        CancellationToken cancellationToken = default,
        Guid? deletionBatchId = null,
        string? operationReason = null
    )
    {
        if (_db.ApplicationDefinitionExecution is { Applying: true } scope && scope.ApplicationId == businessApplicationId)
            return ApplyDeleteBusinessApplicationConnectorAsync(businessApplicationId, connectorId, null, null, cancellationToken);
        if (_db.ApplicationDefinitionExecution is null && _db.Database.CurrentTransaction is null
            && !deletionBatchId.HasValue && LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key)
            return DeleteLocalApplicationConnectorAsync(businessApplicationId, connectorId, operationReason, key, cancellationToken);
        return ExecuteApplicationDeleteAsync(businessApplicationId, async ct =>
        {
            var mode = await _tasks.ResolveActionExecutionModeAsync(
                ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType, ExecutionOperationTypes.Delete, ct);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(nameof(BusinessApplicationConnector), ExecutionOperationTypes.Delete)], false, ct);
            return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
                ? await ApplyDeleteBusinessApplicationConnectorAsync(businessApplicationId, connectorId, null, null, ct, operationReason, requirements)
                : await PrepareGovernedBusinessApplicationConnectorDeleteAsync(businessApplicationId, connectorId, ct, deletionBatchId, operationReason, requirements);
        }, cancellationToken);
    }

    internal const string LocalConnectorUnlinkVariant = "BusinessApplicationConnectorDeletion";

    private async Task<UseCaseResponse> DeleteLocalApplicationConnectorAsync(Guid applicationId, Guid connectorId,
        string? reason, Guid key, CancellationToken ct)
    {
        var result = await ExecuteApplicationDeleteAsync(applicationId, async token =>
        {
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(nameof(BusinessApplicationConnector), ExecutionOperationTypes.Delete)], false, token);
            return await PrepareGovernedBusinessApplicationConnectorDeleteAsync(applicationId, connectorId, token, null, reason, requirements, key);
        }, ct);
        return await ((AccessChangeTaskApplicationService)_tasks).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalApplicationConnectorDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<BusinessApplicationConnector>(_db, request,
            () => ApplyDeleteBusinessApplicationConnectorAsync(null, null, request.EntityId, null, ct, local: request), ct);

    private Task<UseCaseResponse> ExecuteApplicationDeleteAsync(Guid id, Func<CancellationToken, Task<UseCaseResponse>> delete,
        CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var currentId = await _db.BusinessApplications.Where(x => x.PublicId == id)
                .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
            if (currentId.HasValue) await BusinessApplicationPendingChanges.RequireAvailableAsync(_db, currentId.Value, ct);
            return await delete(ct);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task<UseCaseResponse> ApplyDeleteBusinessApplicationConnectorByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteBusinessApplicationConnectorAsync(
            null,
            null,
            internalId,
            executionQueueItemId,
            cancellationToken);
    }

    public async Task<UseCaseResponse> DeleteConnectorAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(Connector), ExecutionOperationTypes.Delete)], false, cancellationToken);
        var mode = await _tasks.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.ConnectorEntityType,
            ExecutionOperationTypes.Delete,
            cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyDeleteConnectorAsync(id, null, null, cancellationToken, operationReason, requirements)
            : await PrepareGovernedConnectorDeleteAsync(id, operationReason, requirements, cancellationToken);
    }

    public Task<UseCaseResponse> ApplyDeleteConnectorByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteConnectorAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    public async Task<UseCaseResponse> DeleteTechnicalConnectionAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(TechnicalConnection), ExecutionOperationTypes.Delete)], false, cancellationToken);
        var mode = await _tasks.ResolveActionExecutionModeAsync(
            ModelActionExecutionPolicies.TechnicalConnectionEntityType,
            ExecutionOperationTypes.Delete,
            cancellationToken);
        return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
            ? await ApplyDeleteTechnicalConnectionAsync(id, null, null, cancellationToken, operationReason, requirements)
            : await PrepareGovernedTechnicalConnectionDeleteAsync(id, operationReason, requirements, cancellationToken);
    }

    public Task<UseCaseResponse> ApplyDeleteTechnicalConnectionByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteTechnicalConnectionAsync(null, internalId, executionQueueItemId, cancellationToken);
    }

    public Task<UseCaseResponse> ApplyDeleteAccountByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return _accountLifecycle is null
            ? throw new InvalidOperationException("El ciclo de vida de Cuentas no está disponible para el Worker.")
            : _accountLifecycle.ApplyDeleteAccountByInternalIdAsync(internalId, executionQueueItemId, cancellationToken);
    }

    public Task<UseCaseResponse> DeleteTechnicalRoleAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (_db.ApplicationDefinitionExecution is { Applying: true } scope)
            return DeleteTechnicalRoleInDefinitionAsync(id, scope, cancellationToken);
        return GuardTechnicalDefinitionDeleteAsync(id, true, cancellationToken, operationReason);
    }

    public Task<UseCaseResponse> ApplyDeleteTechnicalRoleByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteTechnicalRoleAsync(internalId, executionQueueItemId, cancellationToken);
    }

    public Task<UseCaseResponse> DeleteTechnicalPermissionAsync(
        Guid id,
        CancellationToken cancellationToken = default,
        string? operationReason = null
    )
    {
        if (_db.ApplicationDefinitionExecution is { Applying: true } scope)
            return DeleteTechnicalPermissionInDefinitionAsync(id, scope, cancellationToken);
        return GuardTechnicalDefinitionDeleteAsync(id, false, cancellationToken, operationReason);
    }

    public Task<UseCaseResponse> ApplyDeleteTechnicalPermissionByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        return ApplyDeleteTechnicalPermissionAsync(internalId, executionQueueItemId, cancellationToken);
    }

    public Task<UseCaseResponse?> ValidateTechnicalPlatformMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return ValidateMutationAsync<TechnicalPlatform>(
            id,
            ModelActionExecutionPolicies.TechnicalPlatformEntityType,
            "La Plataforma Técnica tiene una eliminación pendiente y no puede modificarse.",
            cancellationToken);
    }

    public Task<UseCaseResponse?> ValidateBusinessApplicationMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return ValidateMutationAsync<BusinessApplication>(
            id,
            ModelActionExecutionPolicies.BusinessApplicationEntityType,
            "La Aplicación tiene una eliminación pendiente y no puede modificarse.",
            cancellationToken);
    }

    public async Task<UseCaseResponse?> ValidateBusinessApplicationConnectorMutationAsync(
        Guid businessApplicationId,
        Guid connectorId,
        CancellationToken cancellationToken = default
    )
    {
        var internalId = await (
                from link in _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                join application in _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                    on link.BusinessApplicationId equals application.Id
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                    on link.ConnectorId equals connector.Id
                where !link.IsDeleted
                      && !application.IsDeleted
                      && !connector.IsDeleted
                      && application.PublicId == businessApplicationId
                      && connector.PublicId == connectorId
                select (long?)link.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (!internalId.HasValue)
        {
            return null;
        }
        var taskId = await PendingDeletionTaskIdAsync(
            ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType,
            internalId.Value,
            cancellationToken);
        return taskId.HasValue
            ? new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "entity-delete-pending",
                entity = nameof(BusinessApplicationConnector),
                deletionTaskId = taskId,
                message = "El vínculo entre la Aplicación y el Conector tiene una eliminación pendiente y no puede modificarse."
            })
            : null;
    }

    public async Task<UseCaseResponse?> ValidateConnectorMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        var connectorBlocked = await ValidateMutationAsync<Connector>(
            id,
            ModelActionExecutionPolicies.ConnectorEntityType,
            "El Conector tiene una eliminación pendiente y no puede modificarse ni iniciar nuevas operaciones.",
            cancellationToken);
        if (connectorBlocked is not null)
        {
            return connectorBlocked;
        }

        var technicalConnectionPublicId = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PublicId == id)
            .Select(x => (Guid?)x.TechnicalConnection.PublicId)
            .SingleOrDefaultAsync(cancellationToken);
        return technicalConnectionPublicId.HasValue
            ? await ValidateTechnicalConnectionMutationAsync(technicalConnectionPublicId.Value, cancellationToken)
            : null;
    }

    public Task<UseCaseResponse?> ValidateTechnicalConnectionMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return ValidateMutationAsync<TechnicalConnection>(
            id,
            ModelActionExecutionPolicies.TechnicalConnectionEntityType,
            "La Conexión Técnica tiene una eliminación pendiente y no puede modificarse ni iniciar nuevas operaciones.",
            cancellationToken);
    }

    public Task<UseCaseResponse?> ValidateTechnicalRoleMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return ValidateMutationAsync<TechnicalRole>(
            id,
            ModelActionExecutionPolicies.TechnicalRoleEntityType,
            "El Rol Técnico tiene una eliminación pendiente y no puede modificarse.",
            cancellationToken);
    }

    public Task<UseCaseResponse?> ValidateTechnicalPermissionMutationAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return ValidateMutationAsync<TechnicalPermission>(
            id,
            ModelActionExecutionPolicies.TechnicalPermissionEntityType,
            "El Permiso Técnico tiene una eliminación pendiente y no puede modificarse.",
            cancellationToken);
    }

    internal async Task<UseCaseResponse> DeleteLocalTechnicalPlatformAsync(Guid id, string? reason, Guid key, CancellationToken ct)
    {
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(TechnicalPlatform), ExecutionOperationTypes.Delete)], false, ct);
        var result = await PrepareGovernedTechnicalPlatformDeleteAsync(id, reason, requirements, ct, key);
        return await ((AccessChangeTaskApplicationService)_tasks).FinishLocalDeletionAsync(result, ct);
    }

    internal Task<string> ApplyLocalTechnicalPlatformDeletionAsync(ModelChangeRequest request, CancellationToken ct)
        => LocalCatalogDeletion.ConfirmAsync<TechnicalPlatform>(_db, request,
            () => ApplyDeleteTechnicalPlatformAsync(null, request.EntityId, null, ct, local: request), ct);

    private async Task<UseCaseResponse> PrepareGovernedTechnicalPlatformDeleteAsync(
        Guid id,
        string? reason,
        OperationReasonRequirements requirements,
        CancellationToken cancellationToken,
        Guid? submissionKey = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var platform = await _db.Set<TechnicalPlatform>().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (platform is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Plataforma Técnica.");
            }
            if (platform.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = platform.PublicId, reason = "already-deleted" });
            }

            if (await TechnicalPlatformPendingChanges.ExistsAsync(_db, platform.Id, null, ct))
                return UseCaseResponse.Conflict("La Plataforma Técnica tiene un cambio pendiente o fallido; resuelva esa tarea antes de eliminarla.");

            var blockingResponse = await ValidateTechnicalPlatformDeleteBlockersAsync(platform, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode);
            var before = Snapshot(platform);
            var after = before with { IsDeleted = true };
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks, platform, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.TechnicalPlatformEntityType,
                    platform.Id,
                    ExecutionQueueTypes.TechnicalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Plataforma Técnica",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    OperationVariant: "TechnicalPlatformDeletion"),
                ct);
            if ((int)prepared.Status >= 400) return prepared;
            if (prepared.Value is not AccessChangeTaskDto task)
                throw new InvalidOperationException("No se pudo registrar la baja de Plataforma Técnica.");
            if (submissionKey is null)
            {
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                    .Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
                await GovernedCommandApplicationCheckpoint.CaptureAsync<TechnicalPlatform>(_db, taskId, platform.Id, ct);
            }
            await _audit.WriteCapturedOperationReasonAsync("RequestTechnicalPlatformDeletion", nameof(TechnicalPlatform), platform.PublicId,
                before, new { After = after, TaskId = task.Id }, reason ?? string.Empty,
                requirements.EffectiveMode == OperationReasonMode.Required, ct);
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteTechnicalPlatformAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? reason = null,
        OperationReasonRequirements? requirements = null,
        ModelChangeRequest? local = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var platform = publicId.HasValue
                ? await _db.Set<TechnicalPlatform>().IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.Set<TechnicalPlatform>().IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (platform is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Plataforma Técnica.");
            }
            GovernedCommandApplicationCheckpoint? checkpoint = null;
            AccessChangeEntitySnapshot? snapshot = null;
            if (executionQueueItemId.HasValue)
            {
                snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == executionQueueItemId && !x.IsDeleted, ct);
                checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, executionQueueItemId, nameof(TechnicalPlatform), platform.Id,
                    ExecutionQueueTypes.TechnicalCatalogLifecycle, snapshot.AfterJson, [ExecutionOperationTypes.Delete], ct);
                if (!checkpoint.Applied) checkpoint.RequireVersion(platform.RowVersion);
                else return UseCaseResponse.Ok(new { deleted = true, id = platform.PublicId, executionQueueItemId });
            }
            if (platform.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = platform.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            if (!executionQueueItemId.HasValue && local is null)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(TechnicalPlatform), platform.Id, ct);
            if (await TechnicalPlatformPendingChanges.ExistsAsync(_db, platform.Id, executionQueueItemId, ct))
                return UseCaseResponse.Conflict("La Plataforma Técnica tiene otro cambio pendiente o fallido.");

            var blockingResponse = await ValidateTechnicalPlatformDeleteBlockersAsync(platform, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            if (requirements is not null)
                reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode);
            var oldValues = Snapshot(platform);
            LocalCatalogDeletion.Require(local, platform, oldValues, oldValues with { IsDeleted = true });
            if (checkpoint is not null)
            {
                checkpoint.RequireOperations([ExecutionOperationTypes.Delete]);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(oldValues), snapshot!.BeforeJson);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(oldValues with { IsDeleted = true }), snapshot.AfterJson);
            }
            _db.Set<TechnicalPlatform>().Remove(platform);
            await _db.SaveChangesAsync(ct);
            await WriteAuditAsync(
                "Delete",
                platform.PublicId,
                nameof(TechnicalPlatform),
                oldValues,
                new { snapshot = Snapshot(platform), executionQueueItemId },
                "Se eliminó lógicamente la Plataforma Técnica sin cambiar su estado, sus datos ni sus relaciones.",
                ct);
            if (requirements is not null)
                await _audit.WriteCapturedOperationReasonAsync("DeleteTechnicalPlatform", nameof(TechnicalPlatform), platform.PublicId,
                    oldValues, Snapshot(platform), reason ?? string.Empty,
                    requirements.EffectiveMode == OperationReasonMode.Required, ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await FormalCatalogNotice.CaptureAsync(_db, platform, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null, await CatalogResponsibilityNotice.ReadAsync(_db, platform, ct), ct), request: local);
            return UseCaseResponse.Ok(new { deleted = true, id = platform.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> PrepareGovernedBusinessApplicationDeleteAsync(
        Guid id,
        string? operationReason,
        OperationReasonRequirements requirements,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var application = await _db.Set<BusinessApplication>().IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (application is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Aplicación.");
            }
            if (application.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = application.PublicId, reason = "already-deleted" });
            }

            var blockingResponse = await ValidateBusinessApplicationDeleteBlockersAsync(application, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var businessProcessLinkIds = await _db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.BusinessApplicationId == application.Id)
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .ToArrayAsync(ct);
            var before = Snapshot(application, businessProcessLinkIds, false);
            var after = before with { IsDeleted = true, OwnedLinksDeleted = true };
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            var prepared = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.BusinessApplicationEntityType,
                    application.Id,
                    ExecutionQueueTypes.TechnicalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Aplicación",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    BaseRowVersion: Convert.ToBase64String(application.RowVersion)),
                ct);
            var response = await CaptureDeletionCheckpointAsync<BusinessApplication>(prepared, application.Id, ct);
            if ((int)response.Status < 400)
                await _audit.WriteCapturedOperationReasonAsync("RequestBusinessApplicationDeletion", nameof(BusinessApplication), application.PublicId,
                    before, after, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct);
            return response;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteBusinessApplicationAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        OperationReasonRequirements? requirements = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            AccessChangeEntitySnapshot? checkpoint = null;
            if (executionQueueItemId.HasValue)
            {
                checkpoint = await GovernedLifecycleCheckpoint.ReadAsync(_db, executionQueueItemId.Value,
                    nameof(BusinessApplication), internalId!.Value, ExecutionQueueTypes.TechnicalCatalogLifecycle, null, ct);
                var approved = JsonSerializer.Deserialize<BusinessApplicationSnapshot>(checkpoint.BeforeJson)!;
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(
                    approved with { IsDeleted = true, OwnedLinksDeleted = true }), checkpoint.AfterJson);
                if (checkpoint.AppliedAt.HasValue)
                    return UseCaseResponse.Ok(new { deleted = false, id = approved.PublicId, executionQueueItemId, reason = "already-applied" });
            }
            var application = publicId.HasValue
                ? await _db.Set<BusinessApplication>().IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.Set<BusinessApplication>().IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (application is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Aplicación.");
            }
            if (!executionQueueItemId.HasValue && !application.IsDeleted)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(BusinessApplication), application.Id, ct);
            if (application.IsDeleted && checkpoint is null)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = application.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blockingResponse = await ValidateBusinessApplicationDeleteBlockersAsync(application, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var businessProcessLinks = await _db.BusinessApplicationBusinessProcesses.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.BusinessApplicationId == application.Id)
                .OrderBy(x => x.Id)
                .ToListAsync(ct);
            var oldValues = Snapshot(
                application,
                businessProcessLinks.Select(x => x.Id).ToArray(),
                false);
            if (requirements is not null)
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            if (checkpoint is not null)
            {
                var freshVersion = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.Id == application.Id).Select(x => x.RowVersion).SingleAsync(ct);
                GovernedLifecycleCheckpoint.RequireOriginalState(checkpoint, freshVersion, oldValues);
            }
            _db.BusinessApplicationBusinessProcesses.RemoveRange(businessProcessLinks);
            _db.Set<BusinessApplication>().Remove(application);
            await _db.SaveChangesAsync(ct);
            await WriteTechnicalDeletionAuditAsync(
                "Delete",
                application.PublicId,
                nameof(BusinessApplication),
                oldValues,
                new
                {
                    snapshot = Snapshot(
                        application,
                        businessProcessLinks.Select(x => x.Id).ToArray(),
                        true),
                    executionQueueItemId
                },
                "Se eliminaron lógicamente la Aplicación y sus vínculos con Plataformas Técnicas y Procesos de Negocio, sin alterar sus demás datos históricos.",
                executionQueueItemId,
                ct);
            if (requirements is not null)
                await _audit.WriteCapturedOperationReasonAsync("DeleteBusinessApplication", nameof(BusinessApplication), application.PublicId,
                    oldValues, Snapshot(application, businessProcessLinks.Select(x => x.Id).ToArray(), true),
                    operationReason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct);
            await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
            await FormalCatalogNotice.CaptureAsync(_db, application, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null, await CatalogResponsibilityNotice.ReadAsync(_db, application, ct), ct));
            return UseCaseResponse.Ok(new { deleted = true, id = application.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> PrepareGovernedBusinessApplicationConnectorDeleteAsync(
        Guid businessApplicationId,
        Guid connectorId,
        CancellationToken cancellationToken,
        Guid? deletionBatchId,
        string? operationReason,
        OperationReasonRequirements requirements,
        Guid? submissionKey = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var context = await FindBusinessApplicationConnectorAsync(
                businessApplicationId,
                connectorId,
                null,
                ct);
            if (context is null)
            {
                return UseCaseResponse.NotFound("No se encontró el vínculo entre la Aplicación y el Conector.");
            }
            var link = context.Link;

            var pendingTaskId = await PendingDeletionTaskIdAsync(
                ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType,
                link.Id,
                ct);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(context.ConnectorPublicId, nameof(BusinessApplicationConnector), pendingTaskId.Value);
            }

            var blockingResponse = await ValidateBusinessApplicationConnectorDeleteBlockersAsync(link, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var before = Snapshot(link, context.ApplicationRowVersion) with { DeletionBatchId = deletionBatchId };
            var after = before with { IsDeleted = true };
            var reason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            var prepared = await LocalCatalogDeletion.PrepareAsync(_tasks, link, submissionKey,
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.BusinessApplicationConnectorEntityType,
                    link.Id,
                    ExecutionQueueTypes.TechnicalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar vínculo Aplicación-Conector",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    BaseRowVersion: Convert.ToBase64String(link.RowVersion),
                    OperationVariant: submissionKey.HasValue ? LocalConnectorUnlinkVariant : null,
                    Resources: submissionKey.HasValue ? null : [new AccessChangeExecutionResource(
                        $"application-connector-links:{link.BusinessApplicationId:D20}",
                        $"los vínculos de Conectores de la Aplicación {context.BusinessApplicationPublicId:D}")]),
                ct);
            if ((int)prepared.Status < 400)
                await _audit.WriteCapturedOperationReasonAsync("RequestBusinessApplicationConnectorDeletion", nameof(BusinessApplicationConnector), context.BusinessApplicationPublicId,
                    before, after, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct);
            return prepared;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteBusinessApplicationConnectorAsync(
        Guid? businessApplicationId,
        Guid? connectorId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? operationReason = null,
        OperationReasonRequirements? requirements = null,
        ModelChangeRequest? local = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            AccessChangeEntitySnapshot? checkpoint = null;
            BusinessApplicationConnectorSnapshot? approved = null;
            if (executionQueueItemId.HasValue)
            {
                checkpoint = await GovernedLifecycleCheckpoint.ReadAsync(_db, executionQueueItemId.Value,
                    nameof(BusinessApplicationConnector), internalId!.Value, ExecutionQueueTypes.TechnicalCatalogLifecycle, null, ct);
                approved = JsonSerializer.Deserialize<BusinessApplicationConnectorSnapshot>(checkpoint.BeforeJson)!;
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(approved with { IsDeleted = true }), checkpoint.AfterJson);
                if (checkpoint.AppliedAt.HasValue)
                    return UseCaseResponse.Ok(new { deleted = false, executionQueueItemId, reason = "already-applied" });
            }
            var context = await FindBusinessApplicationConnectorAsync(
                businessApplicationId,
                connectorId,
                internalId,
                ct);
            if (context is null)
            {
                return UseCaseResponse.NotFound("No se encontró el vínculo entre la Aplicación y el Conector.");
            }
            var link = context.Link;
            if (!executionQueueItemId.HasValue && !link.IsDeleted && local is null)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(BusinessApplicationConnector), link.Id, ct);
            if (link.IsDeleted && checkpoint is null)
            {
                return UseCaseResponse.Ok(new
                {
                    deleted = false,
                    id = context.ConnectorPublicId,
                    executionQueueItemId,
                    reason = "already-deleted"
                });
            }

            var blockingResponse = await ValidateBusinessApplicationConnectorDeleteBlockersAsync(link, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var oldValues = Snapshot(link, context.ApplicationRowVersion) with { DeletionBatchId = approved?.DeletionBatchId };
            LocalCatalogDeletion.Require(local, link, oldValues, oldValues with { IsDeleted = true });
            if (requirements is not null)
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            if (checkpoint is not null)
            {
                var freshVersion = await _db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.Id == link.Id).Select(x => x.RowVersion).SingleAsync(ct);
                await RequireConnectorDeletionApplicationVersionAsync(approved!, context.ApplicationRowVersion, ct);
                // La cadena comprobada sólo explica cambios del mismo lote. La identidad y
                // versión propias del vínculo siguen comparándose con la propuesta original.
                GovernedLifecycleCheckpoint.RequireOriginalState(checkpoint, freshVersion,
                    oldValues with { ApplicationRowVersion = approved!.ApplicationRowVersion });
            }
            link.IsDeleted = true;
            link.DeletedAt = DateTimeOffset.UtcNow;
            link.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            var applicationVersion = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.Id == link.BusinessApplicationId).Select(x => x.RowVersion).SingleAsync(ct);
            var effective = Snapshot(link, applicationVersion) with { DeletionBatchId = approved?.DeletionBatchId };
            const string message = "Se eliminó lógicamente la configuración entre la Aplicación y el Conector.";
            if (local is null)
                await WriteTechnicalDeletionAuditAsync("Delete", context.BusinessApplicationPublicId, nameof(BusinessApplicationConnector),
                    oldValues, new { snapshot = effective, executionQueueItemId }, message, executionQueueItemId, ct);
            else
            {
                var reason = ModelDefinitionApplication.FromRequest(local).OperationReason;
                await _audit.WriteOperationChangeAsync("Delete", nameof(BusinessApplicationConnector), context.BusinessApplicationPublicId,
                    oldValues, effective, new { TaskId = local.PublicId }, reason.Reason ?? "", reason.Context, ct,
                    module: "IAM", category: "Catálogo técnico", message: message);
            }
            if (requirements is not null)
                await _audit.WriteCapturedOperationReasonAsync("DeleteBusinessApplicationConnector", nameof(BusinessApplicationConnector), context.BusinessApplicationPublicId,
                    oldValues, Snapshot(link, applicationVersion), operationReason ?? string.Empty,
                    requirements.EffectiveMode == OperationReasonMode.Required, ct);
            if (approved?.DeletionBatchId is Guid batchId)
                SetConnectorDeletionCheckpoint(checkpoint!,
                    new(batchId, link.BusinessApplicationId, context.ApplicationRowVersion, applicationVersion));
            await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
            if (_db.ApplicationDefinitionExecution is not { Applying: true })
            {
                var noticeApplication = await _db.BusinessApplications.IgnoreQueryFilters().SingleAsync(x => x.Id == link.BusinessApplicationId, ct);
                var noticeRecipients = await TechnicalCatalogNotice.RecipientsAsync(_db, [(context.BusinessApplicationPublicId, context.ConnectorPublicId)], ct);
                await FormalCatalogNotice.CaptureAsync(_db, noticeApplication, [ExecutionOperationTypes.UpdateConnectors], [], ct, executionQueueItemId,
                    relationship: link, contextualRecipients: noticeRecipients, request: local,
                    beforeValues: new { ConnectorIds = new[] { context.ConnectorPublicId } },
                    afterValues: new { ConnectorIds = Array.Empty<Guid>() });
            }
            return UseCaseResponse.Ok(new
            {
                deleted = true,
                businessApplicationId = context.BusinessApplicationPublicId,
                connectorId = context.ConnectorPublicId,
                executionQueueItemId
            });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<BusinessApplicationConnectorContext?> FindBusinessApplicationConnectorAsync(
        Guid? businessApplicationId,
        Guid? connectorId,
        long? internalId,
        CancellationToken cancellationToken
    )
    {
        if (internalId.HasValue)
        {
            return await (
                    from link in _db.BusinessApplicationConnectors.IgnoreQueryFilters()
                    join application in _db.BusinessApplications.IgnoreQueryFilters()
                        on link.BusinessApplicationId equals application.Id
                    join connector in _db.Connectors.IgnoreQueryFilters()
                        on link.ConnectorId equals connector.Id
                    where link.Id == internalId.Value
                    select new BusinessApplicationConnectorContext(
                        link,
                        application.PublicId,
                        connector.PublicId,
                        application.RowVersion))
                .FirstOrDefaultAsync(cancellationToken);
        }
        if (!businessApplicationId.HasValue || !connectorId.HasValue)
        {
            return null;
        }

        return await (
                from link in _db.BusinessApplicationConnectors.IgnoreQueryFilters()
                join application in _db.BusinessApplications.IgnoreQueryFilters()
                    on link.BusinessApplicationId equals application.Id
                join connector in _db.Connectors.IgnoreQueryFilters()
                    on link.ConnectorId equals connector.Id
                where !link.IsDeleted
                      && !application.IsDeleted
                      && !connector.IsDeleted
                      && application.PublicId == businessApplicationId.Value
                      && connector.PublicId == connectorId.Value
                select new BusinessApplicationConnectorContext(
                    link,
                    application.PublicId,
                    connector.PublicId,
                    application.RowVersion))
            .SingleOrDefaultAsync(cancellationToken);
    }

    private async Task<UseCaseResponse> PrepareGovernedTechnicalConnectionDeleteAsync(
        Guid id,
        string? reason,
        OperationReasonRequirements requirements,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var connection = await _db.TechnicalConnections.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (connection is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Conexión Técnica.");
            }
            if (connection.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = connection.PublicId, reason = "already-deleted" });
            }

            if (await TechnicalConfigurationModelCommand.HasPendingAsync(_db, nameof(TechnicalConnection), connection.Id,
                null, ct, includeDeletion: false))
                return UseCaseResponse.Conflict("La Conexión Técnica tiene un cambio de definición pendiente o fallido.");

            var pendingTaskId = await PendingDeletionTaskIdAsync(ModelActionExecutionPolicies.TechnicalConnectionEntityType, connection.Id, ct);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(connection.PublicId, nameof(TechnicalConnection), pendingTaskId.Value);
            }
            var blockingResponse = await ValidateTechnicalConnectionDeleteBlockersAsync(connection, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode);
            var parameterIds = await ActiveTechnicalConnectionParameterIdsAsync(connection.Id, ct);
            var before = Snapshot(connection, parameterIds, false);
            var after = before with { IsDeleted = true, OwnedParametersDeleted = true };
            var prepared = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.TechnicalConnectionEntityType,
                    connection.Id,
                    ExecutionQueueTypes.TechnicalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Conexión Técnica",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false),
                ct);
            var response = await CaptureDeletionCheckpointAsync<TechnicalConnection>(prepared, connection.Id, ct);
            if ((int)response.Status < 400)
                await _audit.WriteCapturedOperationReasonAsync("RequestTechnicalConnectionDeletion", nameof(TechnicalConnection), connection.PublicId,
                    before, after, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct);
            return response;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteTechnicalConnectionAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? reason = null,
        OperationReasonRequirements? requirements = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var checkpoint = await ReadDeletionCheckpointAsync(executionQueueItemId, nameof(TechnicalConnection), internalId,
                ExecutionQueueTypes.TechnicalCatalogLifecycle, ct);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = true, executionQueueItemId });
            var connection = publicId.HasValue
                ? await _db.TechnicalConnections.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.TechnicalConnections.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (connection is null)
            {
                return UseCaseResponse.NotFound("No se encontró la Conexión Técnica.");
            }
            if (connection.IsDeleted)
            {
                if (checkpoint is not null) throw new InvalidOperationException("La Conexión Técnica fue dada de baja fuera de la propuesta aprobada.");
                return UseCaseResponse.Ok(new { deleted = false, id = connection.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            if (!executionQueueItemId.HasValue)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(TechnicalConnection), connection.Id, ct);

            if (await TechnicalConfigurationModelCommand.HasPendingAsync(_db, nameof(TechnicalConnection), connection.Id,
                executionQueueItemId, ct, includeDeletion: false))
                return UseCaseResponse.Conflict("La Conexión Técnica tiene un cambio de definición pendiente o fallido.");

            var blockingResponse = await ValidateTechnicalConnectionDeleteBlockersAsync(connection, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }
            if (requirements is not null)
                reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode);
            var parameters = await _db.TechnicalConnectionParameters.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.TechnicalConnectionId == connection.Id)
                .OrderBy(x => x.Id)
                .ToListAsync(ct);
            var oldValues = Snapshot(connection, parameters.Select(x => x.Id).ToArray(), false);
            if (checkpoint is not null)
                await RequireDeletionStateAsync<TechnicalConnection>(checkpoint, executionQueueItemId!.Value, connection.Id,
                    JsonSerializer.Serialize(oldValues), JsonSerializer.Serialize(oldValues with { IsDeleted = true, OwnedParametersDeleted = true }), ct);
            var deletedAt = DateTimeOffset.UtcNow;
            connection.IsDeleted = true;
            connection.DeletedAt = deletedAt;
            connection.UpdatedAt = deletedAt;
            foreach (var parameter in parameters)
            {
                parameter.IsDeleted = true;
                parameter.DeletedAt = deletedAt;
                parameter.UpdatedAt = deletedAt;
            }
            await _db.SaveChangesAsync(ct);
            await WriteAuditAsync(
                "Delete",
                connection.PublicId,
                nameof(TechnicalConnection),
                oldValues,
                new { snapshot = Snapshot(connection, parameters.Select(x => x.Id).ToArray(), true), executionQueueItemId },
                "Se eliminaron lógicamente la Conexión Técnica y sus parámetros propios, sin eliminar los Conectores.",
                ct);
            if (requirements is not null)
                await _audit.WriteCapturedOperationReasonAsync("DeleteTechnicalConnection", nameof(TechnicalConnection), connection.PublicId,
                    oldValues, Snapshot(connection, parameters.Select(x => x.Id).ToArray(), true), reason ?? string.Empty,
                    requirements.EffectiveMode == OperationReasonMode.Required, ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await FormalCatalogNotice.CaptureAsync(_db, connection, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null, await CatalogResponsibilityNotice.ReadAsync(_db, connection, ct), ct));
            return UseCaseResponse.Ok(new { deleted = true, id = connection.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> PrepareGovernedConnectorDeleteAsync(
        Guid id,
        string? reason,
        OperationReasonRequirements requirements,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var connector = await _db.Connectors.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (connector is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Conector.");
            }
            if (connector.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = connector.PublicId, reason = "already-deleted" });
            }

            if (await TechnicalConfigurationModelCommand.HasPendingAsync(_db, nameof(Connector), connector.Id,
                null, ct, includeDeletion: false))
                return UseCaseResponse.Conflict("El Conector tiene un cambio de definición pendiente o fallido.");

            var pendingTaskId = await PendingDeletionTaskIdAsync(
                ModelActionExecutionPolicies.ConnectorEntityType,
                connector.Id,
                ct);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(connector.PublicId, nameof(Connector), pendingTaskId.Value);
            }

            var blockingResponse = await ValidateConnectorDeleteBlockersAsync(connector, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode);
            var operationConfigurationIds = await ActiveConnectorOperationConfigurationIdsAsync(connector.Id, ct);
            var before = Snapshot(connector, operationConfigurationIds, false);
            var after = before with
            {
                IsDeleted = true,
                OwnedConfigurationsDeleted = true
            };
            var prepared = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.ConnectorEntityType,
                    connector.Id,
                    ExecutionQueueTypes.TechnicalCatalogLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Conector",
                    reason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false),
                ct);
            var response = await CaptureDeletionCheckpointAsync<Connector>(prepared, connector.Id, ct);
            if ((int)response.Status < 400)
                await _audit.WriteCapturedOperationReasonAsync("RequestConnectorDeletion", nameof(Connector), connector.PublicId,
                    before, after, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct);
            return response;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteConnectorAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken,
        string? reason = null,
        OperationReasonRequirements? requirements = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var checkpoint = await ReadDeletionCheckpointAsync(executionQueueItemId, nameof(Connector), internalId,
                ExecutionQueueTypes.TechnicalCatalogLifecycle, ct);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = true, executionQueueItemId });
            var connector = publicId.HasValue
                ? await _db.Connectors.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.Connectors.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (connector is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Conector.");
            }
            if (connector.IsDeleted)
            {
                if (checkpoint is not null) throw new InvalidOperationException("El Conector fue dado de baja fuera de la propuesta aprobada.");
                return UseCaseResponse.Ok(new { deleted = false, id = connector.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            if (!executionQueueItemId.HasValue)
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(Connector), connector.Id, ct);
            if (await TechnicalConfigurationModelCommand.HasPendingAsync(_db, nameof(Connector), connector.Id,
                executionQueueItemId, ct, includeDeletion: false))
                return UseCaseResponse.Conflict("El Conector tiene un cambio de definición pendiente o fallido.");

            var blockingResponse = await ValidateConnectorDeleteBlockersAsync(connector, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            if (requirements is not null)
                reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode);
            var operationConfigurations = await _db.ConnectorOperationConfigurations.IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.ConnectorId == connector.Id)
                .OrderBy(x => x.Id)
                .ToListAsync(ct);
            var oldValues = Snapshot(
                connector,
                operationConfigurations.Select(x => x.Id).ToArray(),
                false);
            if (checkpoint is not null)
                await RequireDeletionStateAsync<Connector>(checkpoint, executionQueueItemId!.Value, connector.Id,
                    JsonSerializer.Serialize(oldValues), JsonSerializer.Serialize(oldValues with { IsDeleted = true, OwnedConfigurationsDeleted = true }), ct);

            var deletedAt = DateTimeOffset.UtcNow;
            connector.IsDeleted = true;
            connector.DeletedAt = deletedAt;
            connector.UpdatedAt = deletedAt;
            foreach (var operationConfiguration in operationConfigurations)
            {
                operationConfiguration.IsDeleted = true;
                operationConfiguration.DeletedAt = deletedAt;
                operationConfiguration.UpdatedAt = deletedAt;
            }
            await _db.SaveChangesAsync(ct);

            await WriteAuditAsync(
                "Delete",
                connector.PublicId,
                nameof(Connector),
                oldValues,
                new
                {
                    snapshot = Snapshot(
                        connector,
                        operationConfigurations.Select(x => x.Id).ToArray(),
                        true),
                    executionQueueItemId
                },
                "Se eliminaron lógicamente el Conector y sus configuraciones operativas propias, sin alterar la Conexión Técnica compartida.",
                ct);
            if (requirements is not null)
                await _audit.WriteCapturedOperationReasonAsync("DeleteConnector", nameof(Connector), connector.PublicId,
                    oldValues, Snapshot(connector, operationConfigurations.Select(x => x.Id).ToArray(), true), reason ?? string.Empty,
                    requirements.EffectiveMode == OperationReasonMode.Required, ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            await FormalCatalogNotice.CaptureAsync(_db, connector, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, null, await CatalogResponsibilityNotice.ReadAsync(_db, connector, ct), ct));
            return UseCaseResponse.Ok(new { deleted = true, id = connector.PublicId, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> PrepareGovernedTechnicalRoleDeleteAsync(
        Guid id,
        CancellationToken cancellationToken,
        string? operationReason
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var role = await _db.TechnicalRoles.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (role is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Rol Técnico.");
            }
            if (role.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = role.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingDeletionTaskIdAsync(
                ModelActionExecutionPolicies.TechnicalRoleEntityType,
                role.Id,
                ct);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(role.PublicId, ModelActionExecutionPolicies.TechnicalRoleEntityType, pendingTaskId.Value);
            }

            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(TechnicalRole), role.Id, ct))
                return UseCaseResponse.Conflict("El Rol Técnico tiene un cambio pendiente o fallido. Resuelva esa tarea antes de eliminarlo.");

            var blockingResponse = await ValidateTechnicalRoleDeleteBlockersAsync(role, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var population = await _population.GetForTechnicalRoleByInternalIdAsync(role.Id, ct);
            var model = await _technicalModels.GetTechnicalRoleAsync(role.PublicId, ct)
                ?? throw new InvalidOperationException("No se pudo leer el modelo completo del Rol Técnico para su baja.");
            var before = AccessChangeSnapshotJson.Serialize(model);
            var after = AccessChangeSnapshotJson.Serialize(model, isDeleted: true);
            var resources = role.TechnicalAccessResourceId.HasValue
                ? new[]
                {
                    new AccessChangeExecutionResource(
                        $"technical-resource:{role.ConnectorId:D20}:{role.TechnicalAccessResourceId.Value:D20}",
                        $"el Recurso Técnico #{role.TechnicalAccessResourceId.Value} del Conector #{role.ConnectorId}")
                }
                : null;
            var prepared = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.TechnicalRoleEntityType,
                    role.Id,
                    ExecutionQueueTypes.RoleModelApplication,
                    ExecutionOperationTypes.Delete,
                    $"Eliminar Rol Técnico '{role.Name}'",
                    operationReason,
                    before,
                    after,
                    population?.PersonIds ?? Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    Resources: resources),
                ct);
            var result = await CaptureDeletionCheckpointAsync<TechnicalRole>(prepared, role.Id, ct);
            if (result.Status is UseCaseHttpStatus.Created or UseCaseHttpStatus.Ok)
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(TechnicalRole), ExecutionOperationTypes.Delete)], false, ct);
                await _audit.WriteCapturedOperationReasonAsync("RequestTechnicalRoleDeletion", nameof(TechnicalRole), role.PublicId,
                    model, new { Deleted = true }, operationReason?.Trim() ?? string.Empty,
                    requirements.EffectiveMode == OperationReasonMode.Required, ct);
            }
            return result;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteTechnicalRoleAsync(
        long internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var checkpoint = await ReadDeletionCheckpointAsync(executionQueueItemId, nameof(TechnicalRole), internalId,
                ExecutionQueueTypes.RoleModelApplication, ct);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = true, executionQueueItemId });
            var role = await _db.TechnicalRoles.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == internalId, ct);
            if (role is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Rol Técnico.");
            }
            if (role.IsDeleted)
            {
                if (checkpoint is not null) throw new InvalidOperationException("El Rol Técnico fue dado de baja fuera de la propuesta aprobada.");
                return UseCaseResponse.Ok(new { deleted = false, id = role.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blockingResponse = await ValidateTechnicalRoleDeleteBlockersAsync(role, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var technicalPlatformId = await TechnicalRolePlatformIdAsync(role.ConnectorId, ct);
            var oldValues = Snapshot(role, technicalPlatformId, false);
            var noticeModel = await _technicalModels.GetTechnicalRoleAsync(role.PublicId, ct)
                ?? throw new InvalidOperationException("No se pudo recuperar el Rol Técnico antes de su baja.");
            var noticeRecipients = await TechnicalCatalogNotice.RecipientsAsync(_db, TechnicalCatalogNotice.RoleDestinations(noticeModel), ct);
            if (checkpoint is not null)
            {
                var model = await _technicalModels.GetTechnicalRoleAsync(role.PublicId, ct)
                    ?? throw new InvalidOperationException("No se pudo revalidar el Rol Técnico aprobado para su baja.");
                await RequireDeletionStateAsync<TechnicalRole>(checkpoint, executionQueueItemId!.Value, role.Id,
                    AccessChangeSnapshotJson.Serialize(model), AccessChangeSnapshotJson.Serialize(model, isDeleted: true), ct);
            }
            _db.TechnicalRoles.Remove(role);
            var resourceDeleted = await SoftDeleteTechnicalAccessResourceIfUnreferencedAsync(
                role.TechnicalAccessResourceId,
                excludedTechnicalRoleId: role.Id,
                excludedTechnicalPermissionId: null,
                ct);
            await _db.SaveChangesAsync(ct);
            await WriteTechnicalDeletionAuditAsync(
                "Delete",
                role.PublicId,
                nameof(TechnicalRole),
                oldValues,
                new { snapshot = Snapshot(role, technicalPlatformId, resourceDeleted), executionQueueItemId },
                resourceDeleted
                    ? "Se eliminaron lógicamente el Rol Técnico y su Recurso Técnico, porque éste dejó de tener propietarios vivos."
                    : "Se eliminó lógicamente el Rol Técnico; su Recurso Técnico compartido o jerárquicamente necesario se conservó.",
                executionQueueItemId, ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            if (_db.ApplicationDefinitionExecution is not { Applying: true })
                await FormalCatalogNotice.CaptureAsync(_db, role, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId,
                    contextualRecipients: noticeRecipients);
            return UseCaseResponse.Ok(new { deleted = true, id = role.PublicId, technicalAccessResourceDeleted = resourceDeleted, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> PrepareGovernedTechnicalPermissionDeleteAsync(
        Guid id,
        CancellationToken cancellationToken,
        string? operationReason
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var permission = await _db.TechnicalPermissions.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (permission is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Permiso Técnico.");
            }
            if (permission.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = permission.PublicId, reason = "already-deleted" });
            }

            var pendingTaskId = await PendingDeletionTaskIdAsync(
                ModelActionExecutionPolicies.TechnicalPermissionEntityType,
                permission.Id,
                ct);
            if (pendingTaskId.HasValue)
            {
                return PendingDelete(permission.PublicId, ModelActionExecutionPolicies.TechnicalPermissionEntityType, pendingTaskId.Value);
            }

            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(TechnicalPermission), permission.Id, ct))
                return UseCaseResponse.Conflict("El Permiso Técnico tiene un cambio pendiente o fallido. Resuelva esa tarea antes de eliminarlo.");

            var blockingResponse = await ValidateTechnicalPermissionDeleteBlockersAsync(permission, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var population = await _population.GetForTechnicalPermissionByInternalIdAsync(permission.Id, ct);
            var model = await _technicalModels.GetTechnicalPermissionAsync(permission.PublicId, ct)
                ?? throw new InvalidOperationException("No se pudo leer el modelo completo del Permiso Técnico para su baja.");
            var before = AccessChangeSnapshotJson.Serialize(model);
            var after = AccessChangeSnapshotJson.Serialize(model, isDeleted: true);
            var prepared = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.TechnicalPermissionEntityType,
                    permission.Id,
                    ExecutionQueueTypes.PermissionModelApplication,
                    ExecutionOperationTypes.Delete,
                    $"Eliminar Permiso Técnico '{permission.Name}'",
                    operationReason,
                    before,
                    after,
                    population?.PersonIds ?? Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    Resources: new[]
                    {
                        new AccessChangeExecutionResource(
                            $"technical-resource:{permission.ConnectorId:D20}:{permission.TechnicalAccessResourceId:D20}",
                            $"el Recurso Técnico #{permission.TechnicalAccessResourceId} del Conector #{permission.ConnectorId}")
                    }),
                ct);
            var result = await CaptureDeletionCheckpointAsync<TechnicalPermission>(prepared, permission.Id, ct);
            if (result.Status is UseCaseHttpStatus.Created or UseCaseHttpStatus.Ok)
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(TechnicalPermission), ExecutionOperationTypes.Delete)], false, ct);
                await _audit.WriteCapturedOperationReasonAsync("RequestTechnicalPermissionDeletion", nameof(TechnicalPermission), permission.PublicId,
                    model, new { Deleted = true }, operationReason?.Trim() ?? string.Empty,
                    requirements.EffectiveMode == OperationReasonMode.Required, ct);
            }
            return result;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteTechnicalPermissionAsync(
        long internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var checkpoint = await ReadDeletionCheckpointAsync(executionQueueItemId, nameof(TechnicalPermission), internalId,
                ExecutionQueueTypes.PermissionModelApplication, ct);
            if (checkpoint?.Applied == true) return UseCaseResponse.Ok(new { deleted = true, executionQueueItemId });
            var permission = await _db.TechnicalPermissions.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == internalId, ct);
            if (permission is null)
            {
                return UseCaseResponse.NotFound("No se encontró el Permiso Técnico.");
            }
            if (permission.IsDeleted)
            {
                if (checkpoint is not null) throw new InvalidOperationException("El Permiso Técnico fue dado de baja fuera de la propuesta aprobada.");
                return UseCaseResponse.Ok(new { deleted = false, id = permission.PublicId, executionQueueItemId, reason = "already-deleted" });
            }

            var blockingResponse = await ValidateTechnicalPermissionDeleteBlockersAsync(permission, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var oldValues = Snapshot(permission, false);
            var noticeApplicationId = await _db.BusinessApplications.IgnoreQueryFilters().Where(row => row.Id == permission.BusinessApplicationId)
                .Select(row => row.PublicId).SingleAsync(ct);
            var noticeConnectorId = await _db.Connectors.IgnoreQueryFilters().Where(row => row.Id == permission.ConnectorId)
                .Select(row => row.PublicId).SingleAsync(ct);
            var noticeRecipients = await TechnicalCatalogNotice.RecipientsAsync(_db, [(noticeApplicationId, noticeConnectorId)], ct);
            if (checkpoint is not null)
            {
                var model = await _technicalModels.GetTechnicalPermissionAsync(permission.PublicId, ct)
                    ?? throw new InvalidOperationException("No se pudo revalidar el Permiso Técnico aprobado para su baja.");
                await RequireDeletionStateAsync<TechnicalPermission>(checkpoint, executionQueueItemId!.Value, permission.Id,
                    AccessChangeSnapshotJson.Serialize(model), AccessChangeSnapshotJson.Serialize(model, isDeleted: true), ct);
            }
            _db.TechnicalPermissions.Remove(permission);
            var resourceDeleted = await SoftDeleteTechnicalAccessResourceIfUnreferencedAsync(
                permission.TechnicalAccessResourceId,
                excludedTechnicalRoleId: null,
                excludedTechnicalPermissionId: permission.Id,
                ct);
            await _db.SaveChangesAsync(ct);
            await WriteTechnicalDeletionAuditAsync(
                "Delete",
                permission.PublicId,
                nameof(TechnicalPermission),
                oldValues,
                new { snapshot = Snapshot(permission, resourceDeleted), executionQueueItemId },
                resourceDeleted
                    ? "Se eliminaron lógicamente el Permiso Técnico y su Recurso Técnico, porque éste dejó de tener propietarios vivos."
                    : "Se eliminó lógicamente el Permiso Técnico; su Recurso Técnico compartido o jerárquicamente necesario se conservó.",
                executionQueueItemId, ct);
            if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
            if (_db.ApplicationDefinitionExecution is not { Applying: true })
                await FormalCatalogNotice.CaptureAsync(_db, permission, [ExecutionOperationTypes.Delete], [], ct, executionQueueItemId,
                    contextualRecipients: noticeRecipients);
            return UseCaseResponse.Ok(new { deleted = true, id = permission.PublicId, technicalAccessResourceDeleted = resourceDeleted, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateTechnicalPlatformDeleteBlockersAsync(
        TechnicalPlatform platform,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        await AddBlockerAsync<Account>(blockers, nameof(Account.TechnicalPlatformId), x => x.TechnicalPlatformId == platform.Id, cancellationToken);
        await AddBlockerAsync<TechnicalConnection>(blockers, nameof(TechnicalConnection.TechnicalPlatformId), x => x.TechnicalPlatformId == platform.Id, cancellationToken);
        await AddBlockerAsync<AccessGovernancePolicy>(blockers, nameof(AccessGovernancePolicy.TechnicalPlatformId), x => x.TechnicalPlatformId == platform.Id, cancellationToken);
        await AddBlockerAsync<MatrixTemplate>(blockers, nameof(MatrixTemplate.TechnicalPlatformId), x => x.TechnicalPlatformId == platform.Id, cancellationToken);
        await AddBlockerAsync<SecurityMatrix>(blockers, nameof(SecurityMatrix.TechnicalPlatformId), x => x.TechnicalPlatformId == platform.Id, cancellationToken);
        await AddIdsBlockerAsync(
            blockers,
            nameof(SecurityMatrixRow),
            nameof(SecurityMatrixRow.TechnicalPlatformId),
            SecurityMatrixRowLifecycleQuery.Operational(_db)
                .Where(x => x.TechnicalPlatformId == platform.Id)
                .Select(x => x.Id),
            cancellationToken);
        await AddBlockerAsync<SoDRule>(blockers, nameof(SoDRule.TechnicalPlatformId), x => x.TechnicalPlatformId == platform.Id, cancellationToken);
        return blockers.Count == 0
            ? null
            : Blocked(
                "technical-platform-has-direct-dependencies",
                nameof(TechnicalPlatform),
                blockers,
                "La Plataforma Técnica tiene dependencias operativas no eliminadas que deben resolverse antes de eliminarla.");
    }

    private async Task<UseCaseResponse?> ValidateBusinessApplicationDeleteBlockersAsync(
        BusinessApplication application,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        await AddBlockerAsync<BusinessApplicationConnector>(blockers, nameof(BusinessApplicationConnector.BusinessApplicationId), x => x.BusinessApplicationId == application.Id, cancellationToken);
        await AddBlockerAsync<TechnicalAccessResource>(blockers, nameof(TechnicalAccessResource.BusinessApplicationId), x => x.BusinessApplicationId == application.Id, cancellationToken);
        await AddBlockerAsync<TechnicalPermission>(blockers, nameof(TechnicalPermission.BusinessApplicationId), x => x.BusinessApplicationId == application.Id, cancellationToken);
        await AddBlockerAsync<TechnicalRole>(blockers, nameof(TechnicalRole.BusinessApplicationId), x => x.BusinessApplicationId == application.Id, cancellationToken);
        await AddBlockerAsync<AccessGovernancePolicy>(blockers, nameof(AccessGovernancePolicy.BusinessApplicationId), x => x.BusinessApplicationId == application.Id, cancellationToken);
        await AddBlockerAsync<MatrixTemplate>(blockers, nameof(MatrixTemplate.BusinessApplicationId), x => x.BusinessApplicationId == application.Id, cancellationToken);
        await AddBlockerAsync<SecurityMatrix>(blockers, nameof(SecurityMatrix.BusinessApplicationId), x => x.BusinessApplicationId == application.Id, cancellationToken);
        await AddIdsBlockerAsync(
            blockers,
            nameof(SecurityMatrixRow),
            nameof(SecurityMatrixRow.BusinessApplicationId),
            SecurityMatrixRowLifecycleQuery.Operational(_db)
                .Where(x => x.BusinessApplicationId == application.Id)
                .Select(x => x.Id),
            cancellationToken);
        await AddBlockerAsync<SoDRule>(blockers, nameof(SoDRule.BusinessApplicationId), x => x.BusinessApplicationId == application.Id, cancellationToken);
        var dependencies = string.Join("; ", blockers.Select(blocker =>
        {
            var label = blocker.Entity switch
            {
                nameof(BusinessApplicationConnector) => "Conectores asociados",
                nameof(TechnicalAccessResource) => "Recursos Técnicos propios",
                nameof(TechnicalPermission) => "Permisos Técnicos",
                nameof(TechnicalRole) => "Roles Técnicos",
                nameof(AccessGovernancePolicy) => "Políticas de gobierno",
                nameof(MatrixTemplate) => "Plantillas de matrices",
                nameof(SecurityMatrix) => "Matrices de seguridad",
                nameof(SecurityMatrixRow) => "Filas operativas de matrices",
                nameof(SoDRule) => "Reglas SoD",
                _ => "Otras dependencias"
            };
            return $"{label}: {blocker.Count}";
        }));
        return blockers.Count == 0
            ? null
            : Blocked(
                "business-application-has-direct-dependencies",
                nameof(BusinessApplication),
                blockers,
                $"No se puede eliminar la Aplicación «{application.Name}» porque tiene dependencias sin eliminar: {dependencies}. "
                + "Antes de eliminarla, desasocie sus Conectores y elimine los Roles y Permisos Técnicos que la referencian. "
                + "Resuelva también las otras dependencias indicadas. Desactivarlas no alcanza; deben desasociarse o eliminarse según corresponda.");
    }

    internal async Task<UseCaseResponse?> ValidateBusinessApplicationConnectorDeleteBlockersAsync(
        BusinessApplicationConnector link,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        await AddBlockerAsync<ApplicationConnectorAccountRecipient>(
            blockers,
            nameof(ApplicationConnectorAccountRecipient.BusinessApplicationConnectorId),
            x => x.BusinessApplicationConnectorId == link.Id,
            cancellationToken);
        await AddBlockerAsync<TechnicalRole>(
            blockers,
            $"{nameof(TechnicalRole.BusinessApplicationId)}+{nameof(TechnicalRole.ConnectorId)}",
            x => x.BusinessApplicationId == link.BusinessApplicationId
                 && x.ConnectorId == link.ConnectorId,
            cancellationToken);
        await AddBlockerAsync<TechnicalPermission>(
            blockers,
            $"{nameof(TechnicalPermission.BusinessApplicationId)}+{nameof(TechnicalPermission.ConnectorId)}",
            x => x.BusinessApplicationId == link.BusinessApplicationId
                 && x.ConnectorId == link.ConnectorId,
            cancellationToken);

        return blockers.Count == 0
            ? null
            : Blocked(
                "business-application-connector-has-operational-dependencies",
                nameof(BusinessApplicationConnector),
                blockers,
                "El vínculo entre la Aplicación y el Conector tiene Cuentas receptoras, Roles Técnicos o Permisos Técnicos no eliminados. Retire esas dependencias antes de eliminarlo.");
    }

    private async Task<UseCaseResponse?> ValidateTechnicalConnectionDeleteBlockersAsync(
        TechnicalConnection connection,
        CancellationToken cancellationToken
    )
    {
        if (await SATAxis.Infrastructure.Services.ExternalDirectoryConfiguration.IsSelectedAsync(_db, connection.PublicId, cancellationToken))
            return UseCaseResponse.Conflict(SATAxis.Infrastructure.Services.ExternalDirectoryConfiguration.SelectedConnectionMessage);
        var blockers = new List<LifecycleBlocker>();
        await AddBlockerAsync<Connector>(blockers, nameof(Connector.TechnicalConnectionId), x => x.TechnicalConnectionId == connection.Id, cancellationToken);
        await AddBlockerAsync<AccountTechnicalConnection>(blockers, nameof(AccountTechnicalConnection.TechnicalConnectionId), x => x.TechnicalConnectionId == connection.Id, cancellationToken);
        await AddBlockerAsync<TechnicalAccessResource>(blockers, nameof(TechnicalAccessResource.TechnicalConnectionId), x => x.TechnicalConnectionId == connection.Id, cancellationToken);
        await AddIdsBlockerAsync(
            blockers,
            nameof(ConnectorRun),
            nameof(ConnectorRun.TechnicalConnectionId),
            _db.ConnectorRuns.AsNoTracking().IgnoreQueryFilters()
                .Where(x => x.TechnicalConnectionId == connection.Id)
                .Select(x => x.Id),
            cancellationToken);
        return blockers.Count == 0
            ? null
            : Blocked(
                "technical-connection-has-dependencies",
                nameof(TechnicalConnection),
                blockers,
                "La Conexión Técnica está utilizada por Conectores, Cuentas, Recursos Técnicos o ejecuciones históricas. Retire esas dependencias antes de eliminarla.");
    }

    private async Task<UseCaseResponse?> ValidateConnectorDeleteBlockersAsync(
        Connector connector,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        await AddBlockerAsync<BusinessApplicationConnector>(blockers, nameof(BusinessApplicationConnector.ConnectorId), x => x.ConnectorId == connector.Id, cancellationToken);
        await AddBlockerAsync<AccountTechnicalConnection>(blockers, nameof(AccountTechnicalConnection.ConnectorId), x => x.ConnectorId == connector.Id, cancellationToken);
        await AddBlockerAsync<TechnicalRole>(blockers, nameof(TechnicalRole.ConnectorId), x => x.ConnectorId == connector.Id, cancellationToken);
        await AddBlockerAsync<TechnicalPermission>(blockers, nameof(TechnicalPermission.ConnectorId), x => x.ConnectorId == connector.Id, cancellationToken);
        await AddBlockerAsync<AccessGovernancePolicy>(blockers, nameof(AccessGovernancePolicy.ConnectorId), x => x.ConnectorId == connector.Id, cancellationToken);
        await AddBlockerAsync<AccessRemediationTask>(
            blockers,
            nameof(AccessRemediationTask.ConnectorId),
            x => x.ConnectorId == connector.Id
                 && (x.Status == AccessRemediationStatuses.Created
                     || x.Status == AccessRemediationStatuses.PendingApproval
                     || x.Status == AccessRemediationStatuses.Approved
                     || x.Status == AccessRemediationStatuses.PendingExecution
                     || x.Status == AccessRemediationStatuses.Running
                     || x.Status == AccessRemediationStatuses.VerificationPending),
            cancellationToken);
        await AddBlockerAsync<ConnectorRun>(
            blockers,
            nameof(ConnectorRun.ConnectorId),
            x => x.ConnectorId == connector.Id
                 && (x.Status == ConnectorRunStatuses.Pending || x.Status == ConnectorRunStatuses.Running),
            cancellationToken);

        return blockers.Count == 0
            ? null
            : Blocked(
                "connector-has-operational-dependencies",
                nameof(Connector),
                blockers,
                "El Conector tiene relaciones operativas o ejecuciones en curso. Retire o finalice esas dependencias antes de eliminarlo.");
    }

    private async Task<UseCaseResponse?> ValidateTechnicalRoleDeleteBlockersAsync(
        TechnicalRole role,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        await AddBlockerAsync<LaborRoleTechnicalRoleRequirement>(
            blockers,
            nameof(LaborRoleTechnicalRoleRequirement.TechnicalRoleId),
            x => x.TechnicalRoleId == role.Id && x.LaborRole != null && !x.LaborRole.IsDeleted,
            cancellationToken);
        await AddBlockerAsync<AccessGovernancePolicy>(
            blockers,
            nameof(AccessGovernancePolicy.TechnicalRoleId),
            x => x.TechnicalRoleId == role.Id,
            cancellationToken);
        await AddBlockerAsync<SoDRule>(
            blockers,
            nameof(SoDRule.FirstTechnicalRoleId),
            x => x.FirstTechnicalRoleId == role.Id,
            cancellationToken);
        await AddBlockerAsync<SoDRule>(
            blockers,
            nameof(SoDRule.SecondTechnicalRoleId),
            x => x.SecondTechnicalRoleId == role.Id,
            cancellationToken);

        var liveReceivingRoleCompositions =
            from composition in _db.Set<TechnicalRoleComposition>().AsNoTracking().IgnoreQueryFilters()
            join receivingRole in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                on composition.ReceivingTechnicalRoleId equals receivingRole.Id
            where !receivingRole.IsDeleted
                  && composition.ContributingTechnicalRoleId == role.Id
            select composition.Id;
        await AddIdsBlockerAsync(
            blockers,
            nameof(TechnicalRoleComposition),
            nameof(TechnicalRoleComposition.ContributingTechnicalRoleId),
            liveReceivingRoleCompositions,
            cancellationToken);

        var agileConfigurationLinks =
            from link in _db.Set<AgileStructureRoleTechnicalRole>().AsNoTracking()
            join configuration in _db.Set<AgileStructureRoleConfiguration>().AsNoTracking().IgnoreQueryFilters()
                on link.AgileStructureRoleConfigurationId equals configuration.Id
            where !configuration.IsDeleted && link.TechnicalRoleId == role.Id
            select link.Id;
        await AddIdsBlockerAsync(
            blockers,
            nameof(AgileStructureRoleTechnicalRole),
            nameof(AgileStructureRoleTechnicalRole.TechnicalRoleId),
            agileConfigurationLinks,
            cancellationToken);

        return blockers.Count == 0
            ? null
            : Blocked(
                "technical-role-has-model-dependencies",
                nameof(TechnicalRole),
                blockers,
                "El Rol Técnico participa en modelos funcionales o de gobierno no eliminados. Quite esas referencias antes de eliminarlo.");
    }

    private async Task<UseCaseResponse?> ValidateTechnicalPermissionDeleteBlockersAsync(
        TechnicalPermission permission,
        CancellationToken cancellationToken
    )
    {
        var blockers = new List<LifecycleBlocker>();
        await AddBlockerAsync<LaborRoleTechnicalPermissionRequirement>(
            blockers,
            nameof(LaborRoleTechnicalPermissionRequirement.TechnicalPermissionId),
            x => x.TechnicalPermissionId == permission.Id && x.LaborRole != null && !x.LaborRole.IsDeleted,
            cancellationToken);
        await AddBlockerAsync<AccessGovernancePolicy>(
            blockers,
            nameof(AccessGovernancePolicy.TechnicalPermissionId),
            x => x.TechnicalPermissionId == permission.Id,
            cancellationToken);
        await AddBlockerAsync<SoDRule>(
            blockers,
            nameof(SoDRule.FirstTechnicalPermissionId),
            x => x.FirstTechnicalPermissionId == permission.Id,
            cancellationToken);
        await AddBlockerAsync<SoDRule>(
            blockers,
            nameof(SoDRule.SecondTechnicalPermissionId),
            x => x.SecondTechnicalPermissionId == permission.Id,
            cancellationToken);

        var liveRoleLinks =
            from link in _db.Set<TechnicalRolePermission>().AsNoTracking().IgnoreQueryFilters()
            join role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                on link.TechnicalRoleId equals role.Id
            where !role.IsDeleted
                  && link.TechnicalPermissionId == permission.Id
            select link.Id;
        await AddIdsBlockerAsync(
            blockers,
            nameof(TechnicalRolePermission),
            nameof(TechnicalRolePermission.TechnicalPermissionId),
            liveRoleLinks,
            cancellationToken);

        var agileConfigurationLinks =
            from link in _db.Set<AgileStructureRoleTechnicalPermission>().AsNoTracking()
            join configuration in _db.Set<AgileStructureRoleConfiguration>().AsNoTracking().IgnoreQueryFilters()
                on link.AgileStructureRoleConfigurationId equals configuration.Id
            where !configuration.IsDeleted && link.TechnicalPermissionId == permission.Id
            select link.Id;
        await AddIdsBlockerAsync(
            blockers,
            nameof(AgileStructureRoleTechnicalPermission),
            nameof(AgileStructureRoleTechnicalPermission.TechnicalPermissionId),
            agileConfigurationLinks,
            cancellationToken);

        return blockers.Count == 0
            ? null
            : Blocked(
                "technical-permission-has-model-dependencies",
                nameof(TechnicalPermission),
                blockers,
                "El Permiso Técnico participa en modelos funcionales o de gobierno no eliminados. Quite esas referencias antes de eliminarlo.");
    }

    private async Task<bool> WouldDeleteTechnicalAccessResourceAsync(
        long? technicalAccessResourceId,
        long? excludedTechnicalRoleId,
        long? excludedTechnicalPermissionId,
        CancellationToken cancellationToken
    )
    {
        if (!technicalAccessResourceId.HasValue)
        {
            return false;
        }
        var resource = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .FirstOrDefaultAsync(x => x.Id == technicalAccessResourceId.Value, cancellationToken);
        if (resource is null || resource.IsDeleted)
        {
            return false;
        }

        var hasRoleOwner = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.TechnicalAccessResourceId == resource.Id
                           && (!excludedTechnicalRoleId.HasValue || x.Id != excludedTechnicalRoleId.Value), cancellationToken);
        if (hasRoleOwner)
        {
            return false;
        }
        var hasPermissionOwner = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted
                           && x.TechnicalAccessResourceId == resource.Id
                           && (!excludedTechnicalPermissionId.HasValue || x.Id != excludedTechnicalPermissionId.Value), cancellationToken);
        if (hasPermissionOwner)
        {
            return false;
        }
        var hasLiveChild = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .AnyAsync(x => !x.IsDeleted && x.ParentTechnicalAccessResourceId == resource.Id, cancellationToken);
        return !hasLiveChild;
    }

    private async Task<bool> SoftDeleteTechnicalAccessResourceIfUnreferencedAsync(
        long? technicalAccessResourceId,
        long? excludedTechnicalRoleId,
        long? excludedTechnicalPermissionId,
        CancellationToken cancellationToken
    )
    {
        if (!await WouldDeleteTechnicalAccessResourceAsync(
                technicalAccessResourceId,
                excludedTechnicalRoleId,
                excludedTechnicalPermissionId,
                cancellationToken))
        {
            return false;
        }

        var resource = await _db.TechnicalAccessResources.IgnoreQueryFilters()
            .FirstAsync(x => x.Id == technicalAccessResourceId!.Value && !x.IsDeleted, cancellationToken);
        _db.TechnicalAccessResources.Remove(resource);
        return true;
    }

    private async Task<UseCaseResponse?> ValidateMutationAsync<TEntity>(
        Guid publicId,
        string entityType,
        string message,
        CancellationToken cancellationToken
    )
        where TEntity : SATAxis.Domain.Common.PublicEntity
    {
        if (_db.ApplicationDefinitionExecution is not null) return null;
        var internalId = await _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == publicId && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .SingleOrDefaultAsync(cancellationToken);
        if (!internalId.HasValue)
        {
            return null;
        }
        var taskId = await PendingDeletionTaskIdAsync(entityType, internalId.Value, cancellationToken);
        return taskId.HasValue
            ? new UseCaseResponse(UseCaseHttpStatus.Conflict, new
            {
                code = "entity-delete-pending",
                entity = entityType,
                deletionTaskId = taskId,
                message
            })
            : null;
    }

    private async Task<Guid?> PendingDeletionTaskIdAsync(
        string entityType,
        long entityId,
        CancellationToken cancellationToken
    )
    {
        if (entityType == nameof(BusinessApplication))
            return await CatalogDeletionDisplayQuery.PendingJobs(_db, entityType)
                .Where(x => x.EntityId == entityId).OrderByDescending(x => x.Id)
                .Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(cancellationToken);
        if (entityType == nameof(BusinessApplicationConnector))
        {
            var local = await ModelChangeAdmissionGuard.OpenRequests(_db)
                .Where(x => x.EntityType == entityType && x.EntityId == entityId && x.OperationType == ExecutionOperationTypes.Delete)
                .OrderByDescending(x => x.Id).Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(cancellationToken);
            if (local.HasValue) return local;
        }
        return await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == entityType
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && x.EntityId == entityId
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<long[]> ActiveTechnicalConnectionParameterIdsAsync(
        long technicalConnectionId,
        CancellationToken cancellationToken
    )
    {
        return await _db.TechnicalConnectionParameters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalConnectionId == technicalConnectionId)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
    }

    private async Task<long[]> ActiveConnectorOperationConfigurationIdsAsync(
        long connectorId,
        CancellationToken cancellationToken
    )
    {
        return await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ConnectorId == connectorId)
            .OrderBy(x => x.Id)
            .Select(x => x.Id)
            .ToArrayAsync(cancellationToken);
    }

    private async Task AddBlockerAsync<TEntity>(
        ICollection<LifecycleBlocker> blockers,
        string field,
        System.Linq.Expressions.Expression<Func<TEntity, bool>> predicate,
        CancellationToken cancellationToken
    )
        where TEntity : SATAxis.Domain.Common.BaseEntity
    {
        var query = _db.Set<TEntity>().AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted)
            .Where(predicate)
            .Select(x => x.Id)
            .Distinct();
        var count = await query.CountAsync(cancellationToken);
        if (count == 0)
        {
            return;
        }
        var sampleIds = await query.OrderBy(x => x).Take(5).ToArrayAsync(cancellationToken);
        blockers.Add(new LifecycleBlocker(typeof(TEntity).Name, field, count, sampleIds));
    }

    private static async Task AddIdsBlockerAsync(
        ICollection<LifecycleBlocker> blockers,
        string entity,
        string field,
        IQueryable<long> ids,
        CancellationToken cancellationToken
    )
    {
        var query = ids.Distinct();
        var count = await query.CountAsync(cancellationToken);
        if (count == 0)
        {
            return;
        }
        var sampleIds = await query.OrderBy(x => x).Take(5).ToArrayAsync(cancellationToken);
        blockers.Add(new LifecycleBlocker(entity, field, count, sampleIds));
    }

    private static UseCaseResponse PendingDelete(
        Guid id,
        string entity,
        Guid taskId
    )
    {
        return new(UseCaseHttpStatus.Conflict, new
        {
            code = "entity-delete-pending",
            entity,
            id,
            deletionTaskId = taskId,
            message = "La entidad ya tiene una eliminación pendiente."
        });
    }

    private static UseCaseResponse Blocked(
        string code,
        string entity,
        IReadOnlyCollection<LifecycleBlocker> blockers,
        string message
    )
    {
        return new(UseCaseHttpStatus.Conflict, new { code, entity, blockers, message });
    }

    private Task WriteAuditAsync(
        string action,
        Guid publicId,
        string entityType,
        object? oldValues,
        object? newValues,
        string message,
        CancellationToken cancellationToken
    )
    {
        return _audit.WriteAsync(
            action,
            entityType,
            publicId,
            oldValues,
            newValues,
            cancellationToken: cancellationToken,
            module: "IAM",
            category: "Catálogo técnico",
            message: message);
    }

    private static TechnicalPlatformSnapshot Snapshot(
        TechnicalPlatform platform
    )
    {
        return new(
            platform.Id,
            platform.PublicId,
            platform.Code,
            platform.Name,
            platform.Type,
            platform.Description,
            platform.Criticality,
            platform.TechnicalOwnerPersonId,
            platform.FunctionalOwnerPersonId,
            platform.SecurityOwnerPersonId,
            platform.Environment,
            platform.Status,
            platform.IsDeleted);
    }

    private static BusinessApplicationSnapshot Snapshot(
        BusinessApplication application,
        IReadOnlyList<long> businessProcessLinkIds,
        bool ownedLinksDeleted
    )
    {
        return new(
            application.Id,
            application.PublicId,
            application.Code,
            application.Name,
            application.Description,
            application.Criticality,
            application.FunctionalOwnerPersonId,
            application.TechnicalOwnerPersonId,
            application.Status,
            application.CertificationFrequency,
            businessProcessLinkIds,
            application.IsDeleted,
            ownedLinksDeleted,
            application.RowVersion);
    }

    private static BusinessApplicationConnectorSnapshot Snapshot(
        BusinessApplicationConnector link,
        byte[] applicationRowVersion
    )
    {
        return new(
            link.Id,
            link.BusinessApplicationId,
            link.ConnectorId,
            link.IsDeleted,
            link.RowVersion,
            applicationRowVersion);
    }

    private static ConnectorSnapshot Snapshot(
        Connector connector,
        IReadOnlyList<long> operationConfigurationIds,
        bool ownedConfigurationsDeleted
    )
    {
        return new(
            connector.Id,
            connector.PublicId,
            connector.Code,
            connector.Name,
            connector.TechnicalConnectionId,
            connector.Status,
            connector.ReadOnlyMode,
            connector.SupportsRemediation,
            connector.Description,
            operationConfigurationIds,
            connector.IsDeleted,
            ownedConfigurationsDeleted);
    }

    private async Task<long?> TechnicalRolePlatformIdAsync(
        long? connectorId,
        CancellationToken cancellationToken
    )
    {
        if (!connectorId.HasValue) return null;
        var technicalPlatformId = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == connectorId && !x.IsDeleted)
            .Select(x => x.TechnicalConnection.TechnicalPlatformId)
            .SingleOrDefaultAsync(cancellationToken);
        return technicalPlatformId > 0
            ? technicalPlatformId
            : throw new InvalidOperationException("El Conector del Rol Técnico no tiene una Plataforma Técnica asociada.");
    }

    private static TechnicalRoleSnapshot Snapshot(
        TechnicalRole role,
        long? technicalPlatformId,
        bool technicalAccessResourceDeleted
    )
    {
        return new(
            role.Id,
            role.PublicId,
            role.Code,
            role.Name,
            role.MaterializationMode,
            role.DefaultTargetScope,
            technicalPlatformId,
            role.BusinessApplicationId,
            role.ConnectorId,
            role.TechnicalAccessResourceId,
            role.Description,
            role.Criticality,
            role.Status,
            role.IsDeleted,
            technicalAccessResourceDeleted);
    }

    private static TechnicalPermissionSnapshot Snapshot(
        TechnicalPermission permission,
        bool technicalAccessResourceDeleted
    )
    {
        return new(
            permission.Id,
            permission.PublicId,
            permission.Code,
            permission.Name,
            permission.BusinessApplicationId,
            permission.ConnectorId,
            permission.TechnicalAccessResourceId,
            permission.Action,
            permission.Description,
            permission.Criticality,
            permission.Status,
            permission.IsDeleted,
            technicalAccessResourceDeleted);
    }

    private sealed record LifecycleBlocker(
        string Entity,
        string Field,
        int Count,
        IReadOnlyList<long> SampleIds
    );

    private sealed record TechnicalPlatformSnapshot(
        long Id,
        Guid PublicId,
        string Code,
        string Name,
        string Type,
        string Description,
        string Criticality,
        long? TechnicalOwnerPersonId,
        long? FunctionalOwnerPersonId,
        long? SecurityOwnerPersonId,
        string Environment,
        string Status,
        bool IsDeleted
    );

    private sealed record BusinessApplicationSnapshot(
        long Id,
        Guid PublicId,
        string Code,
        string Name,
        string Description,
        string Criticality,
        long? FunctionalOwnerPersonId,
        long? TechnicalOwnerPersonId,
        string Status,
        string CertificationFrequency,
        IReadOnlyList<long> BusinessProcessLinkIds,
        bool IsDeleted,
        bool OwnedLinksDeleted,
        byte[] RowVersion
    );

    private sealed record BusinessApplicationConnectorSnapshot(
        long Id,
        long BusinessApplicationId,
        long ConnectorId,
        bool IsDeleted,
        byte[] RowVersion,
        byte[] ApplicationRowVersion,
        Guid? DeletionBatchId = null
    );

    private sealed record BusinessApplicationConnectorContext(
        BusinessApplicationConnector Link,
        Guid BusinessApplicationPublicId,
        Guid ConnectorPublicId,
        byte[] ApplicationRowVersion
    );

    private sealed record ConnectorSnapshot(
        long Id,
        Guid PublicId,
        string Code,
        string Name,
        long TechnicalConnectionId,
        string Status,
        bool ReadOnlyMode,
        bool SupportsRemediation,
        string Description,
        IReadOnlyList<long> OperationConfigurationIds,
        bool IsDeleted,
        bool OwnedConfigurationsDeleted
    );

    private static TechnicalConnectionSnapshot Snapshot(
        TechnicalConnection connection,
        IReadOnlyList<long> parameterIds,
        bool ownedParametersDeleted
    )
    {
        return new(
            connection.Id,
            connection.PublicId,
            connection.Code,
            connection.Name,
            connection.Type,
            connection.TechnicalPlatformId,
            connection.Status,
            connection.Description,
            parameterIds,
            connection.IsDeleted,
            ownedParametersDeleted);
    }

    private sealed record TechnicalConnectionSnapshot(
        long Id,
        Guid PublicId,
        string Code,
        string Name,
        string Type,
        long TechnicalPlatformId,
        string Status,
        string Description,
        IReadOnlyList<long> ParameterIds,
        bool IsDeleted,
        bool OwnedParametersDeleted
    );

    private sealed record TechnicalRoleSnapshot(
        long Id,
        Guid PublicId,
        string Code,
        string Name,
        string MaterializationMode,
        string DefaultTargetScope,
        long? TechnicalPlatformId,
        long? BusinessApplicationId,
        long? ConnectorId,
        long? TechnicalAccessResourceId,
        string Description,
        string Criticality,
        string Status,
        bool IsDeleted,
        bool TechnicalAccessResourceDeleted
    );

    private sealed record TechnicalPermissionSnapshot(
        long Id,
        Guid PublicId,
        string Code,
        string Name,
        long BusinessApplicationId,
        long ConnectorId,
        long TechnicalAccessResourceId,
        string Action,
        string Description,
        string Criticality,
        string Status,
        bool IsDeleted,
        bool TechnicalAccessResourceDeleted
    );

}
