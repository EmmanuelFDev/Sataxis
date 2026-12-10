using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Agile;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    public Task<UseCaseResponse> PlanAssignmentAsync(Guid id, string operation, AgileAssignmentPlanRequest request,
        CancellationToken cancellationToken = default) => ExecuteModelRegistrationAsync(async ct =>
    {
        var assignment = await _db.PersonAgileRoleAssignments.SingleOrDefaultAsync(x => x.PublicId == id, ct);
        if (assignment is null) return UseCaseResponse.NotFound("No se encontró la asignación Agile.");
        await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, assignment.PersonId, ct);
        await _db.Entry(assignment).ReloadAsync(ct);
        UpdateVersion.RequireMatch(request.RowVersion, assignment.RowVersion);
        if (await HasPendingAssignmentChangeAsync(assignment.Id, ct))
            return UseCaseResponse.Conflict("La asignación tiene una operación pendiente. Resuélvala antes de modificar la programación.");
        var before = AssignmentPlanSnapshot(assignment);
        var after = before.DeepClone().AsObject();
        var validation = await BuildAssignmentPlanAsync(assignment, operation, request.EffectiveAt, request.Validity, after, ct);
        if (validation is not null) return validation;
        var required = await RequireAssignmentPlanAsync(operation, before, after, request, ct);
        AgileAssignmentAccountChoices? accountChoices = null;
        if (operation == AgileAssignmentPlanOperations.EditValidity && request.LogicalAccountDecisions is { } submitted)
        {
            var (futureStart, requirements) = await ReadValidityEditAccountRequirementsAsync(assignment, request.Validity!, ct);
            var accepted = await LogicalAccountDecisionValidation.AcceptAsync(_db, _currentSysUser?.SysUserPublicId, submitted, requirements, ct);
            accountChoices = new(futureStart, accepted);
        }
        var response = await _tasks.PrepareEntityAsync(new(nameof(PersonAgileRoleAssignment), assignment.Id,
            ExecutionQueueTypes.FormalOrganizationLifecycle, ExecutionOperationTypes.UpdateAttributes,
            operation switch
            {
                AgileAssignmentPlanOperations.Close => "Programar finalización Agile",
                AgileAssignmentPlanOperations.ExtendValidity => "Prorrogar vigencia Agile",
                AgileAssignmentPlanOperations.EditValidity => "Editar vigencia de la asignación Agile",
                _ => "Cancelar programación Agile"
            },
            request.Reason?.Trim(), before.ToJsonString(), after.ToJsonString(), [assignment.PersonId],
            OperationVariant: operation, BaseRowVersion: request.RowVersion,
            ModelDefinitionJson: accountChoices is null ? null : JsonSerializer.Serialize(accountChoices),
            RequiredResourcePermissionKeys: required), ct);
        if (response.Value is AccessChangeTaskDto receipt && operation == AgileAssignmentPlanOperations.EditValidity)
        {
            await PersonFunctionPolicyPersistence.ValidatePersonAsync(_db, assignment.PersonId, ct);
            await CaptureAssignmentValidityEditScopeAsync(assignment, receipt.InternalId, ct);
        }
        else if (operation == AgileAssignmentPlanOperations.ExtendValidity && (int)response.Status < 400)
        {
            var registered = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(x => !x.IsDeleted && x.EntityType == nameof(PersonAgileRoleAssignment) && x.EntityId == assignment.Id)
                .OrderByDescending(x => x.Id).FirstAsync(ct);
            var queue = _db.ExecutionQueueItems.Local.SingleOrDefault(x => x.Id == registered.Id);
            if (queue is null) { _db.Attach(registered); queue = registered; }
            var scope = await new PolicyAccessReconciliationScopeService(_db)
                .ForAgileAssignmentsAsync(assignment.PersonId, [assignment.Id], ct, includeSourceHistory: false);
            scope = await new PolicyAccessReconciliationScopeMaterializer(_db).MaterializeAsync(scope, ct);
            scope = scope with { ReconcileRemovedTargets = false, RemovedRequestedTechnicalRoleIds = [],
                RemovedTechnicalRoleIds = [], RemovedTechnicalPermissionIds = [],
                GrantTechnicalRoleIds = scope.TechnicalRoleIds, GrantTechnicalPermissionIds = scope.TechnicalPermissionIds };
            queue.ResultJson = new PolicyAccessReconciliationCheckpoint(queue.EntityType, assignment.Id,
                new Dictionary<long, PolicyAccessReconciliationScope> { [assignment.PersonId] = scope }).Write(queue.ResultJson);
            await TemporalAccessDestinationBinding.CaptureAsync(_db, queue, ct);
        }
        return response;
    }, cancellationToken);

    public Task<UseCaseResponse> ApplyAssignmentPlanAsync(long assignmentId, long queueId,
        CancellationToken cancellationToken = default) => ExecuteModelRegistrationAsync(async ct =>
    {
        var queue = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters().SingleAsync(x => x.Id == queueId, ct);
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        var operation = payload.RootElement.GetProperty("operationVariant").GetString() ?? "";
        var checkpoint = await GovernedLifecycleCheckpoint.ReadAsync(_db, queueId, nameof(PersonAgileRoleAssignment),
            assignmentId, ExecutionQueueTypes.FormalOrganizationLifecycle, operation, ct, ExecutionOperationTypes.UpdateAttributes);
        if (checkpoint.AppliedAt.HasValue) return UseCaseResponse.Ok(new { applied = true, alreadyApplied = true });
        var assignment = await _db.PersonAgileRoleAssignments.SingleAsync(x => x.Id == assignmentId, ct);
        await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, assignment.PersonId, ct);
        await _db.Entry(assignment).ReloadAsync(ct);
        var extending = operation == AgileAssignmentPlanOperations.ExtendValidity;
        if (extending)
        {
            var original = JsonNode.Parse(checkpoint.BeforeJson)!.AsObject();
            var current = AssignmentPlanSnapshot(assignment);
            original.Remove("RowVersion"); current.Remove("RowVersion");
            // El vencimiento puede recalcular contadores mientras espera la prórroga.
            // Conservar todos los campos de negocio originales bajo el bloqueo de Persona.
            GovernedModelUpdateIntent.RequireSameJson(original.ToJsonString(), current.ToJsonString());
        }
        else GovernedLifecycleCheckpoint.RequireOriginalState(checkpoint, assignment.RowVersion, AssignmentPlanSnapshot(assignment));
        var proposed = JsonNode.Parse(checkpoint.AfterJson)!.AsObject();
        var after = AssignmentPlanSnapshot(assignment);
        var editing = operation == AgileAssignmentPlanOperations.EditValidity;
        var editedValidity = editing ? new AgileAssignmentValidityChange(proposed["AssignmentMode"]!.GetValue<string>(),
            proposed["ValidFrom"]?.GetValue<DateTimeOffset>(), proposed["ValidTo"]?.GetValue<DateTimeOffset>()) : null;
        var validation = await BuildAssignmentPlanAsync(assignment, operation,
            proposed["ValidTo"]?.GetValue<DateTimeOffset>(), editedValidity, after, ct);
        if (validation is not null) return validation;
        if (extending) after["RowVersion"] = proposed["RowVersion"]!.DeepClone();
        GovernedModelUpdateIntent.RequireSameJson(checkpoint.AfterJson, after.ToJsonString());
        if (editing)
            return await ApplyAssignmentValidityEditAsync(assignment, editedValidity!, queue, checkpoint, ct);
        // Sólo retirar las transiciones automáticas de esta asignación; nunca las del Rol o la estructura.
        var temporalTasks = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted && x.EntityId == assignmentId
            && (x.EntityType.StartsWith("AgileExpiration:PersonAgileRoleAssignment:")
                || operation == AgileAssignmentPlanOperations.CancelFuture && x.EntityType.StartsWith("AgileActivation:PersonAgileRoleAssignment:")))
            .ToArrayAsync(ct);
        await AssignmentPlanTaskCancellation.CancelAsync(_db, temporalTasks, DateTimeOffset.UtcNow, ct);
        if (operation == AgileAssignmentPlanOperations.CancelFuture)
            await AccessExclusionRules.DiscardAsync(_db, [assignment.Id], true, ct);
        assignment.EndDate = proposed["ValidTo"]?.GetValue<DateTimeOffset>();
        assignment.AssignmentMode = proposed["AssignmentMode"]!.GetValue<string>();
        assignment.Status = proposed["Status"]!.GetValue<string>();
        await _db.SaveChangesAsync(ct);
        await GovernedLifecycleCheckpoint.MarkAppliedAsync(_db, checkpoint, ct);
        if (operation == AgileAssignmentPlanOperations.ExtendValidity)
        {
            var originalScope = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson);
            if (originalScope is null || !originalScope.PersonScopes.TryGetValue(assignment.PersonId, out var scope))
                throw new InvalidOperationException("La prórroga no conserva los destinos de la asignación.");
            var reason = payload.RootElement.TryGetProperty("reason", out var reasonValue)
                && reasonValue.ValueKind == JsonValueKind.String ? reasonValue.GetString() : null;
            var now = DateTimeOffset.UtcNow;
            if ((await ReadAssignmentValidityAsync(_db, assignment, ct)).EffectiveValidity?.Contains(now) == true)
                await PersonDefinitionContinuation.EnqueueAsync(_db, nameof(PersonAgileRoleAssignment), assignment.Id,
                    assignment.PersonId, now, scope, reason ?? string.Empty, queueId, ct, ExecutionOperationTypes.UpdateAttributes);
        }
        await new AgileExpirationService(_db).RefreshSourceScheduleAsync(nameof(PersonAgileRoleAssignment), assignment.Id, ct, queueId);
        await AgileCatalogNotice.CaptureAssignmentAsync(_db, assignment, queueId, false, ct, validity: true, planOperation: operation);
        return UseCaseResponse.Ok(new { applied = true, id = assignment.PublicId, message = "Se aplicó la programación de la asignación Agile." });
    }, cancellationToken);

    private async Task<UseCaseResponse?> BuildAssignmentPlanAsync(PersonAgileRoleAssignment assignment, string operation,
        DateTimeOffset? effectiveAt, AgileAssignmentValidityChange? editedValidity, JsonObject after, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        if (assignment.RemovalRequestedAt.HasValue || (assignment.Status is not ("Activo" or "Active")
            && !(operation == AgileAssignmentPlanOperations.EditValidity && assignment.Status == "Temporal")))
            return UseCaseResponse.Conflict("Sólo se puede modificar la programación de una asignación aplicada y sin retiro pendiente.");
        if (operation == AgileAssignmentPlanOperations.EditValidity)
            return await BuildAssignmentValidityEditAsync(assignment, editedValidity, after, ct);
        if (operation == AgileAssignmentPlanOperations.CancelFuture)
        {
            if (!assignment.StartDate.HasValue || assignment.StartDate <= now)
                return UseCaseResponse.Conflict("La asignación ya comenzó. Utilice Finalizar para conservar su historia.");
            after["Status"] = "Cancelado";
            return null;
        }
        if (operation == AgileAssignmentPlanOperations.Close)
        {
            if (!effectiveAt.HasValue || effectiveAt <= now || effectiveAt <= assignment.StartDate
                || assignment.EndDate.HasValue && effectiveAt >= assignment.EndDate)
                return UseCaseResponse.BadRequest("La finalización debe ser futura, posterior al inicio y anterior al fin actual.");
            after["ValidTo"] = JsonValue.Create(effectiveAt.Value.ToUniversalTime());
            after["AssignmentMode"] = "Temporal";
            return null;
        }
        var extending = operation == AgileAssignmentPlanOperations.ExtendValidity;
        if (!extending && operation != AgileAssignmentPlanOperations.CancelClosure)
            return UseCaseResponse.BadRequest("La operación sobre la programación Agile no es válida.");
        if (extending && (!assignment.EndDate.HasValue || !effectiveAt.HasValue || effectiveAt <= now
            || effectiveAt <= assignment.EndDate || effectiveAt <= assignment.StartDate))
            return UseCaseResponse.BadRequest("La prórroga debe ser futura y posterior al fin actual y al inicio de la asignación.");
        if (!extending && (!assignment.EndDate.HasValue || assignment.EndDate <= now))
            return UseCaseResponse.Conflict("La asignación no tiene una finalización futura que pueda cancelarse.");
        var closing = extending ? null : await (from snapshot in _db.AccessChangeEntitySnapshots
            join task in ExecutionQueueDependencyQuery.ReadCommitted(_db) on snapshot.ExecutionQueueItemId equals task.Id
            where snapshot.EntityType == nameof(PersonAgileRoleAssignment) && snapshot.EntityId == assignment.Id
                && snapshot.AppliedAt.HasValue && !snapshot.RevertedAt.HasValue
                && task.JobType == ExecutionQueueTypes.FormalOrganizationLifecycle
            orderby snapshot.AppliedAt descending, snapshot.Id descending
            select new { snapshot.BeforeJson, snapshot.AfterJson, task.PayloadJson }).FirstOrDefaultAsync(ct);
        DateTimeOffset? restoredEnd = extending ? effectiveAt!.Value.ToUniversalTime() : null;
        var restoredMode = extending ? assignment.AssignmentMode : "Permanente";
        if (closing is not null)
        {
            using var taskPayload = JsonDocument.Parse(closing.PayloadJson);
            var previous = JsonNode.Parse(closing.BeforeJson)!.AsObject();
            var applied = JsonNode.Parse(closing.AfterJson)!.AsObject();
            if (taskPayload.RootElement.GetProperty("operationVariant").GetString() == AgileAssignmentPlanOperations.Close
                && applied["ValidTo"]?.GetValue<DateTimeOffset>() == assignment.EndDate)
            {
                restoredEnd = previous["ValidTo"]?.GetValue<DateTimeOffset>();
                restoredMode = previous["AssignmentMode"]!.GetValue<string>();
            }
        }
        var validation = await ValidateAssignmentPlanPeriodAsync(assignment, new(assignment.StartDate ?? now, restoredEnd), ct);
        if (validation is not null) return validation;
        after["ValidTo"] = JsonValue.Create(restoredEnd);
        after["AssignmentMode"] = restoredMode;
        return null;
    }

    private async Task<UseCaseResponse?> ValidateAssignmentPlanPeriodAsync(PersonAgileRoleAssignment assignment,
        AgileValidityPeriod period, CancellationToken ct)
    {
        var (start, end) = period;
        var structureId = assignment.StructureType switch
        {
            "Tribe" => assignment.TribeId, "Squad" => assignment.SquadId,
            "Chapter" => assignment.ChapterId, _ => assignment.GuildId
        };
        if (!structureId.HasValue || await ReadAssignmentContextAsync(_db, assignment.StructureType,
            structureId.Value, assignment.AgileRoleId, ct) is null)
            return UseCaseResponse.Conflict("Se requiere una estructura disponible y un Rol Agile con configuración activa. Si es un Squad, su Tribe debe existir y estar disponible.");
        var allowMultiple = await PersonFunctionPolicyPersistence.ReadAllowMultipleAsync(_db, ct);
        var otherAssignments = _db.PersonAgileRoleAssignments.Where(x => x.Id != assignment.Id && x.PersonId == assignment.PersonId
            && x.Status != "Cancelado" && x.Status != "Cancelled" && x.Status != "Removido" && x.Status != "Removed"
            && (!start.HasValue || !x.EndDate.HasValue || x.EndDate > start)
            && (!end.HasValue || !x.StartDate.HasValue || x.StartDate < end));
        if (!allowMultiple)
            await EnsureNoTribeAndSquadAssignmentConflictAsync(otherAssignments, assignment.StructureType, structureId.Value, ct);
        if (await otherAssignments.AnyAsync(x =>
            (x.Status == "Activo" || x.Status == "Active" || x.Status == "Temporal" || x.Status.StartsWith("Pendiente"))
            && x.StructureType == assignment.StructureType && x.TribeId == assignment.TribeId && x.SquadId == assignment.SquadId
            && x.ChapterId == assignment.ChapterId && x.GuildId == assignment.GuildId
            && (!allowMultiple || x.AgileRoleId == assignment.AgileRoleId), ct))
            return UseCaseResponse.Conflict("Otra asignación Agile ocupa el período solicitado.");
        return null;
    }

    private static JsonObject AssignmentPlanSnapshot(PersonAgileRoleAssignment assignment)
    {
        var snapshot = JsonSerializer.SerializeToNode(BuildPersonAgileRoleAssignmentSnapshot(assignment.Id, assignment.PersonId,
            assignment.StructureType, assignment.TribeId, assignment.SquadId, assignment.ChapterId, assignment.GuildId,
            assignment.AgileRoleId, assignment.AssignmentMode, assignment.StartDate, assignment.EndDate, assignment.Status))!.AsObject();
        snapshot["RowVersion"] = Convert.ToBase64String(assignment.RowVersion);
        return snapshot;
    }
}
