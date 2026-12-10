using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonOrganizationalAssignmentLifecycleService
{
    public async Task<IReadOnlyList<PersonOrganizationalMovementItem>> GetMovementsAsync(Guid personId, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        var rows = await (from movement in _db.PersonOrganizationalMovements.AsNoTracking()
            join person in _db.Persons on movement.PersonId equals person.Id
            join source in _db.PersonOrganizationalAssignments.IgnoreQueryFilters() on movement.SourceAssignmentId equals source.Id
            join target in _db.PersonOrganizationalAssignments.IgnoreQueryFilters() on movement.TargetAssignmentId equals target.Id
            join sourcePair in _db.OrganizationUnitPositions.IgnoreQueryFilters() on source.OrganizationUnitPositionId equals sourcePair.Id
            join targetPair in _db.OrganizationUnitPositions.IgnoreQueryFilters() on target.OrganizationUnitPositionId equals targetPair.Id
            join sourceUnit in _db.OrganizationUnits.IgnoreQueryFilters() on sourcePair.OrganizationUnitId equals sourceUnit.Id
            join targetUnit in _db.OrganizationUnits.IgnoreQueryFilters() on targetPair.OrganizationUnitId equals targetUnit.Id
            join sourcePosition in _db.Positions.IgnoreQueryFilters() on sourcePair.PositionId equals sourcePosition.Id
            join targetPosition in _db.Positions.IgnoreQueryFilters() on targetPair.PositionId equals targetPosition.Id
            join task in _db.ExecutionQueueItems.IgnoreQueryFilters() on movement.PreparationQueueItemId equals task.Id
            where person.PublicId == personId
            orderby movement.RequestedStartAt descending, movement.Id descending
            select new { movement, sourceId = source.PublicId, targetId = target.PublicId,
                sourceName = sourceUnit.Name + " / " + sourcePosition.Name,
                targetName = targetUnit.Name + " / " + targetPosition.Name,
                target.ValidFrom, target.ValidTo, target.IsDeleted, target.ClosureReason, taskId = task.PublicId,
                sourceUnavailable = source.IsDeleted || sourcePair.IsDeleted || sourceUnit.IsDeleted || sourcePosition.IsDeleted,
                sourceUnitStatus = sourceUnit.Status, sourcePositionStatus = sourcePosition.Status, person.EmploymentStatus,
                effectiveReturnAt = _db.PersonOrganizationalAssignments
                    .Where(x => x.Id == movement.ReturnAssignmentId && !x.IsDeleted).Select(x => (DateTimeOffset?)x.ValidFrom).FirstOrDefault(),
                returnCancelledByClosure = _db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                    .Any(x => x.Id == movement.ReturnAssignmentId && x.IsDeleted)
                    && target.ClosureReason == PersonOrganizationalAssignmentClosureReasons.ManualClosure,
                returnId = _db.PersonOrganizationalAssignments.IgnoreQueryFilters()
                    .Where(x => x.Id == movement.ReturnAssignmentId).Select(x => (Guid?)x.PublicId).FirstOrDefault() })
            .Take(100).ToListAsync(ct);
        return rows.Select(x => new PersonOrganizationalMovementItem(x.movement.PublicId, x.sourceId, x.targetId,
            x.returnId, x.sourceName, x.targetName, x.ValidFrom, x.movement.RequestedReturnAt,
            Convert.ToBase64String(x.movement.RowVersion),
            !x.IsDeleted && !x.movement.CancelledAt.HasValue && !x.movement.CompensatedAt.HasValue && x.ValidFrom > now,
            !x.IsDeleted && !x.movement.CancelledAt.HasValue && !x.movement.CompensatedAt.HasValue
                && x.ClosureReason != PersonOrganizationalAssignmentClosureReasons.ManualClosure
                && x.ValidFrom <= now && (!x.ValidTo.HasValue || x.ValidTo > now),
            x.movement.CancelledAt, x.movement.CompensatedAt.HasValue && x.effectiveReturnAt <= now
                ? x.effectiveReturnAt : null, x.taskId,
            !x.movement.CancelledAt.HasValue && x.effectiveReturnAt <= now
                && (x.sourceUnavailable || !EffectiveAccessCalculationService.IsActive(x.sourceUnitStatus)
                    || !EffectiveAccessCalculationService.IsActive(x.sourcePositionStatus)
                    || !EffectiveAccessCalculationService.IsActive(x.EmploymentStatus))
                ? "El retorno no puede otorgar accesos: la Identidad o la Unidad/Posición original ya no están disponibles o activas. El destino terminó en su fecha prevista."
                : "", x.effectiveReturnAt,
            !x.IsDeleted && !x.movement.CancelledAt.HasValue && x.movement.CompensatedAt.HasValue
                && x.effectiveReturnAt > now && x.ValidTo == x.effectiveReturnAt,
            !x.IsDeleted && !x.movement.CancelledAt.HasValue && x.ValidFrom <= now
                && (!x.ValidTo.HasValue || x.ValidTo > now),
            !x.movement.CancelledAt.HasValue && x.effectiveReturnAt.HasValue && x.effectiveReturnAt <= now,
            x.returnCancelledByClosure)).ToArray();
    }

    public async Task<UseCaseResponse> PreviewManualReturnApprovalAsync(Guid movementId, CancelOrganizationalPlanRequest request,
        Guid requesterId, CancellationToken ct = default)
    {
        var movement = await _db.PersonOrganizationalMovements.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == movementId, ct);
        if (movement is null) return UseCaseResponse.NotFound("No se encontró el movimiento.");
        UpdateVersion.RequireMatch(request.RowVersion, movement.RowVersion);
        var target = await _db.PersonOrganizationalAssignments.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == movement.TargetAssignmentId, ct);
        var now = _clock.GetUtcNow();
        if (movement.CancelledAt.HasValue || movement.CompensatedAt.HasValue || target is null || target.ValidFrom > now || target.ValidTo <= now)
            return UseCaseResponse.Conflict("El movimiento ya no admite una vuelta a la Posición original.");
        if (target.ClosureReason == PersonOrganizationalAssignmentClosureReasons.ManualClosure)
            return UseCaseResponse.Conflict("Cancele la finalización programada antes de volver al origen.");
        if (await HasPendingOrganizationalCommandAsync(target.Id, null, ct))
            return UseCaseResponse.Conflict("La asignación tiene una operación pendiente que debe resolverse primero.");

        var requestedAt = request.EffectiveAt?.ToUniversalTime();
        var effectiveAt = requestedAt ?? now;
        var error = ValidateManualReturnTime(target, now, effectiveAt);
        if (error is not null) return error;
        var definition = new OrganizationalPlanCancellation(movement.Id, request.RowVersion, null, request.Reason,
            requestedAt, movement.ReturnAssignmentId);
        var item = new ExecutionQueueItem
        {
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = target.Id,
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, OperationType = ExecutionOperationTypes.UpdateAttributes,
            RequestedBySysUserId = await ApprovalPreviewPresentation.RequireRequesterAsync(_db, requesterId, ct),
            PayloadJson = JsonSerializer.Serialize(new
            {
                operationVariant = OrganizationalPlanOperations.CompensateMovement,
                modelDefinitionJson = JsonSerializer.Serialize(definition)
            })
        };
        var scope = ModelBusinessActionScopes.Resolve(new ModelChangePolicyScope(item.EntityType, item.OperationType),
            OrganizationalPlanOperations.CompensateMovement);
        var approval = await new ModelApprovalPreview(_db).ReadAsync(item, [scope], ct);
        var rows = await ReadManualReturnAccountRequirementsAsync(movement, target, effectiveAt, requestedAt, ct);
        return UseCaseResponse.Ok(approval with { LogicalAccountRequirements = rows });
    }

    private static UseCaseResponse? ValidateManualReturnTime(PersonOrganizationalAssignment target,
        DateTimeOffset now, DateTimeOffset effectiveAt) =>
        effectiveAt < now || effectiveAt <= target.ValidFrom || effectiveAt >= target.ValidTo
            ? UseCaseResponse.BadRequest("La vuelta debe comenzar desde ahora y antes del fin de la Posición actual.")
            : null;

    public Task<UseCaseResponse> CancelMovementAsync(Guid movementId, CancelOrganizationalPlanRequest request,
        CancellationToken cancellationToken = default) => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        var reasonValidation = ValidateReason(request.Reason);
        if (reasonValidation is not null) return reasonValidation;
        var movement = await _db.PersonOrganizationalMovements.SingleOrDefaultAsync(x => x.PublicId == movementId, ct);
        if (movement is null) return UseCaseResponse.NotFound("No se encontró el movimiento.");
        await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, movement.PersonId, ct);
        await _db.Entry(movement).ReloadAsync(ct);
        UpdateVersion.RequireMatch(request.RowVersion, movement.RowVersion);
        if (movement.CancelledAt.HasValue)
            return UseCaseResponse.Conflict("El movimiento ya fue cancelado.");
        var target = await _db.PersonOrganizationalAssignments.SingleOrDefaultAsync(x => x.Id == movement.TargetAssignmentId, ct);
        var now = _clock.GetUtcNow();
        if (target is null || target.ValidTo <= now)
            return UseCaseResponse.Conflict("El período de destino ya terminó; cree una nueva asignación o movimiento.");
        if (!movement.CompensatedAt.HasValue && target.ValidFrom <= now
            && target.ClosureReason == PersonOrganizationalAssignmentClosureReasons.ManualClosure)
            return UseCaseResponse.Conflict("Cancele la finalización programada antes de volver al origen.");
        if (await HasPendingOrganizationalCommandAsync(target.Id, null, ct))
            return UseCaseResponse.Conflict("La asignación tiene una operación pendiente que debe resolverse primero.");
        var future = target.ValidFrom > now;
        if ((future || movement.CompensatedAt.HasValue) && request.LogicalAccountDecisions is { Count: > 0 })
            return UseCaseResponse.BadRequest("Las decisiones de Cuenta corresponden a una vuelta a la Posición original.");
        if (movement.CompensatedAt.HasValue)
            return await PrepareReturnCancellationAsync(movement, target, request, ct);
        if (future && request.EffectiveAt.HasValue)
            return UseCaseResponse.BadRequest("Un movimiento que todavía no comenzó sólo puede cancelarse.");
        var requestedAt = request.EffectiveAt?.ToUniversalTime();
        var effectiveAt = requestedAt ?? now;
        IReadOnlyList<AcceptedLogicalAccountDecision>? accountDecisions = null;
        if (!future)
        {
            var error = ValidateManualReturnTime(target, now, effectiveAt);
            if (error is not null) return error;
            if (request.LogicalAccountDecisions is not null)
            {
                var rows = await ReadManualReturnAccountRequirementsAsync(movement, target, effectiveAt, requestedAt, ct);
                var accepted = await AcceptLogicalAccountDecisionsAsync(request.LogicalAccountDecisions, rows, ct);
                if (accepted.Error is not null) return accepted.Error;
                accountDecisions = accepted.Decisions;
            }
        }
        var after = JsonSerializer.SerializeToNode(Snapshot(target))!.AsObject();
        if (future) after["IsDeleted"] = true;
        else
        {
            after["ValidTo"] = JsonValue.Create(effectiveAt);
            after["ClosureReason"] = PersonOrganizationalAssignmentClosureReasons.Movement;
        }
        return await PreparePlanCancellationAsync(target, after,
            future ? OrganizationalPlanOperations.CancelMovement : OrganizationalPlanOperations.CompensateMovement,
            new(movement.Id, request.RowVersion, null, request.Reason, requestedAt,
                movement.ReturnAssignmentId, LogicalAccountDecisions: accountDecisions), ct);
    }, cancellationToken, IsolationLevel.Serializable);

    public Task<UseCaseResponse> CancelClosureAsync(Guid assignmentId, CancelOrganizationalPlanRequest request,
        CancellationToken cancellationToken = default) => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        var reasonValidation = ValidateReason(request.Reason);
        if (reasonValidation is not null) return reasonValidation;
        if (request.EffectiveAt.HasValue)
            return UseCaseResponse.BadRequest("La cancelación de una finalización no lleva fecha de ejecución.");
        var assignment = await _db.PersonOrganizationalAssignments.SingleOrDefaultAsync(x => x.PublicId == assignmentId, ct);
        if (assignment is null) return UseCaseResponse.NotFound("No se encontró la asignación.");
        await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, assignment.PersonId, ct);
        await _db.Entry(assignment).ReloadAsync(ct);
        UpdateVersion.RequireMatch(request.RowVersion, assignment.RowVersion);
        if (assignment.ValidTo is null || assignment.ValidTo <= _clock.GetUtcNow()
            || assignment.ClosureReason is not (null or PersonOrganizationalAssignmentClosureReasons.ManualClosure)
            || await BelongsToMovementAsync(assignment.Id, ct))
            return UseCaseResponse.Conflict("La asignación no tiene una finalización futura aplicada que pueda cancelarse.");
        if (await HasPendingOrganizationalCommandAsync(assignment.Id, null, ct))
            return UseCaseResponse.Conflict("La asignación tiene otra operación pendiente.");
        var prior = await (from snapshot in _db.AccessChangeEntitySnapshots
            join queue in ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters() on snapshot.ExecutionQueueItemId equals queue.Id
            where snapshot.EntityType == nameof(PersonOrganizationalAssignment) && snapshot.EntityId == assignment.Id
                && snapshot.AppliedAt.HasValue && !snapshot.RevertedAt.HasValue
                && (queue.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle && queue.OperationType == ExecutionOperationTypes.Delete
                    || queue.JobType == ExecutionQueueTypes.AccessModelReconciliation && queue.OperationType == ExecutionOperationTypes.RemoveRelation)
            orderby snapshot.AppliedAt descending, snapshot.Id descending
            select snapshot).FirstOrDefaultAsync(ct);
        if (assignment.ClosureReason is null) prior = null;
        if (prior is null && assignment.ClosureReason == PersonOrganizationalAssignmentClosureReasons.ManualClosure)
            return UseCaseResponse.Conflict("No se conserva la propuesta original de esa finalización.");
        var beforeClosure = prior is null ? null : JsonNode.Parse(prior.BeforeJson)!.AsObject();
        var afterClosure = prior is null ? null : JsonNode.Parse(prior.AfterJson)!.AsObject();
        if (prior is not null && afterClosure!["ValidTo"]?.GetValue<DateTimeOffset>() != assignment.ValidTo)
            return UseCaseResponse.Conflict("La vigencia cambió después de aquella finalización.");
        var closureMovement = prior is null ? null : await ReadClosureReturnRestorationAsync(prior.ExecutionQueueItemId, ct);
        var after = JsonSerializer.SerializeToNode(Snapshot(assignment))!.AsObject();
        after["ValidTo"] = beforeClosure?["ValidTo"]?.DeepClone();
        after["ClosureReason"] = beforeClosure?["ClosureReason"]?.DeepClone();
        return await PreparePlanCancellationAsync(assignment, after, OrganizationalPlanOperations.CancelClosure,
            new(null, null, prior?.ExecutionQueueItemId, request.Reason, ClosureMovementPlan: closureMovement), ct);
    }, cancellationToken, IsolationLevel.Serializable);

    private Task<UseCaseResponse> PreparePlanCancellationAsync(PersonOrganizationalAssignment target, JsonObject after,
        string variant, OrganizationalPlanCancellation definition, CancellationToken ct)
    {
        var reasonValidation = ValidateReason(definition.Reason);
        if (reasonValidation is not null) return Task.FromResult(reasonValidation);
        definition = definition with { Reason = definition.Reason?.Trim() ?? string.Empty };
        return _tasks.PrepareEntityAsync(new(nameof(PersonOrganizationalAssignment), target.Id,
            ExecutionQueueTypes.FormalOrganizationLifecycle, ExecutionOperationTypes.UpdateAttributes,
            variant == OrganizationalPlanOperations.CompensateMovement ? "Volver a la Posición original" : "Cancelar programación organizativa",
            definition.Reason, JsonSerializer.Serialize(Snapshot(target)), after.ToJsonString(), [target.PersonId],
            OperationVariant: variant, ModelDefinitionJson: JsonSerializer.Serialize(definition),
            BaseRowVersion: Convert.ToBase64String(target.RowVersion)), ct);
    }

    public Task<UseCaseResponse> ApplyPlanCancellationByInternalIdAsync(long assignmentId, long queueId,
        CancellationToken cancellationToken = default) => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        var queue = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == queueId, ct);
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        var variant = payload.RootElement.GetProperty("operationVariant").GetString();
        if (variant is not (OrganizationalPlanOperations.CancelMovement or OrganizationalPlanOperations.CompensateMovement
            or OrganizationalPlanOperations.CancelReturn or OrganizationalPlanOperations.CancelClosure))
            return UseCaseResponse.BadRequest("La cancelación no es válida.");
        var checkpoint = await GovernedLifecycleCheckpoint.ReadAsync(_db, queueId, nameof(PersonOrganizationalAssignment),
            assignmentId, ExecutionQueueTypes.FormalOrganizationLifecycle, variant, ct, ExecutionOperationTypes.UpdateAttributes);
        if (checkpoint.AppliedAt.HasValue)
        {
            using var outcome = JsonDocument.Parse(checkpoint.ApplicationCheckpointJson ?? "{}");
            if (outcome.RootElement.TryGetProperty("returnSuperseded", out var superseded) && superseded.ValueKind == JsonValueKind.True)
                return UseCaseResponse.Ok(new { applied = false, alreadyApplied = true, superseded = true,
                    message = "El retorno original ya ocurrió. Se conservó la historia sin aplicar otra vuelta." });
            return UseCaseResponse.Ok(new { applied = true, alreadyApplied = true });
        }
        var definition = JsonSerializer.Deserialize<OrganizationalPlanCancellation>(payload.RootElement.GetProperty("modelDefinitionJson").GetString()!)!;
        var target = await _db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == assignmentId, ct);
        await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, target.PersonId, ct);
        await RequireOriginalAssignmentAsync(checkpoint, target, ct);
        var now = _clock.GetUtcNow();
        if (variant == OrganizationalPlanOperations.CancelReturn)
        {
            var failure = await ApplyReturnCancellationAsync(target, definition, checkpoint.AfterJson, queueId, ct);
            if (failure is not null) return failure;
        }
        else if (variant == OrganizationalPlanOperations.CancelClosure)
        {
            if (target.ValidTo is null || target.ValidTo <= now)
                return UseCaseResponse.Conflict("La finalización ya ocurrió; se necesita una nueva asignación.");
            var closing = definition.ClosureQueueId.HasValue
                ? await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == definition.ClosureQueueId
                    && x.EntityId == target.Id && x.AppliedAt.HasValue && !x.RevertedAt.HasValue, ct) : null;
            if (closing is null && target.ClosureReason is not null || await BelongsToMovementAsync(target.Id, ct))
                return UseCaseResponse.Conflict("La finalización pertenece a otra operación y no puede cancelarse por separado.");
            var original = closing is null ? null : JsonNode.Parse(closing.BeforeJson)!.AsObject();
            var after = JsonNode.Parse(checkpoint.AfterJson)!.AsObject();
            var expected = JsonSerializer.SerializeToNode(Snapshot(target))!.AsObject();
            expected["ValidTo"] = original?["ValidTo"]?.DeepClone();
            expected["ClosureReason"] = original?["ClosureReason"]?.DeepClone();
            GovernedModelUpdateIntent.RequireSameJson(after.ToJsonString(), expected.ToJsonString());
            var restoredTo = after["ValidTo"]?.GetValue<DateTimeOffset>();
            if (await HasBlockingOverlapAsync(target.PersonId, target.OrganizationUnitPositionId, target.IsPrimary,
                    target.ValidFrom, restoredTo, target.Id, ct))
                return UseCaseResponse.Conflict("Otra asignación ocupa el período de la finalización que se intenta cancelar.");
            var closureMovement = closing is null ? null : await ReadClosureReturnRestorationAsync(closing.ExecutionQueueItemId, ct);
            if (closureMovement != definition.ClosureMovementPlan)
                return UseCaseResponse.Conflict("El retorno cambió después de solicitar la cancelación de la finalización.");
            await CancelPlanTransitionsAsync([target.Id], definition.ClosureQueueId, ct);
            target.ValidTo = restoredTo;
            target.ClosureReason = after["ClosureReason"]?.GetValue<string>();
            if (closureMovement is not null)
                await RestoreReturnAfterClosureCancellationAsync(target, closureMovement, definition.Reason, queueId, ct);
        }
        else
        {
            var movement = await _db.PersonOrganizationalMovements.SingleAsync(x => x.Id == definition.MovementId, ct);
            UpdateVersion.RequireMatch(definition.MovementRowVersion, movement.RowVersion);
            if (movement.PersonId != target.PersonId || movement.TargetAssignmentId != target.Id
                || movement.CancelledAt.HasValue || movement.CompensatedAt.HasValue)
                return UseCaseResponse.Conflict("El movimiento ya cambió o no corresponde a esta Identidad.");
            var source = await _db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.SourceAssignmentId, ct);
            var returning = movement.ReturnAssignmentId.HasValue
                ? await _db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == movement.ReturnAssignmentId, ct) : null;
            var future = variant == OrganizationalPlanOperations.CancelMovement;
            var requestedAt = definition.EffectiveAt ?? now;
            var effectiveAt = requestedAt > now ? requestedAt : now;
            var originalReturnOccurred = !future && returning is not null && target.ValidTo <= now && returning.ValidFrom == target.ValidTo;
            if (!future && (effectiveAt <= target.ValidFrom || !originalReturnOccurred && effectiveAt >= target.ValidTo))
                return UseCaseResponse.Conflict("La vuelta debe comenzar durante la vigencia de la Posición actual.");
            if (future && target.ValidFrom <= now || !future && (target.ValidFrom > now || target.ValidTo <= now && !originalReturnOccurred))
                return UseCaseResponse.Conflict("El movimiento cambió de vigencia mientras se aprobaba. Revise la acción desde Identidad.");
            if (source.ValidTo != target.ValidFrom || returning is not null && returning.ValidFrom <= now && !originalReturnOccurred)
                return UseCaseResponse.Conflict("La línea temporal del movimiento cambió; no puede sobrescribirse.");
            var preparation = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x =>
                x.ExecutionQueueItemId == movement.PreparationQueueItemId && x.EntityId == source.Id, ct);
            var originalSource = JsonNode.Parse(preparation.BeforeJson)!.AsObject();
            var currentSource = JsonSerializer.SerializeToNode(Snapshot(source))!.AsObject();
            foreach (var field in new[] { "PersonId", "OrganizationUnitPositionId", "IsPrimary", "ValidFrom",
                "AssignmentSource", "SourceMatrixVersionId", "ContinuationOfAssignmentId" })
                if (!JsonNode.DeepEquals(originalSource[field], currentSource[field]))
                    return UseCaseResponse.Conflict("La asignación original cambió después del movimiento. Revise la línea temporal antes de cancelar.");
            if (returning is not null && (returning.PersonId != source.PersonId || !returning.IsPrimary
                || returning.OrganizationUnitPositionId != source.OrganizationUnitPositionId
                || returning.ValidFrom != movement.RequestedReturnAt || returning.ValidTo != movement.OriginalValidTo
                || returning.ContinuationOfAssignmentId != source.Id))
                return UseCaseResponse.Conflict("El período de retorno cambió después del movimiento. No puede sobrescribirse.");
            var proposed = JsonNode.Parse(checkpoint.AfterJson)!.AsObject();
            var expected = JsonSerializer.SerializeToNode(Snapshot(target))!.AsObject();
            if (future) expected["IsDeleted"] = true;
            else
            {
                var requestedEnd = proposed["ValidTo"]?.GetValue<DateTimeOffset>();
                if (!requestedEnd.HasValue || requestedEnd <= target.ValidFrom
                    || (definition.EffectiveAt.HasValue ? requestedEnd != definition.EffectiveAt : requestedEnd > now))
                    return UseCaseResponse.Conflict("La compensación no conserva una fecha y hora válida.");
                expected["ValidTo"] = JsonValue.Create(requestedEnd);
                expected["ClosureReason"] = PersonOrganizationalAssignmentClosureReasons.Movement;
            }
            GovernedModelUpdateIntent.RequireSameJson(checkpoint.AfterJson, expected.ToJsonString());
            if (originalReturnOccurred)
            {
                var outcome = JsonNode.Parse(checkpoint.ApplicationCheckpointJson ?? "{}")!.AsObject();
                outcome["returnSuperseded"] = true;
                var requested = proposed["ValidTo"]!.GetValue<DateTimeOffset>();
                outcome["requestedEffectiveAt"] = JsonValue.Create(requested);
                outcome["originalReturnAt"] = JsonValue.Create(returning!.ValidFrom);
                outcome["decidedAt"] = JsonValue.Create(now);
                checkpoint.ApplicationCheckpointJson = outcome.ToJsonString();
                await OrganizationalNoticeService.CaptureAsync(_db, queue, "SupersededReturn", target.Id,
                    now, ct, source.Id, movementId: movement.Id, now: now,
                    description: "El retorno original ya ocurrió; la solicitud no aplica otra vuelta.");
                await WriteAuditAsync("SupersededReturn", target, JsonSerializer.Deserialize<JsonElement>(checkpoint.BeforeJson), Snapshot(target),
                    $"{definition.Reason} El retorno original ya ocurrió el {returning.ValidFrom:O}; la vuelta solicitada para {requested:O} quedó superada.", ct);
                await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
                return UseCaseResponse.Ok(new { applied = false, superseded = true,
                    message = "El retorno original ya ocurrió. Se conservó la historia sin aplicar otra vuelta." });
            }
            var excluded = new[] { source.Id, target.Id, returning?.Id ?? 0 };
            var lower = future ? target.ValidFrom : effectiveAt;
            var upper = movement.OriginalValidTo ?? DateTimeOffset.MaxValue;
            if (await _db.PersonOrganizationalAssignments.AnyAsync(x => x.PersonId == source.PersonId
                && !excluded.Contains(x.Id) && x.ValidFrom < upper && (!x.ValidTo.HasValue || x.ValidTo > lower)
                && (x.IsPrimary || x.OrganizationUnitPositionId == source.OrganizationUnitPositionId), ct))
                return UseCaseResponse.Conflict("Otra asignación ocupa el período del retorno original.");
            await CancelPlanTransitionsAsync([target.Id], movement.PreparationQueueItemId, ct);
            if (returning is not null)
            {
                await CancelPlanTransitionsAsync([returning.Id], null, ct, entirePeriod: true);
                await Services.AccessExclusionRules.DiscardAsync(_db, [returning.Id], false, ct);
                returning.IsDeleted = true;
                returning.DeletedAt = now;
            }
            if (future)
            {
                await Services.AccessExclusionRules.DiscardAsync(_db, [target.Id], false, ct);
                target.IsDeleted = true;
                target.DeletedAt = now;
                // Liberar antes la primaria futura para respetar la restricción única del origen abierto.
                await _db.SaveChangesAsync(ct);
                source.ValidTo = movement.OriginalValidTo;
                source.ClosureReason = movement.OriginalClosureReason;
                movement.CancelledAt = now;
            }
            else
            {
                var validation = await ValidateParentsAsync(source.PersonId, source.OrganizationUnitPositionId, ct);
                if (validation is not null || !await MovementParentsActiveAsync(source.PersonId, source.OrganizationUnitPositionId, ct))
                    throw new InvalidOperationException("La Unidad/Posición original ya no está disponible para el retorno.");
                target.ValidTo = effectiveAt;
                target.ClosureReason = PersonOrganizationalAssignmentClosureReasons.Movement;
                await _db.SaveChangesAsync(ct);
                var continuation = new PersonOrganizationalAssignment
                {
                    PersonId = source.PersonId, OrganizationUnitPositionId = source.OrganizationUnitPositionId,
                    IsPrimary = true, ValidFrom = effectiveAt, ValidTo = movement.OriginalValidTo,
                    AssignmentSource = source.AssignmentSource, SourceMatrixVersionId = source.SourceMatrixVersionId,
                    ContinuationOfAssignmentId = source.Id
                };
                _db.PersonOrganizationalAssignments.Add(continuation);
                await _db.SaveChangesAsync(ct);
                movement.ReturnAssignmentId = continuation.Id;
                movement.CompensatedAt = now;
                movement.Reason = definition.Reason;
                await EnqueueMovementTransitionAsync(movement, target.Id, continuation, true, ct,
                    authorizingTaskId: queueId, accountDecisions: definition.LogicalAccountDecisions);
            }
            movement.Reason = definition.Reason;
        }
        if (variant != OrganizationalPlanOperations.CompensateMovement)
            await OrganizationalNoticeService.CaptureAsync(_db, queue,
                variant == OrganizationalPlanOperations.CancelReturn ? "CancelReturn"
                    : variant == OrganizationalPlanOperations.CancelClosure ? "CancelClosure" : "CancelMovement", target.Id, now, ct,
                movementId: definition.MovementId ?? definition.ClosureMovementPlan?.MovementId, now: now,
                description: variant == OrganizationalPlanOperations.CancelReturn
                    ? "Se conserva la vigencia y el retorno original que corresponda al plan restablecido."
                    : null, relatedRequestTaskId: definition.ReturnPreparationQueueId ?? definition.ClosureQueueId);
        await _db.SaveChangesAsync(ct);
        var auditReason = definition.Reason;
        if (variant == OrganizationalPlanOperations.CompensateMovement)
        {
            using var proposed = JsonDocument.Parse(checkpoint.AfterJson);
            auditReason += $" Fecha de vuelta solicitada: {proposed.RootElement.GetProperty("ValidTo").GetDateTimeOffset():O}; vigencia aplicada: {target.ValidTo:O}.";
        }
        await WriteAuditAsync("CancelPlan", target, JsonSerializer.Deserialize<JsonElement>(checkpoint.BeforeJson),
            Snapshot(target), auditReason, ct);
        await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
        return UseCaseResponse.Ok(new { applied = true, cancelled = true, id = target.PublicId });
    }, cancellationToken, IsolationLevel.Serializable);

    private async Task CancelPlanTransitionsAsync(long[] assignmentIds, long? parentId, CancellationToken ct, bool entirePeriod = false)
    {
        var tasks = (await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted
            && (x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                || x.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
                    && x.RequestSource == ScheduledLogicalAccountPreparation.Source)
            && x.EntityType == nameof(PersonOrganizationalAssignment) && x.EntityId.HasValue
            && assignmentIds.Contains(x.EntityId.Value) && (entirePeriod || (parentId.HasValue
                ? x.ParentExecutionQueueItemId == parentId || x.Id == parentId
                : x.OperationType == ExecutionOperationTypes.RemoveRelation))).ToArrayAsync(ct)).ToList();
        await AssignmentPlanTaskCancellation.CancelAsync(_db, tasks, _clock.GetUtcNow(), ct);
    }
}
