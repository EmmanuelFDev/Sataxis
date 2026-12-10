using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonOrganizationalAssignmentLifecycleService
{
    public async Task<UseCaseResponse> PreviewPrimaryApprovalAsync(Guid id, MakePrimaryPersonOrganizationalAssignmentRequest request,
        Guid requester, CancellationToken ct = default)
    {
        var target = await _db.PersonOrganizationalAssignments.AsNoTracking().SingleOrDefaultAsync(row => row.PublicId == id && !row.IsDeleted, ct);
        if (target is null) return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
        await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, target.PersonId, ct);
        if (await HasOpenMovementAsync(target.PersonId, ct))
            return UseCaseResponse.Conflict("Resuelva el movimiento primario antes de cambiar la Posición principal.");
        if (await HasPendingOrganizationalCommandAsync(target.Id, null, ct))
            return UseCaseResponse.Conflict("La asignación tiene otra operación pendiente.");
        var periods = await PeriodsAsync(target.PersonId, ct);
        var selected = periods.SingleOrDefault(period => period.Id == id);
        if (selected is null || selected.ValidFrom >= request.EffectiveAt
            || selected.ValidTo is DateTimeOffset end && end <= request.EffectiveAt)
            return UseCaseResponse.BadRequest("La fecha elegida debe quedar dentro de la vigencia de la asignación.");
        if (selected.IsPrimary) return UseCaseResponse.Ok(new ApprovalPreviewDto([]));
        var change = new OrganizationalAssignmentPrimaryChangeDefinition(request.EffectiveAt);
        var beforeJson = JsonSerializer.Serialize(new OrganizationalAssignmentPrimaryDefinition(id, change, periods), PersonDefinitionModelCommand.Json);
        var afterJson = JsonSerializer.Serialize(new OrganizationalAssignmentPrimaryDefinition(id, change, [selected with { IsPrimary = true }]), PersonDefinitionModelCommand.Json);
        return await PreviewExistingAssignmentAsync(target.Id, ExecutionOperationTypes.UpdatePrimaryOrganizationalPosition,
            requester, JsonSerializer.Serialize(new { beforeJson, afterJson }), ct);
    }

    public async Task<UseCaseResponse> PreviewRemovalApprovalAsync(Guid id, DateTimeOffset? effectiveAt, Guid requester,
        CancellationToken ct = default)
    {
        var assignment = await _db.PersonOrganizationalAssignments.AsNoTracking().SingleOrDefaultAsync(row => row.PublicId == id && !row.IsDeleted, ct);
        if (assignment is null) return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
        if (effectiveAt is DateTimeOffset instant && await ValidateCloseAsync(assignment, instant, ct) is { } validation)
            return validation;
        if (!effectiveAt.HasValue && assignment.ValidFrom <= _clock.GetUtcNow())
            return UseCaseResponse.BadRequest("La cancelación exige una asignación futura.");
        if (await HasPendingDeletionAsync(assignment.Id, ct) || await HasPendingOrganizationalCommandAsync(assignment.Id, null, ct))
            return UseCaseResponse.Conflict("La asignación tiene otra operación pendiente.");
        return await PreviewExistingAssignmentAsync(assignment.Id, ExecutionOperationTypes.RemoveOrganizationalAssignment, requester, "{}", ct);
    }

    private async Task<UseCaseResponse> PreviewExistingAssignmentAsync(long id, string operation, Guid requester, string payload, CancellationToken ct)
    {
        var item = new ExecutionQueueItem
        {
            EntityType = nameof(PersonOrganizationalAssignment), EntityId = id, JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            OperationType = operation, PayloadJson = payload,
            RequestedBySysUserId = await ApprovalPreviewPresentation.RequireRequesterAsync(_db, requester, ct)
        };
        return UseCaseResponse.Ok(await new ModelApprovalPreview(_db).ReadAsync(item, [new(nameof(Person), operation)], ct));
    }

    public async Task<UseCaseResponse> PreviewAssignmentApprovalAsync(CreatePersonOrganizationalAssignmentRequest request,
        Guid requester, CancellationToken ct = default)
    {
        await RequireAssignmentChangePermissionsAsync(ExecutionOperationTypes.AssignOrganizationalPosition, request.Exclusions is not null, ct);
        if (ValidatePeriod(request.ValidFrom, request.ValidTo) is { } periodIssue) return periodIssue;
        var person = await _db.Persons.AsNoTracking().SingleOrDefaultAsync(row => row.PublicId == request.PersonId && !row.CreationPending, ct);
        if (person is null) return UseCaseResponse.NotFound("No se encontró la Identidad disponible para la asignación.");
        var pair = await _db.OrganizationUnitPositions.AsNoTracking().Where(row => row.PublicId == request.OrganizationUnitPositionId)
            .Select(row => (long?)row.Id).SingleOrDefaultAsync(ct);
        if (pair is null) return UseCaseResponse.BadRequest("La combinación de Unidad y Posición no está disponible.");
        await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, person.Id, ct);
        if (await ValidateParentsAsync(person.Id, pair.Value, ct) is { } parentIssue) return parentIssue;
        if (await HasBlockingOverlapAsync(person.Id, pair.Value, request.IsPrimary, request.ValidFrom, request.ValidTo, null, ct))
            return UseCaseResponse.Conflict("La asignación se superpone con otra asignación de la misma combinación o con otra asignación principal.");
        var after = JsonSerializer.Serialize(new OrganizationalAssignmentCreationDefinition(OrganizationalAssignmentDefinition.From(request)), PersonDefinitionModelCommand.Json);
        var item = new ExecutionQueueItem
        {
            EntityType = nameof(Person), EntityId = person.Id, JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            OperationType = ExecutionOperationTypes.AssignRelation,
            RequestedBySysUserId = await ApprovalPreviewPresentation.RequireRequesterAsync(_db, requester, ct),
            PayloadJson = JsonSerializer.Serialize(new { afterJson = after })
        };
        var approval = await new ModelApprovalPreview(_db).ReadAsync(item,
            [new(nameof(Person), ExecutionOperationTypes.AssignOrganizationalPosition)], ct);
        var needs = await ReadAssignmentAccountRequirementsAsync(person.Id, pair.Value, request, ct);
        return UseCaseResponse.Ok(approval with { LogicalAccountRequirements = needs });
    }

    private async Task<UseCaseResponse> PrepareAssignmentCreationAsync(CreatePersonOrganizationalAssignmentRequest request, CancellationToken ct)
    {
        var required = await RequireAssignmentChangePermissionsAsync(
            ExecutionOperationTypes.AssignOrganizationalPosition, request.Exclusions is not null, ct);
        var personId = await _db.Persons.AsNoTracking().Where(x => x.PublicId == request.PersonId).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        if (!personId.HasValue) return UseCaseResponse.NotFound("No se encontró la Identidad disponible para la asignación.");
        return await SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, personId.Value, token);
            var person = await _db.Persons.SingleOrDefaultAsync(x => x.PublicId == request.PersonId, token);
            if (person is null) return UseCaseResponse.NotFound("No se encontró la Identidad disponible para la asignación.");
            await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, person.Id, token);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(nameof(PersonOrganizationalAssignment), ExecutionOperationTypes.AssignRelation)], false, token);
            string? reason;
            try { reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode); }
            catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
            IReadOnlyList<AcceptedLogicalAccountDecision>? accountDecisions = null;
            if (request.LogicalAccountDecisions is { } submitted)
            {
                var pairId = await _db.OrganizationUnitPositions.AsNoTracking()
                    .Where(pair => pair.PublicId == request.OrganizationUnitPositionId)
                    .Select(pair => (long?)pair.Id).SingleOrDefaultAsync(token);
                if (pairId is null) return UseCaseResponse.BadRequest("La combinación de Unidad y Posición no está disponible.");
                var rows = await ReadAssignmentAccountRequirementsAsync(person.Id, pairId.Value, request, token);
                var accepted = await AcceptLogicalAccountDecisionsAsync(submitted, rows, token);
                if (accepted.Error is not null) return accepted.Error;
                accountDecisions = accepted.Decisions;
            }
            if (!await GovernedCatalogCommand.NeedsGovernanceAsync(_db, nameof(PersonOrganizationalAssignment), [ExecutionOperationTypes.AssignRelation], token))
            {
                await PersonDefinitionModelCommand.RequireAssignmentAdmissionAsync(_db, person.Id, request.OrganizationUnitPositionId, null, token);
                using var authority = new PersonDefinitionExecution(_db, person.Id, applying: true);
                return await CreateAppliedAsync(request with { OperationReason = reason }, accountDecisions, token);
            }
            var dependencies = await PersonDefinitionDependencies.AssignmentAsync(_db, person.Id, request.OrganizationUnitPositionId, null, token);
            PolicyAccessReconciliationScope scope = PolicyAccessReconciliationScope.Empty;
            var result = await PersonDefinitionPreview.RunAsync(_db, person.Id, async () =>
            {
                var response = await CreateAsync(request, token);
                if ((int)response.Status < 400)
                {
                    var assignment = await _db.PersonOrganizationalAssignments.SingleAsync(x => x.PersonId == person.Id
                        && x.OrganizationUnitPosition!.PublicId == request.OrganizationUnitPositionId
                        && x.ValidFrom == request.ValidFrom && x.ValidTo == request.ValidTo, token);
                    scope = await new PolicyAccessReconciliationScopeMaterializer(_db).MaterializeAsync(
                        await new PolicyAccessReconciliationScopeService(_db).ForOrganizationalAssignmentAsync(person.Id, assignment.Id, token), token);
                }
                return response;
            }, token);
            if ((int)result.Status >= 400) return result;
            person = await _db.Persons.SingleAsync(x => x.Id == person.Id, token);
            var task = await PersonDefinitionModelCommand.PrepareAsync(_db, _tasks, person, person.Id,
                PersonDefinitionModelCommand.OrganizationalAssignment, new OrganizationalAssignmentCreationDefinition(OrganizationalAssignmentDefinition.From(request), accountDecisions),
                "{}", JsonSerializer.Serialize(new PersonAssignmentDefinitionEvidence(dependencies, scope), PersonDefinitionModelCommand.Json), [new(nameof(PersonOrganizationalAssignment), ExecutionOperationTypes.AssignRelation)],
                "Asignar Posición a la Identidad", token, reason: reason, requiredPermissions: required);
            await _audit.WriteCapturedChangeAsync("RequestOrganizationalAssignment", nameof(Person), person.PublicId,
                before: null, after: request with { OperationReason = null }, context: new { TaskId = task.Id },
                justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: token,
                message: "Se solicitó el alta de la asignación; se conserva la organización vigente hasta su aplicación.");
            return UseCaseResponse.Created(new GovernedUpdateReceipt(false, "personOrganizationalAssignment", person.PublicId, task.Id, task));
        }, ct, IsolationLevel.Serializable);
    }

    private async Task<UseCaseResponse> PreparePrimaryChangeAsync(Guid id, MakePrimaryPersonOrganizationalAssignmentRequest request, CancellationToken ct)
    {
        var personId = await _db.PersonOrganizationalAssignments.AsNoTracking().Where(x => x.PublicId == id).Select(x => (long?)x.PersonId).SingleOrDefaultAsync(ct);
        if (!personId.HasValue) return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
        return await SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, personId.Value, token);
            var target = await _db.PersonOrganizationalAssignments.SingleOrDefaultAsync(x => x.PublicId == id, token);
            if (target is null) return UseCaseResponse.NotFound("No se encontró la asignación organizativa.");
            await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, target.PersonId, token);
            if (await GovernedCatalogCommand.PendingAsync(_db, nameof(PersonOrganizationalAssignment), target.Id, token))
                return UseCaseResponse.Conflict("La asignación tiene otro cambio pendiente.");
            if (!await GovernedCatalogCommand.NeedsGovernanceAsync(_db, nameof(Person), [ExecutionOperationTypes.UpdatePrimaryOrganizationalPosition], token))
            {
                var pair = await _db.OrganizationUnitPositions.Where(x => x.Id == target.OrganizationUnitPositionId).Select(x => x.PublicId).SingleAsync(token);
                await PersonDefinitionModelCommand.RequireAssignmentAdmissionAsync(_db, target.PersonId, pair, null, token);
                using var authority = new PersonDefinitionExecution(_db, target.PersonId, applying: true);
                return await MakePrimaryAsync(id, request, token);
            }
            var dependencies = await PersonDefinitionDependencies.AssignmentAsync(_db, target.PersonId, null, null, token);
            var before = await PeriodsAsync(target.PersonId, token);
            var after = before;
            var result = await PersonDefinitionPreview.RunAsync(_db, target.PersonId, async () =>
            {
                var response = await MakePrimaryAsync(id, request, token);
                if ((int)response.Status < 400) after = await PeriodsAsync(target.PersonId, token);
                return response;
            }, token);
            if ((int)result.Status >= 400 || before.SequenceEqual(after)) return result;
            target = await _db.PersonOrganizationalAssignments.SingleAsync(x => x.PublicId == id, token);
            var task = await PersonDefinitionModelCommand.PrepareAsync(_db, _tasks, target, target.PersonId,
                PersonDefinitionModelCommand.PrimaryAssignment, new OrganizationalAssignmentPrimaryDefinition(id, new(request.EffectiveAt), after),
                JsonSerializer.Serialize(new OrganizationalAssignmentPrimaryDefinition(id, new(request.EffectiveAt), before), PersonDefinitionModelCommand.Json),
                dependencies, [new(nameof(PersonOrganizationalAssignment), ExecutionOperationTypes.UpdateAttributes)],
                "Cambiar la Posición principal de la Identidad", token, reason: request.Reason);
            await WriteAuditAsync("RequestPrimaryChange", target, before, new { Change = request, TaskId = task.Id },
                "Se solicitó el cambio completo de principal; los períodos anteriores se conservan hasta aprobar y aplicar.", token);
            return UseCaseResponse.Accepted(new GovernedUpdateReceipt(false, "personOrganizationalAssignment", target.PublicId, task.Id, task));
        }, ct, IsolationLevel.Serializable);
    }

    public Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var people = payload.RootElement.GetProperty("personIds").Deserialize<long[]>() ?? [];
            if (people.Length != 1 || people[0] <= 0) throw new InvalidOperationException("El comando no conserva una única Identidad afectada.");
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            await PersonFunctionPolicyPersistence.AcquirePersonAsync(_db, people[0], ct);
            var variant = payload.RootElement.GetProperty("operationVariant").GetString();
            var creation = variant == PersonDefinitionModelCommand.OrganizationalAssignment;
            if (!creation && variant != PersonDefinitionModelCommand.PrimaryAssignment)
                throw new InvalidOperationException("La tarea no contiene un alta de asignación ni un cambio de principal.");
            var entityType = creation ? nameof(Person) : nameof(PersonOrganizationalAssignment);
            var operation = creation ? ExecutionOperationTypes.AssignRelation : ExecutionOperationTypes.UpdateAttributes;
            var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, entityType, task.EntityId ?? 0,
                ExecutionQueueTypes.FormalOrganizationLifecycle, snapshot.AfterJson, [operation], ct);
            if (checkpoint.Applied) return;
            PersonDefinitionModelCommand.RequireScopes(payload.RootElement, [new(nameof(PersonOrganizationalAssignment), operation)]);
            checkpoint.RequireOperations([operation]);
            if (creation)
            {
                var evidence = JsonSerializer.Deserialize<PersonAssignmentDefinitionEvidence>(
                    payload.RootElement.GetProperty("modelDefinitionJson").GetString() ?? "{}", PersonDefinitionModelCommand.Json)
                    ?? throw new InvalidOperationException("El comando no conserva su alcance y dependencias originales.");
                var definition = GovernedModelDefinitionJson.Read<OrganizationalAssignmentCreationDefinition>(snapshot.AfterJson, "El cambio no conserva una definición aprobada válida.", PersonDefinitionModelCommand.Json);
                var person = await _db.Persons.SingleAsync(x => x.Id == task.EntityId && x.PublicId == definition.Assignment.PersonId, ct);
                if (person.Id != people[0]) throw new InvalidOperationException("La asignación no corresponde a la Identidad aprobada.");
                await _db.Entry(person).ReloadAsync(ct); checkpoint.RequireVersion(person.RowVersion);
                await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, person.Id, ct, taskId);
                GovernedModelUpdateIntent.RequireSameJson(await PersonDefinitionDependencies.AssignmentAsync(_db, person.Id,
                    definition.Assignment.OrganizationUnitPositionId, null, ct), evidence.Dependencies);
                using var authority = new PersonDefinitionExecution(_db, person.Id, applying: true, taskId, accessScope: evidence.AccessScope);
                var result = await CreateAppliedAsync(definition.Assignment.ToRequest(), definition.LogicalAccountDecisions, ct);
                RequireDefinitionSuccess(result);
                await checkpoint.CompleteAsync(_db, [person.Id], ct);
            }
            else
            {
                var definition = GovernedModelDefinitionJson.Read<OrganizationalAssignmentPrimaryDefinition>(snapshot.AfterJson, "El cambio no conserva una definición aprobada válida.", PersonDefinitionModelCommand.Json);
                var target = await _db.PersonOrganizationalAssignments.SingleAsync(x => x.Id == task.EntityId && x.PublicId == definition.AssignmentId, ct);
                if (target.PersonId != people[0]) throw new InvalidOperationException("El cambio de principal no corresponde a la Identidad aprobada.");
                await _db.Entry(target).ReloadAsync(ct); checkpoint.RequireVersion(target.RowVersion);
                await PersonDefinitionModelCommand.RequireNoPendingAsync(_db, target.PersonId, ct, taskId);
                GovernedModelUpdateIntent.RequireSameJson(await PersonDefinitionDependencies.AssignmentAsync(_db, target.PersonId, null, null, ct),
                    payload.RootElement.GetProperty("modelDefinitionJson").GetString() ?? "{}");
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(await PeriodsAsync(target.PersonId, ct), PersonDefinitionModelCommand.Json),
                    JsonSerializer.Serialize(GovernedModelDefinitionJson.Read<OrganizationalAssignmentPrimaryDefinition>(snapshot.BeforeJson, "El cambio no conserva una definición aprobada válida.", PersonDefinitionModelCommand.Json).Periods, PersonDefinitionModelCommand.Json));
                var prior = GovernedModelDefinitionJson.Read<OrganizationalAssignmentPrimaryDefinition>(snapshot.BeforeJson, "El cambio no conserva una definición aprobada válida.", PersonDefinitionModelCommand.Json).Periods.Select(x => x.Id).ToHashSet();
                var continuationIds = definition.Periods.Where(x => !prior.Contains(x.Id) && x.ContinuationOfAssignmentId.HasValue)
                    .ToDictionary(x => x.ContinuationOfAssignmentId!.Value, x => x.Id);
                using var authority = new PersonDefinitionExecution(_db, target.PersonId, applying: true, taskId, continuationIds: continuationIds);
                RequireDefinitionSuccess(await MakePrimaryAsync(definition.AssignmentId, definition.Change.ToRequest(GovernedModelUpdateIntent.ReadReason(task)), ct));
                await checkpoint.CompleteAsync(_db, [target.PersonId], ct);
            }
        }, cancellationToken, IsolationLevel.Serializable);

    private static void RequireDefinitionSuccess(UseCaseResponse result)
    {
        if ((int)result.Status >= 400)
            throw new InvalidOperationException("Las dependencias o vigencias actuales no permiten aplicar la asignación aprobada.");
    }

    private async Task<IReadOnlyList<OrganizationalAssignmentPeriod>> PeriodsAsync(long personId, CancellationToken ct) =>
        await _db.PersonOrganizationalAssignments.AsNoTracking().Where(x => x.PersonId == personId).OrderBy(x => x.ValidFrom).ThenBy(x => x.Id)
            .Select(x => new OrganizationalAssignmentPeriod(x.PublicId, x.OrganizationUnitPosition!.PublicId, x.IsPrimary,
                x.ValidFrom, x.ValidTo, x.ClosureReason,
                _db.PersonOrganizationalAssignments.IgnoreQueryFilters().Where(parent => parent.Id == x.ContinuationOfAssignmentId)
                    .Select(parent => (Guid?)parent.PublicId).FirstOrDefault())).ToArrayAsync(ct);
}
