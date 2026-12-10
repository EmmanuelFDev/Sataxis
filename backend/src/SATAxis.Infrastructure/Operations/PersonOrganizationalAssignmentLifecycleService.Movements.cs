using System.Data;
using System.Diagnostics.CodeAnalysis;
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
    public Task<UseCaseResponse> MoveAsync(Guid id, MovePersonOrganizationalAssignmentRequest request,
        CancellationToken cancellationToken = default) => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        var required = await RequireAssignmentChangePermissionsAsync(
            ExecutionOperationTypes.MoveOrganizationalPosition, request.Exclusions is not null, ct);
        var reasonValidation = ValidateReason(request.Reason);
        if (reasonValidation is not null) return reasonValidation;
        var source = await _db.PersonOrganizationalAssignments.IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
        if (source is null) return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
        await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, source.PersonId, ct);
        await _db.Entry(source).ReloadAsync(ct);
        var prepared = await PrepareMovementProposalAsync(source, request, ct);
        if (!prepared.IsValid) return prepared.Error;
        var proposal = prepared.Proposal;
        if (request.LogicalAccountDecisions is { } submitted)
        {
            var rows = await ReadMovementAccountRequirementsAsync(source, proposal, ct);
            var accepted = await AcceptLogicalAccountDecisionsAsync(submitted, rows, ct);
            if (accepted.Error is not null) return accepted.Error;
            proposal = proposal with { LogicalAccountDecisions = accepted.Decisions };
        }
        var after = JsonSerializer.SerializeToNode(Snapshot(source))!.AsObject();
        after["ValidTo"] = JsonValue.Create(proposal.EffectiveAt);
        after["ClosureReason"] = PersonOrganizationalAssignmentClosureReasons.Movement;
        return await _tasks.PrepareEntityAsync(new(nameof(PersonOrganizationalAssignment), source.Id,
            ExecutionQueueTypes.FormalOrganizationLifecycle, ExecutionOperationTypes.Move,
            proposal.ReturnAt.HasValue ? "Movimiento temporal de Posición primaria con retorno" : "Movimiento de Posición primaria",
            proposal.Reason, JsonSerializer.Serialize(Snapshot(source)), after.ToJsonString(), [source.PersonId],
            OperationVariant: OrganizationalPlanOperations.Move, ModelDefinitionJson: JsonSerializer.Serialize(proposal),
            BaseRowVersion: request.RowVersion, RequiredResourcePermissionKeys: required), ct);
    }, cancellationToken, IsolationLevel.Serializable);

    public async Task<UseCaseResponse> PreviewMovementApprovalAsync(Guid id, MovePersonOrganizationalAssignmentRequest request,
        Guid requesterId, CancellationToken cancellationToken = default)
    {
        await RequireAssignmentChangePermissionsAsync(ExecutionOperationTypes.MoveOrganizationalPosition,
            request.Exclusions is not null, cancellationToken);
        var source = await _db.PersonOrganizationalAssignments.AsNoTracking().SingleOrDefaultAsync(row => row.PublicId == id && !row.IsDeleted, cancellationToken);
        if (source is null) return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
        var prepared = await PrepareMovementProposalAsync(source, request, cancellationToken);
        if (!prepared.IsValid) return prepared.Error;
        var item = new ExecutionQueueItem
        {
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = source.Id,
            JobType = ExecutionQueueTypes.FormalOrganizationLifecycle, OperationType = ExecutionOperationTypes.Move,
            RequestedBySysUserId = await ApprovalPreviewPresentation.RequireRequesterAsync(_db, requesterId, cancellationToken),
            PayloadJson = JsonSerializer.Serialize(new { modelDefinitionJson = JsonSerializer.Serialize(prepared.Proposal) })
        };
        var scope = ModelBusinessActionScopes.Resolve(new ModelChangePolicyScope(item.EntityType, item.OperationType));
        var approval = await new ModelApprovalPreview(_db).ReadAsync(item, [scope], cancellationToken);
        var rows = await ReadMovementAccountRequirementsAsync(source, prepared.Proposal, cancellationToken);
        return UseCaseResponse.Ok(approval with { LogicalAccountRequirements = rows });
    }

    private async Task<PreparedMovement> PrepareMovementProposalAsync(
        PersonOrganizationalAssignment source, MovePersonOrganizationalAssignmentRequest request, CancellationToken ct)
    {
        UpdateVersion.RequireMatch(request.RowVersion, source.RowVersion);
        if (request.UseCurrentTime == request.EffectiveAt.HasValue)
            return new(null, UseCaseResponse.BadRequest("Elegí Ahora o una fecha y hora programadas, sin combinar ambas opciones."));
        if (request.IsTemporary != request.ReturnAt.HasValue)
            return new(null, UseCaseResponse.BadRequest("El movimiento temporal requiere fecha y hora de retorno; el permanente no lleva fin."));
        var target = await _db.OrganizationUnitPositions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.PublicId == request.OrganizationUnitPositionId && !x.IsDeleted)
            .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        if (!target.HasValue) return new(null, UseCaseResponse.BadRequest("La Unidad/Posición de destino no está disponible."));
        var now = _clock.GetUtcNow();
        var proposal = new OrganizationalMovementProposal(target.Value, request.EffectiveAt?.ToUniversalTime() ?? now,
            request.ReturnAt?.ToUniversalTime(), request.Reason?.Trim() ?? string.Empty,
            UseCurrentTime: request.UseCurrentTime, Exclusions: request.Exclusions);
        if (!request.UseCurrentTime && proposal.EffectiveAt < now)
            return new(null, UseCaseResponse.BadRequest("La fecha y hora de movimiento ya pasaron. Elegí un instante futuro o la opción Ahora."));
        var error = await ValidateMovementAsync(source, proposal, ct);
        if (error is not null) return new(null, error);
        if (await HasPendingOrganizationalCommandAsync(source.Id, null, ct))
            return new(null, UseCaseResponse.Conflict("La asignación tiene un cambio pendiente. Resuélvalo antes de planificar otro."));
        return new(proposal, null);
    }

    private sealed record PreparedMovement(OrganizationalMovementProposal? Proposal, UseCaseResponse? Error)
    {
        [MemberNotNullWhen(true, nameof(Proposal))]
        [MemberNotNullWhen(false, nameof(Error))]
        public bool IsValid => Error is null;
    }

    public Task<UseCaseResponse> ApplyMovementByInternalIdAsync(long assignmentId, long queueId,
        CancellationToken cancellationToken = default) => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
        var checkpoint = await GovernedLifecycleCheckpoint.ReadAsync(_db, queueId, nameof(PersonOrganizationalAssignment),
            assignmentId, ExecutionQueueTypes.FormalOrganizationLifecycle, OrganizationalPlanOperations.Move, ct,
            ExecutionOperationTypes.Move);
        if (checkpoint.AppliedAt.HasValue) return UseCaseResponse.Ok(new { applied = true, alreadyApplied = true });
        var queue = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == queueId, ct);
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        var proposal = JsonSerializer.Deserialize<OrganizationalMovementProposal>(
            payload.RootElement.GetProperty("modelDefinitionJson").GetString()!)
            ?? throw new InvalidOperationException("El movimiento no conserva su definición aprobada.");
        var source = await _db.PersonOrganizationalAssignments.IgnoreQueryFilters()
            .SingleAsync(x => x.Id == assignmentId && !x.IsDeleted, ct);
        await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, source.PersonId, ct);
        await RequireOriginalAssignmentAsync(checkpoint, source, ct);
        var expected = JsonSerializer.SerializeToNode(Snapshot(source))!.AsObject();
        expected["ValidTo"] = JsonValue.Create(proposal.EffectiveAt);
        expected["ClosureReason"] = PersonOrganizationalAssignmentClosureReasons.Movement;
        GovernedModelUpdateIntent.RequireSameJson(checkpoint.AfterJson, expected.ToJsonString());
        var validation = await ValidateMovementAsync(source, proposal, ct);
        if (validation is not null) return validation;
        var now = _clock.GetUtcNow();
        if (proposal.ReturnAt <= now)
        {
            var expiredTask = await _db.ExecutionQueueItems.SingleAsync(row => row.Id == queueId, ct);
            await OrganizationalNoticeService.CaptureAsync(_db, expiredTask, "ExpiredMovement", source.Id, now,
                ct, now: now, description: "El período terminó antes de aplicar el movimiento; se conservó la asignación original.");
            await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
            await WriteAuditAsync("ExpiredMovement", source, Snapshot(source), Snapshot(source),
                "El rango temporal terminó antes de aplicar el movimiento; se conservó la Posición original.", ct);
            return UseCaseResponse.Ok(new { applied = false, expired = true, message = "El rango terminó antes de ejecutarse." });
        }
        var effectiveAt = proposal.EffectiveAt > now ? proposal.EffectiveAt : now;
        var previousValidTo = source.ValidTo;
        var previousClosure = source.ClosureReason;
        source.ValidTo = effectiveAt;
        source.ClosureReason = PersonOrganizationalAssignmentClosureReasons.Movement;
        await _db.SaveChangesAsync(ct);
        var target = new PersonOrganizationalAssignment
        {
            PersonId = source.PersonId, OrganizationUnitPositionId = proposal.TargetOrganizationUnitPositionId,
            IsPrimary = true, ValidFrom = effectiveAt, ValidTo = proposal.ReturnAt,
            AssignmentSource = source.AssignmentSource, SourceMatrixVersionId = source.SourceMatrixVersionId
        };
        _db.PersonOrganizationalAssignments.Add(target);
        await _db.SaveChangesAsync(ct);
        if (proposal.Exclusions is { } exclusions)
            await PersonAccessExclusionService.ApplyInitialAsync(_db, await ExclusionContext.FormalAsync(_db,
                target.PersonId, target.OrganizationUnitPositionId, target.ValidFrom, target.Id, ct), exclusions, ct, _audit, queueId);
        PersonOrganizationalAssignment? returning = null;
        if (proposal.ReturnAt.HasValue)
        {
            returning = new PersonOrganizationalAssignment
            {
                PersonId = source.PersonId, OrganizationUnitPositionId = source.OrganizationUnitPositionId,
                IsPrimary = true, ValidFrom = proposal.ReturnAt.Value, ValidTo = previousValidTo,
                AssignmentSource = source.AssignmentSource, SourceMatrixVersionId = source.SourceMatrixVersionId,
                ContinuationOfAssignmentId = source.Id
            };
            _db.PersonOrganizationalAssignments.Add(returning);
            await _db.SaveChangesAsync(ct);
        }
        var movement = new PersonOrganizationalMovement
        {
            PersonId = source.PersonId, SourceAssignmentId = source.Id, TargetAssignmentId = target.Id,
            ReturnAssignmentId = returning?.Id, PreparationQueueItemId = queueId,
            RequestedStartAt = proposal.EffectiveAt, RequestedReturnAt = proposal.ReturnAt,
            OriginalValidTo = previousValidTo, OriginalClosureReason = previousClosure, Reason = proposal.Reason
        };
        _db.PersonOrganizationalMovements.Add(movement);
        await _db.SaveChangesAsync(ct);
        await EnqueueMovementTransitionAsync(movement, source.Id, target, false, ct, accountDecisions: proposal.LogicalAccountDecisions);
        if (returning is not null)
            await EnqueueMovementTransitionAsync(movement, target.Id, returning, true, ct, accountDecisions: proposal.LogicalAccountDecisions);
        await WriteAuditAsync("Move", source, JsonSerializer.Deserialize<JsonElement>(checkpoint.BeforeJson),
            new { movementId = movement.PublicId, source = Snapshot(source), target = Snapshot(target),
                returning = returning is null ? null : Snapshot(returning), proposal.EffectiveAt, proposal.Reason, appliedAt = now },
            "Se aplicó la programación del movimiento primario y sus transiciones de acceso.", ct);
        await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
        return UseCaseResponse.Ok(new { applied = true, movementId = movement.PublicId, createdId = target.PublicId });
    }, cancellationToken, IsolationLevel.Serializable);

    private async Task<UseCaseResponse?> ValidateMovementAsync(PersonOrganizationalAssignment source,
        OrganizationalMovementProposal proposal, CancellationToken ct)
    {
        var reasonValidation = ValidateReason(proposal.Reason);
        if (reasonValidation is not null) return reasonValidation;
        if (!source.IsPrimary) return UseCaseResponse.BadRequest("Sólo se puede mover la Posición primaria.");
        if (source.ValidTo.HasValue)
            return UseCaseResponse.Conflict("La Posición tiene un fin programado. Cancele esa finalización antes de moverla.");
        if (proposal.TargetOrganizationUnitPositionId == source.OrganizationUnitPositionId)
            return UseCaseResponse.BadRequest("La Unidad/Posición de destino debe ser diferente del origen.");
        if (proposal.EffectiveAt <= source.ValidFrom || proposal.ReturnAt <= proposal.EffectiveAt)
            return UseCaseResponse.BadRequest("El movimiento debe comenzar después del inicio de la asignación y retornar después del comienzo.");
        if (await HasOpenMovementAsync(source.PersonId, ct))
            return UseCaseResponse.Conflict("La Identidad ya tiene un movimiento programado o temporal en curso.");
        var parents = await ValidateParentsAsync(source.PersonId, proposal.TargetOrganizationUnitPositionId, ct);
        if (parents is not null) return parents;
        if (!await MovementParentsActiveAsync(source.PersonId, proposal.TargetOrganizationUnitPositionId, ct))
            return UseCaseResponse.Conflict("La Identidad y la Unidad/Posición de destino deben estar activas.");
        if (await HasBlockingOverlapAsync(source.PersonId, proposal.TargetOrganizationUnitPositionId, true,
                proposal.EffectiveAt, null, source.Id, ct))
            return UseCaseResponse.Conflict("El movimiento se superpone con otra Posición primaria o con la combinación de destino.");
        return null;
    }

    private Task<bool> BelongsToMovementAsync(long assignmentId, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        return _db.PersonOrganizationalMovements.IgnoreQueryFilters().AnyAsync(x => !x.CancelledAt.HasValue
            && (!x.CompensatedAt.HasValue && x.RequestedStartAt > now
                || x.ReturnAssignment != null && !x.ReturnAssignment.IsDeleted && x.ReturnAssignment.ValidFrom > now)
            && (x.SourceAssignmentId == assignmentId || x.TargetAssignmentId == assignmentId || x.ReturnAssignmentId == assignmentId), ct);
    }

    private Task<bool> HasOpenMovementAsync(long personId, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        return _db.PersonOrganizationalMovements.AnyAsync(x => x.PersonId == personId
            && !x.CancelledAt.HasValue
            && (!x.CompensatedAt.HasValue && x.RequestedStartAt > now
                || x.ReturnAssignment != null && !x.ReturnAssignment.IsDeleted && x.ReturnAssignment.ValidFrom > now), ct);
    }

    private Task<bool> HasPendingOrganizationalCommandAsync(long assignmentId, long? exceptQueueId, CancellationToken ct) =>
        ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.EntityType == nameof(PersonOrganizationalAssignment) && x.EntityId == assignmentId
            && x.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            && x.Id != exceptQueueId && x.Status != ExecutionQueueStatuses.Completed && x.Status != ExecutionQueueStatuses.Cancelled
            && x.Status != ExecutionQueueStatuses.Rejected, ct);

    private Task<bool> MovementParentsActiveAsync(long personId, long pairId, CancellationToken ct) =>
        (from pair in _db.OrganizationUnitPositions
         join unit in _db.OrganizationUnits on pair.OrganizationUnitId equals unit.Id
         join position in _db.Positions on pair.PositionId equals position.Id
         from person in _db.Persons.Where(x => x.Id == personId)
         where pair.Id == pairId && (unit.Status == "" || unit.Status == "Active" || unit.Status == "Activo")
             && (position.Status == "" || position.Status == "Active" || position.Status == "Activo")
             && (person.EmploymentStatus == "" || person.EmploymentStatus == "Active" || person.EmploymentStatus == "Activo")
         select pair.Id).AnyAsync(ct);

    private async Task<IReadOnlyList<AcceptedLogicalAccountDecision>?> ReadScheduledReturnAccountDecisionsAsync(
        PersonOrganizationalMovement movement, PersonOrganizationalAssignment previousReturn, CancellationToken ct)
    {
        var payloadJson = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted && item.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && item.OperationType == ExecutionOperationTypes.Move && item.EntityType == nameof(PersonOrganizationalAssignment)
                && item.EntityId == previousReturn.Id)
            .Select(item => item.PayloadJson).SingleOrDefaultAsync(ct);
        if (payloadJson is null) return null;
        using var payload = JsonDocument.Parse(payloadJson);
        var root = payload.RootElement;
        if (!root.TryGetProperty("logicalAccountDecisions", out var decisions)) return null;
        if (root.GetProperty("movementId").GetInt64() != movement.Id
            || root.GetProperty("previousAssignmentId").GetInt64() != movement.TargetAssignmentId
            || root.GetProperty("transitionAt").GetDateTimeOffset() != previousReturn.ValidFrom
            || !root.GetProperty("isReturn").GetBoolean())
            throw new InvalidOperationException("Las decisiones de Cuenta no corresponden al retorno programado.");
        return decisions.Deserialize<AcceptedLogicalAccountDecision[]>();
    }

    private async Task EnqueueMovementTransitionAsync(PersonOrganizationalMovement movement, long previousId,
        PersonOrganizationalAssignment next, bool returning, CancellationToken ct, long? authorizingTaskId = null,
        IReadOnlyList<AcceptedLogicalAccountDecision>? accountDecisions = null)
    {
        var parent = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .SingleAsync(x => x.Id == (authorizingTaskId ?? movement.PreparationQueueItemId), ct);
        var authority = PolicyAccessReconciliationCheckpoint.Read(parent.ResultJson)
            ?? throw new InvalidOperationException("El movimiento no conserva sus destinos autorizados.");
        if (authority.EntityType != nameof(PersonOrganizationalAssignment) || authority.EntityId != (authorizingTaskId.HasValue ? previousId : movement.SourceAssignmentId)
            || !authority.PersonScopes.TryGetValue(movement.PersonId, out var approved))
            throw new InvalidOperationException("El alcance autorizado no corresponde al movimiento.");
        var queue = await EnqueueAccessReconciliationAsync(movement.PersonId, next.Id, next.ValidFrom,
            ExecutionOperationTypes.Move, movement.Reason,
            ct, previousAssignmentId: previousId);
        var actual = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson)!.PersonScopes[movement.PersonId];
        var reverse = returning && !authorizingTaskId.HasValue;
        var allowedGrants = reverse ? approved.RemovedTechnicalRoleIds : approved.GrantTechnicalRoleIds;
        var allowedPermissions = reverse ? approved.RemovedTechnicalPermissionIds : approved.GrantTechnicalPermissionIds;
        var allowedRevokes = reverse ? approved.GrantTechnicalRoleIds : approved.RemovedTechnicalRoleIds;
        var allowedPermissionRevokes = reverse ? approved.GrantTechnicalPermissionIds : approved.RemovedTechnicalPermissionIds;
        if ((actual.GrantTechnicalRoleIds ?? []).Except(allowedGrants ?? []).Any()
            || (actual.GrantTechnicalPermissionIds ?? []).Except(allowedPermissions ?? []).Any()
            || (actual.RemovedTechnicalRoleIds ?? []).Except(allowedRevokes ?? []).Any()
            || (actual.RemovedTechnicalPermissionIds ?? []).Except(allowedPermissionRevokes ?? []).Any())
            throw new InvalidOperationException("Cambió la composición del movimiento aprobado. Debe revisarse antes de aplicar nuevas concesiones.");
        queue.ResultJson = new PolicyAccessReconciliationCheckpoint(queue.EntityType, next.Id,
            new Dictionary<long, PolicyAccessReconciliationScope> { [movement.PersonId] = actual with { AccountIds = approved.AccountIds } }).Write(queue.ResultJson);
        TemporalAccessDestinationBinding.Copy(parent, queue, required: true);
        queue.ParentExecutionQueueItemId = parent.Id;
        var payload = JsonNode.Parse(queue.PayloadJson)!.AsObject();
        payload["movementId"] = movement.Id;
        payload["previousAssignmentId"] = previousId;
        payload["transitionAt"] = JsonValue.Create(next.ValidFrom);
        payload["isReturn"] = returning;
        var transitionDecisions = accountDecisions?.Where(row => row.IsReturn == returning).ToArray();
        if (transitionDecisions is not null)
            payload["logicalAccountDecisions"] = JsonSerializer.SerializeToNode(transitionDecisions);
        queue.PayloadJson = payload.ToJsonString();
        await _db.SaveChangesAsync(ct);
        await ScheduledLogicalAccountPreparation.EnqueueAsync(_db, queue, transitionDecisions, ct);
        using var parentPayload = JsonDocument.Parse(parent.PayloadJson);
        var manualReturn = authorizingTaskId.HasValue
            && parentPayload.RootElement.TryGetProperty("operationVariant", out var parentVariant)
            && parentVariant.GetString() == OrganizationalPlanOperations.CompensateMovement;
        await OrganizationalNoticeService.CaptureAsync(_db, queue, returning ? "Return" : "Move",
            next.Id, next.ValidFrom, ct, previousId, parent.Id, movement.Id,
            automatic: returning && !manualReturn, now: _clock.GetUtcNow());
    }
}
