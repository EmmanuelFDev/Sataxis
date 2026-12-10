using System.Data;
using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed class OrganizationUnitPositionLifecycleService
    : IOrganizationUnitPositionLifecycleService
{
    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IAccessChangeTaskApplicationService _tasks;
    private readonly IFormalOrganizationRelationshipLifecycleService _relationships;
    private readonly IResourcePermissionEvaluator? _permissions;

    public OrganizationUnitPositionLifecycleService(
        SataxisDbContext db,
        IAuditWriter audit,
        IAccessChangeTaskApplicationService tasks,
        IFormalOrganizationRelationshipLifecycleService relationships,
        IResourcePermissionEvaluator? permissions = null
    )
    {
        _db = db;
        _audit = audit;
        _tasks = tasks;
        _relationships = relationships;
        _permissions = permissions;
    }

    public Task<UseCaseResponse> CreateAsync(CreateOrganizationUnitPositionRequest request, CancellationToken cancellationToken = default)
        => new OrganizationTreeAdministrationService(_db, null!, _tasks, _audit, _permissions).AddPositionsAsync(request.OrganizationUnitId,
            [new(request.PositionId, [])], request.OperationReason, cancellationToken);

    public Task<UseCaseResponse> CreateBulkAsync(BulkCreateOrganizationUnitPositionsRequest request, CancellationToken cancellationToken = default)
        => new OrganizationTreeAdministrationService(_db, null!, _tasks, _audit, _permissions).AddPositionsAsync(request.OrganizationUnitId,
            (request.PositionIds ?? []).Select(x => new OrganizationUnitPositionDefinition(x, (request.LaborRoleIds ?? []).ToArray())).ToArray(), request.OperationReason, cancellationToken);

    public async Task<UseCaseResponse> GetLaborRolesAsync(
        Guid id,
        CancellationToken cancellationToken = default
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var pair = await _db.OrganizationUnitPositions
                .AsNoTracking()
                .Where(x => x.PublicId == id)
                .Select(x => new { x.Id, x.PublicId })
                .FirstOrDefaultAsync(ct);
            if (pair is null)
            {
                return UseCaseResponse.NotFound("No se encontró la combinación Unidad Organizativa / Posición indicada.");
            }

            return UseCaseResponse.Ok(await BuildLaborRoleModelAsync(pair.PublicId, pair.Id, ct));
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public async Task<UseCaseResponse> GetEditorSnapshotAsync(
        Guid organizationUnitId,
        CancellationToken cancellationToken = default
    )
    {
        var unit = await _db.OrganizationUnits.AsNoTracking()
            .Where(value => value.PublicId == organizationUnitId && !value.IsDeleted)
            .Select(value => new { value.Id, value.PublicId })
            .SingleOrDefaultAsync(cancellationToken);
        if (unit is null)
        {
            return UseCaseResponse.NotFound("No se encontró la Unidad Organizativa indicada.");
        }

        var pairRows = await (
                from pair in _db.OrganizationUnitPositions.AsNoTracking()
                join position in _db.Positions.AsNoTracking() on pair.PositionId equals position.Id
                where pair.OrganizationUnitId == unit.Id && !pair.IsDeleted && !position.IsDeleted
                orderby position.Name, position.Code, position.PublicId
                select new
                {
                    InternalId = pair.Id,
                    Id = pair.PublicId,
                    OrganizationUnitId = unit.PublicId,
                    PositionId = position.PublicId,
                    PositionCode = position.Code,
                    PositionName = position.Name,
                    pair.RowVersion
                })
            .ToListAsync(cancellationToken);
        if (pairRows.Count == 0)
        {
            return UseCaseResponse.Ok(new OrganizationUnitPositionEditorSnapshotResponse(
                unit.PublicId,
                Array.Empty<OrganizationUnitPositionEditorItem>()));
        }

        var pairIds = pairRows.Select(pair => pair.InternalId).ToArray();
        var pairPublicIds = pairRows.ToDictionary(pair => pair.InternalId, pair => pair.Id);
        var roleRows = await (
                from link in _db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                join laborRole in _db.LaborRoles.AsNoTracking()
                    on link.LaborRoleId equals laborRole.Id
                where pairIds.Contains(link.OrganizationUnitPositionId) && !link.IsDeleted
                orderby laborRole.Name, laborRole.Code, laborRole.PublicId
                select new
                {
                    LinkId = link.Id,
                    PairId = link.OrganizationUnitPositionId,
                    LaborRoleId = laborRole.PublicId,
                    laborRole.Code,
                    laborRole.Name,
                    link.ValidFrom,
                    link.ValidTo,
                    link.Status
                })
            .ToListAsync(cancellationToken);

        var pairGovernedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.OrganizationUnitPositionEntityType,
            pairPublicIds,
            cancellationToken);
        var rolePublicOwners = roleRows.ToDictionary(
            role => role.LinkId,
            role => pairPublicIds[role.PairId]);
        var roleGovernedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.OrganizationUnitPositionLaborRoleEntityType,
            rolePublicOwners,
            cancellationToken);

        var pendingPairRows = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted
                           && item.EntityType == ModelActionExecutionPolicies.OrganizationUnitPositionEntityType
                           && item.EntityId.HasValue
                           && pairIds.Contains(item.EntityId.Value)
                           && item.OperationType == ExecutionOperationTypes.Delete
                           && (item.Status == ExecutionQueueStatuses.Paused
                               || item.Status == ExecutionQueueStatuses.Scheduled
                               || item.Status == ExecutionQueueStatuses.Queued
                               || item.Status == ExecutionQueueStatuses.Retry
                               || item.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(item => item.Id)
            .Select(item => new { EntityId = item.EntityId!.Value, item.PublicId })
            .ToListAsync(cancellationToken);
        var pendingPairs = pendingPairRows.GroupBy(row => row.EntityId)
            .ToDictionary(group => group.Key, group => group.First().PublicId);

        var linkIds = roleRows.Select(role => role.LinkId).ToArray();
        var pendingRoleRows = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted
                           && item.EntityType == ModelActionExecutionPolicies.OrganizationUnitPositionLaborRoleEntityType
                           && item.EntityId.HasValue
                           && linkIds.Contains(item.EntityId.Value)
                           && item.OperationType == ExecutionOperationTypes.Delete
                           && (item.Status == ExecutionQueueStatuses.Paused
                               || item.Status == ExecutionQueueStatuses.Scheduled
                               || item.Status == ExecutionQueueStatuses.Queued
                               || item.Status == ExecutionQueueStatuses.Retry
                               || item.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(item => item.Id)
            .Select(item => new { EntityId = item.EntityId!.Value, item.PublicId })
            .ToListAsync(cancellationToken);
        var pendingRoles = pendingRoleRows.GroupBy(row => row.EntityId)
            .ToDictionary(group => group.Key, group => group.First().PublicId);
        var rolesByPair = roleRows.GroupBy(role => role.PairId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<OrganizationUnitPositionLaborRoleItem>)group.Select(role =>
                    new OrganizationUnitPositionLaborRoleItem(
                        role.LaborRoleId,
                        role.Code,
                        role.Name,
                        role.ValidFrom,
                        role.ValidTo,
                        role.Status,
                        pendingRoles.TryGetValue(role.LinkId, out var taskId) ? (Guid?)taskId : null,
                        roleGovernedOperations.GetValueOrDefault(role.LinkId)
                            ?? Array.Empty<GovernedOperationSummaryDto>()))
                    .ToArray());

        var items = pairRows.Select(pair => new OrganizationUnitPositionEditorItem(
            pair.Id,
            pair.OrganizationUnitId,
            pair.PositionId,
            pair.PositionCode,
            pair.PositionName,
            Convert.ToBase64String(pair.RowVersion),
            pendingPairs.ContainsKey(pair.InternalId),
            pendingPairs.TryGetValue(pair.InternalId, out var deletionTaskId) ? (Guid?)deletionTaskId : null,
            pairGovernedOperations.GetValueOrDefault(pair.InternalId)
                ?? Array.Empty<GovernedOperationSummaryDto>(),
            rolesByPair.GetValueOrDefault(pair.InternalId)
                ?? Array.Empty<OrganizationUnitPositionLaborRoleItem>()
        )).ToArray();

        return UseCaseResponse.Ok(new OrganizationUnitPositionEditorSnapshotResponse(
            unit.PublicId,
            items));
    }

    public async Task<UseCaseResponse> SyncLaborRolesAsync(
        Guid id,
        SyncOrganizationUnitPositionLaborRolesRequest request,
        CancellationToken cancellationToken = default
    )
    {
        Validator.ValidateObject(request, new ValidationContext(request), true);
        return await SataxisEfTransaction.ExecuteAsync(_db, async _ =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, cancellationToken);
            var requestedPublicIds = (request.LaborRoleIds ?? Array.Empty<Guid>())
                .Distinct()
                .OrderBy(value => value)
                .ToArray();
            if (requestedPublicIds.Any(value => value == Guid.Empty))
            {
                return UseCaseResponse.BadRequest("Los Roles Laborales seleccionados deben ser válidos.");
            }

            var pair = await _db.OrganizationUnitPositions
                .FirstOrDefaultAsync(x => x.PublicId == id, cancellationToken);
            if (pair is null)
            {
                return UseCaseResponse.NotFound("No se encontró la combinación Unidad Organizativa / Posición indicada.");
            }

            await _db.Entry(pair).ReloadAsync(cancellationToken);
            var freshVersion = await _db.OrganizationUnitPositions.AsNoTracking()
                .Where(value => value.Id == pair.Id).Select(value => value.RowVersion).SingleAsync(cancellationToken);
            var versionText = Convert.ToBase64String(request.RowVersion);
            UpdateVersion.RequireMatch(versionText, freshVersion);
            var pendingStatuses = new[] { ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled, ExecutionQueueStatuses.Queued,
                ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed };
            var previousCommands = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(x => !x.IsDeleted && x.EntityType == nameof(OrganizationUnitPosition) && x.EntityId == pair.Id
                    && x.JobType == ExecutionQueueTypes.AccessModelReconciliation && x.OperationType == ExecutionOperationTypes.UpdateAttributes
                    && pendingStatuses.Contains(x.Status)).ToArrayAsync(cancellationToken);
            foreach (var previousCommand in previousCommands)
            {
                using var previousPayload = JsonDocument.Parse(previousCommand.PayloadJson);
                using var previousAfter = JsonDocument.Parse(previousPayload.RootElement.GetProperty("afterJson").GetString()!);
                if (previousPayload.RootElement.GetProperty("baseRowVersion").GetString() == versionText
                    && ReadLaborRolePublicIds(previousAfter.RootElement).Order().SequenceEqual(requestedPublicIds)
                    && string.Equals(ReadReason(previousCommand.PayloadJson),
                        string.IsNullOrWhiteSpace(request.OperationReason) ? null : request.OperationReason.Trim(), StringComparison.Ordinal))
                    return UseCaseResponse.Ok(await BuildLaborRoleModelAsync(pair.PublicId, pair.Id, cancellationToken));
            }
            await RequireNoContextualChangeAsync(pair.Id, cancellationToken);
            if (await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().AnyAsync(x => !x.IsDeleted
                && x.EntityType == nameof(OrganizationUnit) && x.EntityId == pair.OrganizationUnitId
                && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Retry || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed), cancellationToken))
                throw new InvalidOperationException("La Unidad Organizativa tiene una propuesta completa pendiente; espere su resolución.");
            _db.Entry(pair).Property(value => value.RowVersion).OriginalValue = UpdateVersion.RequireMatch(versionText, pair.RowVersion);

            var previousPublicIds = await (
                    from link in _db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                    join laborRole in _db.LaborRoles.AsNoTracking() on link.LaborRoleId equals laborRole.Id
                    where link.OrganizationUnitPositionId == pair.Id
                    orderby laborRole.PublicId
                    select laborRole.PublicId)
                .ToListAsync(cancellationToken);
            previousPublicIds.Sort();
            var newPublicIds = requestedPublicIds.Except(previousPublicIds).ToArray();
            var changes = ContextualPolicyScopes(previousPublicIds, requestedPublicIds).Skip(1)
                .Select(scope => ModelBusinessActionScopes.Resolve(scope).OperationType);
            await CatalogResourcePermissions.RequireAsync(_permissions, nameof(OrganizationUnit), changes, cancellationToken);
            var requestedRoles = await _db.LaborRoles
                .AsNoTracking()
                .OperationallyEffective()
                .Where(x => newPublicIds.Contains(x.PublicId))
                .Select(x => new { x.Id, x.PublicId })
                .ToListAsync(cancellationToken);
            var invalidIds = newPublicIds.Except(requestedRoles.Select(x => x.PublicId)).ToArray();
            if (invalidIds.Length > 0)
            {
                return UseCaseResponse.BadRequest(
                    $"Los siguientes Roles Laborales no existen, están inactivos o están eliminados lógicamente: {string.Join(", ", invalidIds)}.");
            }

            if (previousPublicIds.SequenceEqual(requestedPublicIds))
            {
                return UseCaseResponse.Ok(await BuildLaborRoleModelAsync(pair.PublicId, pair.Id, cancellationToken));
            }

            var intent = PartialUpdateContract<SyncOrganizationUnitPositionLaborRolesRequest>.Describe(
                new(previousPublicIds), new(requestedPublicIds), new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var policyScopes = ContextualPolicyScopes(previousPublicIds, requestedPublicIds);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db, policyScopes.Skip(1).ToArray(), false, cancellationToken);
            var operationReason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode);

            var population = await new AccessImpactPopulationQuery(_db)
                .GetForOrganizationUnitPositionByInternalIdAsync(pair.Id, cancellationToken)
                ?? throw new InvalidOperationException("No se pudo resolver la combinación Unidad–Posición modificada.");
            var task = await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    nameof(OrganizationUnitPosition),
                    pair.Id,
                    ExecutionQueueTypes.AccessModelReconciliation,
                    ExecutionOperationTypes.UpdateAttributes,
                    $"Cambiar Roles Laborales contextuales de {population.EntityName}",
                    operationReason,
                    JsonSerializer.Serialize(new { LaborRoleIds = previousPublicIds }),
                    JsonSerializer.Serialize(new { LaborRoleIds = requestedPublicIds }),
                    population.PersonIds,
                    Execute: true,
                    ModelDefinitionJson: await ContextualDependenciesAsync(pair, requestedPublicIds, cancellationToken),
                    UpdateIntent: intent,
                    BaseRowVersion: versionText,
                    OperationTypes: policyScopes.Select(x => x.OperationType).Distinct().ToArray(),
                    PolicyScopes: policyScopes),
                cancellationToken);
            var prepared = GovernedCatalogCommand.RequireTask(
                task, "No se pudo registrar el cambio contextual gobernado; no se modificó el conjunto.");
            var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(x => x.PublicId == prepared.Id).Select(x => x.Id).SingleAsync(cancellationToken);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<OrganizationUnitPosition>(_db, taskId, pair.Id, cancellationToken);
            await _audit.WriteCapturedOperationReasonAsync(
                "RequestUpdate",
                nameof(OrganizationUnitPosition),
                pair.PublicId,
                new { LaborRoleIds = previousPublicIds },
                new
                {
                    RequestedLaborRoleIds = requestedPublicIds,
                    Intent = intent,
                    TaskStatus = task.Status
                },
                justification: operationReason ?? string.Empty,
                required: requirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: cancellationToken, module: "IAM", category: "Organización formal",
                message: "Se solicitó el cambio gobernado del conjunto de Roles Laborales contextuales; los vínculos efectivos no fueron modificados.");

            return UseCaseResponse.Ok(await BuildLaborRoleModelAsync(pair.PublicId, pair.Id, cancellationToken));
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private static IReadOnlyList<ModelChangePolicyScope> ContextualPolicyScopes(
        IReadOnlyCollection<Guid> before, IReadOnlyCollection<Guid> after)
    {
        var result = new List<ModelChangePolicyScope>
        {
            new(nameof(OrganizationUnitPosition), ExecutionOperationTypes.UpdateAttributes)
        };
        if (after.Except(before).Any())
            result.Add(new(nameof(OrganizationUnitPositionLaborRole), ExecutionOperationTypes.Create));
        if (before.Except(after).Any())
            result.Add(new(nameof(OrganizationUnitPositionLaborRole), ExecutionOperationTypes.Delete));
        return result;
    }

    public async Task<UseCaseResponse> ApplyLaborRoleChangeByInternalIdAsync(
        long internalId,
        string afterJson,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return UseCaseResponse.BadRequest("La tarea gobernada no identifica la combinación Unidad–Posición que debe aplicar.");
        }

        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(afterJson) ? "{}" : afterJson);
        var requestedPublicIds = ReadLaborRolePublicIds(document.RootElement);
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var pair = await _db.OrganizationUnitPositions.IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.Id == internalId && !x.IsDeleted, ct);
            if (pair is null)
            {
                return UseCaseResponse.NotFound("No se encontró la combinación Unidad–Posición que debe aplicar el Worker.");
            }

            var populations = new ModelPopulationReconciliationCheckpointService(_db);
            var (queueItem, snapshot) = await populations.ReadCommandAsync(executionQueueItemId, nameof(OrganizationUnitPosition), pair.Id, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, executionQueueItemId,
                nameof(OrganizationUnitPosition), pair.Id, ExecutionQueueTypes.AccessModelReconciliation,
                afterJson, [ExecutionOperationTypes.UpdateAttributes, ExecutionOperationTypes.Create, ExecutionOperationTypes.Delete], ct);
            if (checkpoint.Applied)
            {
                ModelPopulationReconciliationCheckpointService.RequireAppliedScope(queueItem, snapshot);
                return UseCaseResponse.Ok(new { applied = false, reason = "already-applied", executionQueueItemId });
            }
            await _db.Entry(pair).ReloadAsync(ct);
            checkpoint.RequireVersion(pair.RowVersion);
            using var payload = JsonDocument.Parse(queueItem.PayloadJson);
            var update = GovernedModelUpdateIntent.Require<SyncOrganizationUnitPositionLaborRolesRequest>(queueItem, snapshot, payload.RootElement);
            checkpoint.RequireBaseVersion(update.Version);
            var previousIds = (await (from link in _db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                join role in _db.LaborRoles.AsNoTracking() on link.LaborRoleId equals role.Id
                where link.OrganizationUnitPositionId == pair.Id select role.PublicId).ToArrayAsync(ct)).Order().ToArray();
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(new { LaborRoleIds = previousIds }), snapshot.BeforeJson);
            var policyScopes = ContextualPolicyScopes(previousIds, requestedPublicIds);
            checkpoint.RequireOperations(policyScopes.Select(x => x.OperationType).Distinct().ToArray());
            checkpoint.RequirePolicyScopes(policyScopes);
            var dependencies = payload.RootElement.GetProperty("modelDefinitionJson").GetString()
                ?? throw new InvalidOperationException("La tarea no conserva las dependencias del conjunto contextual aprobado.");
            GovernedModelUpdateIntent.RequireSameJson(await ContextualDependenciesAsync(pair, requestedPublicIds, ct), dependencies);

            var freshVersion = await _db.OrganizationUnitPositions.AsNoTracking()
                .Where(value => value.Id == pair.Id).Select(value => value.RowVersion).SingleAsync(ct);
            UpdateVersion.RequireMatch(update.Version, freshVersion);
            _db.Entry(pair).Property(value => value.RowVersion).OriginalValue = UpdateVersion.RequireMatch(update.Version, pair.RowVersion);

            var requestedRoles = await _db.LaborRoles.IgnoreQueryFilters()
                .Where(x => requestedPublicIds.Contains(x.PublicId) && !x.IsDeleted)
                .ToListAsync(ct);
            if (requestedRoles.Count != requestedPublicIds.Length
                || requestedRoles.Any(x => !previousIds.Contains(x.PublicId)
                    && !string.Equals(x.Status, "Active", StringComparison.OrdinalIgnoreCase)))
            {
                return UseCaseResponse.Conflict("Uno o más Roles Laborales de la propuesta ya no están activos o disponibles.");
            }

            await populations.ResolveAsync(queueItem, snapshot, ct);
            var confirmedPeople = ModelPopulationReconciliationCheckpointService.RequireAppliedScope(queueItem, snapshot).PersonScopes.Keys;
            var existing = await _db.OrganizationUnitPositionLaborRoles.IgnoreQueryFilters()
                .Where(x => x.OrganizationUnitPositionId == pair.Id && !x.IsDeleted)
                .ToListAsync(ct);
            var desiredIds = requestedRoles.Select(x => x.Id).ToHashSet();
            var keptByRole = existing.Where(x => !x.IsDeleted && desiredIds.Contains(x.LaborRoleId))
                .GroupBy(x => x.LaborRoleId)
                .ToDictionary(group => group.Key, group => group.OrderByDescending(x => x.Id).First().Id);
            var idsToDelete = existing
                .Where(x => !desiredIds.Contains(x.LaborRoleId)
                            || (keptByRole.TryGetValue(x.LaborRoleId, out var keptId) && keptId != x.Id))
                .Select(x => x.Id)
                .ToArray();
            var rolesToAdd = desiredIds.Where(id => !keptByRole.ContainsKey(id)).ToArray();
            if (idsToDelete.Length == 0 && rolesToAdd.Length == 0)
            {
                await checkpoint.CompleteAsync(_db, confirmedPeople, ct);
                return UseCaseResponse.Ok(new { applied = false, reason = "already-applied", executionQueueItemId });
            }

            var previousPublicIds = await (
                    from link in _db.OrganizationUnitPositionLaborRoles.AsNoTracking().IgnoreQueryFilters()
                    join role in _db.LaborRoles.AsNoTracking().IgnoreQueryFilters() on link.LaborRoleId equals role.Id
                    where link.OrganizationUnitPositionId == pair.Id && !link.IsDeleted
                    orderby role.PublicId
                    select role.PublicId)
                .Distinct()
                .ToArrayAsync(ct);
            _db.OrganizationUnitPositionLaborRoles.RemoveRange(existing.Where(x => idsToDelete.Contains(x.Id)));
            foreach (var laborRoleId in rolesToAdd)
            {
                _db.OrganizationUnitPositionLaborRoles.Add(new OrganizationUnitPositionLaborRole
                {
                    OrganizationUnitPositionId = pair.Id,
                    LaborRoleId = laborRoleId,
                    Status = "Active"
                });
            }
            pair.UpdatedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            await checkpoint.CompleteAsync(_db, confirmedPeople, ct);
            var appliedReason = OperationReasonContinuation.FromPayload(queueItem.PayloadJson, queueItem.PublicId)
                ?? throw new InvalidOperationException("La tarea de Posición contextual no conserva la procedencia de Motivo.");
            await WriteAuditAsync(
                "ApplyUpdate",
                pair,
                new { LaborRoleIds = previousPublicIds },
                new
                {
                    LaborRoleIds = requestedPublicIds, ExecutionQueueItemId = executionQueueItemId,
                    Intent = update.Intent
                },
                "El Worker aplicó en forma atómica el conjunto aprobado de Roles Laborales contextuales.",
                ct, appliedReason);
            await FormalCatalogNotice.CaptureAsync(_db, pair, policyScopes.Skip(1).Select(scope => scope.OperationType == ExecutionOperationTypes.Create
                ? ExecutionOperationTypes.AddContextualLaborRole : ExecutionOperationTypes.RemoveContextualLaborRole),
                confirmedPeople.ToArray(), ct, executionQueueItemId);
            return UseCaseResponse.Ok(new { applied = true, executionQueueItemId });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<UseCaseResponse> DeleteAsync(
        Guid id,
        CancellationToken cancellationToken = default, string? operationReason = null
    )
    {
        return SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await CatalogResourcePermissions.RequireAsync(_permissions, nameof(OrganizationUnit), [ExecutionOperationTypes.RemovePosition], ct);
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            if (await _db.OrganizationUnitPositions.IgnoreQueryFilters().AnyAsync(x => x.PublicId == id && !x.IsDeleted, ct))
            {
                var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                    [new(nameof(OrganizationUnitPosition), ExecutionOperationTypes.Delete)], false, ct);
                operationReason = OperationReasonRules.NormalizeAndValidate(operationReason, requirements.EffectiveMode);
            }
            var mode = await _tasks.ResolveActionExecutionModeAsync(
                ModelActionExecutionPolicies.OrganizationUnitPositionEntityType, ExecutionOperationTypes.Delete, ct);
            return string.Equals(mode, ActionExecutionModes.Immediate, StringComparison.OrdinalIgnoreCase)
                ? await ApplyDeleteAsync(id, null, null, ct, operationReason)
                : await PrepareGovernedDeleteAsync(id, operationReason, ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    public Task<UseCaseResponse> ApplyDeleteByInternalIdAsync(
        long internalId,
        long executionQueueItemId,
        CancellationToken cancellationToken = default
    )
    {
        if (internalId <= 0 || executionQueueItemId <= 0)
        {
            return Task.FromResult(UseCaseResponse.BadRequest("La tarea gobernada no identifica la relación que debe eliminar."));
        }
        return ApplyDeleteAsync(
            publicId: null,
            internalId: internalId,
            executionQueueItemId: executionQueueItemId,
            cancellationToken: cancellationToken);
    }

    private async Task<UseCaseResponse> PrepareGovernedDeleteAsync(
        Guid id,
        string? operationReason,
        CancellationToken cancellationToken
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var pair = await _db.OrganizationUnitPositions
                .IgnoreQueryFilters()
                .FirstOrDefaultAsync(x => x.PublicId == id, ct);
            if (pair is null)
            {
                return UseCaseResponse.NotFound("No se encontró OrganizationUnitPosition.");
            }
            if (pair.IsDeleted)
            {
                return UseCaseResponse.Ok(new { deleted = false, id = pair.PublicId });
            }

            var pendingResponse = await ValidateDeletePendingChangesAsync(pair, null, ct);
            if (pendingResponse is not null) return pendingResponse;

            var blockingResponse = await ValidateDeleteBlockersAsync(pair, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var laborRoles = await _db.OrganizationUnitPositionLaborRoles
                .AsNoTracking()
                .IgnoreQueryFilters()
                .Where(x => x.OrganizationUnitPositionId == pair.Id && !x.IsDeleted)
                .OrderBy(x => x.Id)
                .Select(x => new OrganizationUnitPositionLaborRoleDeleteSnapshot(
                    x.Id,
                    x.LaborRoleId,
                    false))
                .ToArrayAsync(ct);
            var before = new OrganizationUnitPositionDeleteSnapshot(
                pair.PublicId,
                pair.OrganizationUnitId,
                pair.PositionId,
                IsDeleted: false,
                LaborRoles: laborRoles,
                RowVersion: pair.RowVersion);
            var after = before with
            {
                IsDeleted = true,
                LaborRoles = laborRoles
                    .Select(x => x with { IsDeleted = true })
                    .ToArray()
            };
            return await _tasks.PrepareEntityAsync(
                new PrepareEntityAccessChangeTaskRequest(
                    ModelActionExecutionPolicies.OrganizationUnitPositionEntityType,
                    pair.Id,
                    ExecutionQueueTypes.OrganizationUnitPositionLifecycle,
                    ExecutionOperationTypes.Delete,
                    "Eliminar Posición habilitada por Unidad Organizativa",
                    operationReason,
                    JsonSerializer.Serialize(before),
                    JsonSerializer.Serialize(after),
                    Array.Empty<long>(),
                    Execute: true,
                    DryRun: false,
                    BaseRowVersion: Convert.ToBase64String(pair.RowVersion)),
                ct);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> ApplyDeleteAsync(
        Guid? publicId,
        long? internalId,
        long? executionQueueItemId,
        CancellationToken cancellationToken, string? operationReason = null
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            AccessChangeEntitySnapshot? checkpoint = null;
            if (executionQueueItemId.HasValue)
            {
                checkpoint = await GovernedLifecycleCheckpoint.ReadAsync(_db, executionQueueItemId.Value,
                    nameof(OrganizationUnitPosition), internalId!.Value,
                    ExecutionQueueTypes.OrganizationUnitPositionLifecycle, null, ct);
                var before = JsonSerializer.Deserialize<OrganizationUnitPositionDeleteSnapshot>(checkpoint.BeforeJson)
                    ?? throw new InvalidOperationException("La baja no conserva la combinación Unidad–Posición aprobada.");
                var expected = before with
                {
                    IsDeleted = true,
                    LaborRoles = before.LaborRoles.Select(x => x with { IsDeleted = true }).ToArray()
                };
                GovernedModelUpdateIntent.RequireSameJson(checkpoint.AfterJson, JsonSerializer.Serialize(expected));
                if (checkpoint.AppliedAt.HasValue)
                    return UseCaseResponse.Ok(new { deleted = false, executionQueueItemId, reason = "already-applied" });
            }
            var pair = publicId.HasValue
                ? await _db.OrganizationUnitPositions
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.PublicId == publicId.Value, ct)
                : await _db.OrganizationUnitPositions
                    .IgnoreQueryFilters()
                    .FirstOrDefaultAsync(x => x.Id == internalId!.Value, ct);
            if (pair is null)
            {
                return UseCaseResponse.NotFound("No se encontró OrganizationUnitPosition.");
            }
            await _db.Entry(pair).ReloadAsync(ct);
            var pendingResponse = await ValidateDeletePendingChangesAsync(pair, executionQueueItemId, ct);
            if (pendingResponse is not null) return pendingResponse;
            if (pair.IsDeleted)
            {
                if (checkpoint is not null)
                    return UseCaseResponse.Conflict("La combinación ya fue eliminada por otra operación; esta baja no fue aplicada.");
                return UseCaseResponse.Ok(new
                {
                    deleted = false,
                    id = pair.PublicId,
                    executionQueueItemId,
                    reason = "already-deleted"
                });
            }

            var blockingResponse = await ValidateDeleteBlockersAsync(pair, ct);
            if (blockingResponse is not null)
            {
                return blockingResponse;
            }

            var contextualLaborRoles = await _db.OrganizationUnitPositionLaborRoles
                .IgnoreQueryFilters()
                .Where(x => x.OrganizationUnitPositionId == pair.Id && !x.IsDeleted)
                .OrderBy(x => x.Id)
                .ToArrayAsync(ct);
            var contextualLaborRoleSnapshots = contextualLaborRoles
                .Select(x => new OrganizationUnitPositionLaborRoleDeleteSnapshot(
                    x.Id,
                    x.LaborRoleId,
                    IsDeleted: false))
                .ToArray();
            if (checkpoint is not null)
            {
                var freshVersion = await _db.OrganizationUnitPositions.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.Id == pair.Id).Select(x => x.RowVersion).SingleAsync(ct);
                GovernedLifecycleCheckpoint.RequireOriginalState(checkpoint, freshVersion,
                    new OrganizationUnitPositionDeleteSnapshot(pair.PublicId, pair.OrganizationUnitId, pair.PositionId,
                        pair.IsDeleted, contextualLaborRoleSnapshots, pair.RowVersion));
            }
            var oldValues = new
            {
                snapshot = Snapshot(pair),
                contextualLaborRoles = contextualLaborRoleSnapshots
            };
            _db.OrganizationUnitPositionLaborRoles.RemoveRange(contextualLaborRoles);
            _db.OrganizationUnitPositions.Remove(pair);
            await _db.SaveChangesAsync(ct);
            var deletedContextualLaborRoleCount = contextualLaborRoles.Length;
            await WriteDeletionAuditAsync(
                "Delete",
                pair,
                oldValues,
                new
                {
                    snapshot = Snapshot(pair),
                    executionQueueItemId,
                    contextualLaborRoles = contextualLaborRoleSnapshots
                        .Select(x => x with { IsDeleted = true })
                        .ToArray(),
                    deletedContextualLaborRoleCount
                },
                $"Se eliminó lógicamente OrganizationUnitPosition y se eliminaron lógicamente {deletedContextualLaborRoleCount} relaciones con Roles Laborales contextuales para conservar su historia.",
                executionQueueItemId, operationReason, ct);
            await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
            await FormalCatalogNotice.CaptureAsync(_db, pair, [ExecutionOperationTypes.RemovePosition], [], ct, executionQueueItemId);
            return UseCaseResponse.Ok(new
            {
                deleted = true,
                id = pair.PublicId,
                executionQueueItemId,
                deletedContextualLaborRoleCount
            });
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse?> ValidateDeletePendingChangesAsync(
        OrganizationUnitPosition pair, long? executionQueueItemId, CancellationToken ct)
    {
        if (!executionQueueItemId.HasValue && !pair.IsDeleted)
            await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(OrganizationUnitPosition), pair.Id, ct);
        if (await GovernedCatalogCommand.PendingAsync(_db, nameof(OrganizationUnitPosition), pair.Id, ct, executionQueueItemId)
            || await GovernedCatalogCommand.PendingAsync(_db, nameof(OrganizationUnit), pair.OrganizationUnitId, ct))
            return UseCaseResponse.Conflict("La combinación o su Unidad tiene otro cambio pendiente; espere su resolución antes de eliminarla.");
        return null;
    }

    private async Task RequireNoContextualChangeAsync(long pairId, CancellationToken ct)
    {
        var pending = new[] { ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled, ExecutionQueueStatuses.Queued,
            ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed };
        if (await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.EntityType == nameof(OrganizationUnitPosition) && x.EntityId == pairId && pending.Contains(x.Status), ct))
            throw new InvalidOperationException("La combinación Unidad–Posición tiene un cambio pendiente; espere su resolución.");
    }

    private async Task<string> ContextualDependenciesAsync(OrganizationUnitPosition pair, Guid[] requestedRoles, CancellationToken ct)
    {
        var unit = await _db.OrganizationUnits.AsNoTracking().SingleAsync(x => x.Id == pair.OrganizationUnitId, ct);
        var position = await _db.Positions.AsNoTracking().SingleAsync(x => x.Id == pair.PositionId, ct);
        var links = await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().Where(x => x.OrganizationUnitPositionId == pair.Id)
            .OrderBy(x => x.Id).Select(x => new { x.Id, x.LaborRoleId, Version = Convert.ToBase64String(x.RowVersion) }).ToArrayAsync(ct);
        var previousRoles = links.Select(x => x.LaborRoleId).ToArray();
        var roles = await _db.LaborRoles.AsNoTracking().IgnoreQueryFilters().Where(x => requestedRoles.Contains(x.PublicId) || previousRoles.Contains(x.Id))
            .OrderBy(x => x.Id).Select(x => new { x.PublicId, x.Status, x.IsDeleted }).ToArrayAsync(ct);
        return JsonSerializer.Serialize(new { UnitId = unit.PublicId, UnitStatus = unit.Status,
            PositionId = position.PublicId, PositionStatus = position.Status, Links = links, Roles = roles });
    }

    private async Task<UseCaseResponse?> ValidateDeleteBlockersAsync(
        OrganizationUnitPosition pair,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        var blockingAssignmentIds = await _db.PersonOrganizationalAssignments
            .AsNoTracking()
            .IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.OrganizationUnitPositionId == pair.Id
                        && (!x.ValidTo.HasValue || x.ValidTo > now))
            .OrderBy(x => x.Id)
            .Select(x => x.PublicId)
            .ToListAsync(cancellationToken);
        return blockingAssignmentIds.Count == 0
            ? null
            : new UseCaseResponse(
                UseCaseHttpStatus.Conflict,
                new
                {
                    code = "organization-unit-position-has-effective-assignments",
                    entity = nameof(PersonOrganizationalAssignment),
                    field = nameof(PersonOrganizationalAssignment.OrganizationUnitPositionId),
                    count = blockingAssignmentIds.Count,
                    ids = blockingAssignmentIds,
                    message = "No se puede eliminar OrganizationUnitPosition porque existen PersonOrganizationalAssignment efectivos o futuros."
                });
    }

    private async Task<(UseCaseResponse? Error, long OrganizationUnitId, long PositionId)> ResolveParentsAsync(
        Guid organizationUnitId,
        Guid positionId,
        CancellationToken cancellationToken
    )
    {
        var internalOrganizationUnitId = await _db.OrganizationUnits.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == organizationUnitId && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (!internalOrganizationUnitId.HasValue)
        {
            return (UseCaseResponse.BadRequest("OrganizationUnit no existe o está eliminada lógicamente."), 0, 0);
        }

        var internalPositionId = await _db.Positions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.PublicId == positionId && !x.IsDeleted)
            .Select(x => (long?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (!internalPositionId.HasValue)
        {
            return (UseCaseResponse.BadRequest("Position no existe o está eliminada lógicamente."), 0, 0);
        }

        return (null, internalOrganizationUnitId.Value, internalPositionId.Value);
    }

    private async Task<OrganizationUnitPositionLaborRoleModel> BuildLaborRoleModelAsync(
        Guid pairPublicId,
        long pairInternalId,
        CancellationToken cancellationToken
    )
    {
        var rows = await (
                from link in _db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                join laborRole in _db.LaborRoles.AsNoTracking() on link.LaborRoleId equals laborRole.Id
                where link.OrganizationUnitPositionId == pairInternalId && !link.IsDeleted && !laborRole.IsDeleted
                orderby laborRole.Name, laborRole.Code, laborRole.PublicId
                select new
                {
                    LinkId = link.Id,
                    LaborRoleId = laborRole.PublicId,
                    laborRole.Code,
                    laborRole.Name,
                    link.ValidFrom,
                    link.ValidTo,
                    link.Status
                })
            .ToListAsync(cancellationToken);

        var linkIds = rows.Select(x => x.LinkId).ToArray();
        var pendingRows = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.EntityType == ModelActionExecutionPolicies.OrganizationUnitPositionLaborRoleEntityType
                        && x.EntityId.HasValue
                        && linkIds.Contains(x.EntityId.Value)
                        && x.OperationType == ExecutionOperationTypes.Delete
                        && (x.Status == ExecutionQueueStatuses.Paused
                            || x.Status == ExecutionQueueStatuses.Scheduled
                            || x.Status == ExecutionQueueStatuses.Queued
                            || x.Status == ExecutionQueueStatuses.Retry
                            || x.Status == ExecutionQueueStatuses.Running))
            .OrderByDescending(x => x.Id)
            .Select(x => new { EntityId = x.EntityId!.Value, x.PublicId })
            .ToListAsync(cancellationToken);
        var pendingByLinkId = pendingRows
            .GroupBy(x => x.EntityId)
            .ToDictionary(x => x.Key, x => x.First().PublicId);
        var roleGovernedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.OrganizationUnitPositionLaborRoleEntityType,
            rows.ToDictionary(row => row.LinkId, _ => pairPublicId),
            cancellationToken);
        var laborRoles = rows.Select(row => new OrganizationUnitPositionLaborRoleItem(
                row.LaborRoleId,
                row.Code,
                row.Name,
                row.ValidFrom,
                row.ValidTo,
                row.Status,
                pendingByLinkId.GetValueOrDefault(row.LinkId),
                roleGovernedOperations.GetValueOrDefault(row.LinkId)
                    ?? Array.Empty<GovernedOperationSummaryDto>()))
            .ToList();

        var reconciliationTaskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityType == nameof(OrganizationUnitPosition)
                && x.EntityId == pairInternalId && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && x.OperationType == ExecutionOperationTypes.UpdateAttributes)
            .OrderByDescending(x => x.Id)
            .Select(x => (Guid?)x.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
        var rowVersion = await _db.OrganizationUnitPositions.AsNoTracking().Where(pair => pair.Id == pairInternalId)
            .Select(pair => pair.RowVersion).SingleAsync(cancellationToken);
        var pairGovernedOperations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.OrganizationUnitPositionEntityType,
            new Dictionary<long, Guid> { [pairInternalId] = pairPublicId },
            cancellationToken);
        return new OrganizationUnitPositionLaborRoleModel(
            pairPublicId,
            laborRoles,
            reconciliationTaskId,
            pairGovernedOperations.GetValueOrDefault(pairInternalId)
                ?? Array.Empty<GovernedOperationSummaryDto>())
        {
            RowVersion = rowVersion
        };
    }

    private Task WriteAuditAsync(
        string action,
        OrganizationUnitPosition pair,
        object? oldValues,
        object? newValues,
        string message,
        CancellationToken cancellationToken, OperationReasonContinuation appliedReason
    )
    {
        return _audit.WriteOperationReasonAsync(action, nameof(OrganizationUnitPosition), pair.PublicId,
            oldValues, newValues, appliedReason.Reason, appliedReason.Context, cancellationToken,
            module: "IAM", category: "Organización formal", message: message);
    }

    private static string? ReadReason(string payload)
    {
        using var document = JsonDocument.Parse(payload);
        return document.RootElement.TryGetProperty("reason", out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
    }

    private async Task WriteDeletionAuditAsync(string action, OrganizationUnitPosition pair, object? oldValues,
        object? newValues, string message, long? taskId, string? operationReason, CancellationToken ct)
    {
        if (taskId.HasValue)
        {
            var item = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(value => value.Id == taskId.Value)
                .Select(value => new { value.PublicId, value.PayloadJson }).SingleAsync(ct);
            var appliedReason = OperationReasonContinuation.FromPayload(item.PayloadJson, item.PublicId)
                ?? throw new InvalidOperationException("La tarea de baja de Posición contextual no conserva la procedencia de Motivo.");
            await WriteAuditAsync(action, pair, oldValues, newValues, message, ct, appliedReason);
            return;
        }
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new(nameof(OrganizationUnitPosition), ExecutionOperationTypes.Delete)], false, ct);
        await _audit.WriteCapturedOperationReasonAsync(action, nameof(OrganizationUnitPosition), pair.PublicId,
            oldValues, newValues, operationReason ?? string.Empty,
            requirements.EffectiveMode == OperationReasonMode.Required, ct,
            module: "IAM", category: "Organización formal", message: message);
    }

    private static object Snapshot(
        OrganizationUnitPosition pair
    )
    {
        return new
        {
            pair.PublicId,
            pair.IsDeleted,
            pair.CreatedAt,
            pair.UpdatedAt,
            pair.DeletedAt,
            pair.DeletedBySysUserId
        };
    }

    private static Guid[] ReadLaborRolePublicIds(JsonElement snapshot)
    {
        if (snapshot.ValueKind != JsonValueKind.Object
            || !snapshot.TryGetProperty("LaborRoleIds", out var values)
            || values.ValueKind != JsonValueKind.Array)
        {
            throw new InvalidOperationException("La propuesta contextual no conserva su conjunto de Roles Laborales.");
        }

        var result = values.EnumerateArray()
            .Select(value => value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var id) ? id : Guid.Empty)
            .ToArray();
        if (result.Any(id => id == Guid.Empty) || result.Length != result.Distinct().Count())
        {
            throw new InvalidOperationException("La propuesta contextual contiene Roles Laborales inválidos o repetidos.");
        }
        return result.Order().ToArray();
    }

    private sealed record OrganizationUnitPositionDeleteSnapshot(
        Guid PublicId,
        long OrganizationUnitId,
        long PositionId,
        bool IsDeleted,
        IReadOnlyList<OrganizationUnitPositionLaborRoleDeleteSnapshot> LaborRoles,
        byte[] RowVersion
    );

    private sealed record OrganizationUnitPositionLaborRoleDeleteSnapshot(
        long Id,
        long LaborRoleId,
        bool IsDeleted
    );
}
