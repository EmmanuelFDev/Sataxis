using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class GovernancePolicyModelService
{
    public Task<UseCaseResponse> DeleteAsync(string entityType, Guid id, string? operationReason, CancellationToken ct = default)
        => entityType == nameof(ActionGovernancePolicy) && LocalModelChangeCatalog.SubmissionKey(tasks) is Guid key
            ? DeleteLocalActionAsync(id, operationReason, key, ct)
            : DeletePolicyAsync(entityType, id, operationReason, null, ct);

    internal async Task<UseCaseResponse> DeleteLocalActionAsync(Guid id, string? reason, Guid key, CancellationToken ct)
        => await ((AccessChangeTaskApplicationService)tasks).FinishLocalDeletionAsync(
            await DeletePolicyAsync(nameof(ActionGovernancePolicy), id, reason, key, ct), ct);

    private async Task<UseCaseResponse> DeletePolicyAsync(string entityType, Guid id, string? operationReason, Guid? key, CancellationToken ct)
    {
        var dispatch = new List<Guid>();
        var result = await ExecuteAsync(async token =>
        {
            dispatch.Clear();
            if (entityType == nameof(ActionGovernancePolicy))
            {
                var entity = await db.ActionGovernancePolicies.SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, token);
                if (entity is null) return UseCaseResponse.NotFound();
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(db.Entry(entity), token);
                if (await GovernedCatalogCommand.PendingAsync(db, entityType, entity.Id, token))
                    return UseCaseResponse.Conflict("La política tiene otro cambio pendiente.");
                var before = ActionGovernancePolicyDefinition.From(ActionPut(entity));
                var reason = await CaptureReasonAsync(entityType, [ExecutionOperationTypes.Delete], operationReason, token);
                if (key.HasValue || await GovernedCatalogCommand.NeedsGovernanceAsync(db, entityType, [ExecutionOperationTypes.Delete], token))
                {
                    var task = await GovernedCatalogCommand.PrepareAsync(db, tasks, audit, entity, before, before with { IsDeleted = true }, null,
                        [ExecutionOperationTypes.Delete], "{}", "Eliminar política de cambio", reason.Text, token, key);
                    return UseCaseResponse.Ok(task);
                }
                db.ActionGovernancePolicies.Remove(entity); await db.SaveChangesAsync(token);
                await audit.WriteCapturedOperationReasonAsync("Delete", entityType, id, oldValues: before,
                    justification: reason.Text ?? "", required: reason.Required, cancellationToken: token);
                await CatalogModelNotice.PublishAppliedAsync(db, entity, [ExecutionOperationTypes.Delete], token);
            }
            else if (entityType == nameof(AccessGovernancePolicy))
            {
                var entity = await db.AccessGovernancePolicies.SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, token);
                if (entity is null) return UseCaseResponse.NotFound();
                await ModelChangeAdmissionGuard.RequireWriteAsync(db, entityType, entity.Id, token);
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(db.Entry(entity), token);
                if (await GovernedCatalogCommand.PendingAsync(db, entityType, entity.Id, token))
                    return UseCaseResponse.Conflict("La política tiene otro cambio pendiente.");
                await pendingTasks.RequireNoReservedTasksAsync(id, token);
                var before = AccessGovernancePolicyDefinition.From(PutAccessGovernancePolicyRequest.From(await boundary.ToResponseAsync(entity, token)));
                var reason = await CaptureReasonAsync(entityType, [ExecutionOperationTypes.Delete], operationReason, token);
                if (LocalModelChangeCatalog.SubmissionKey(tasks).HasValue
                    || await GovernedCatalogCommand.NeedsGovernanceAsync(db, entityType, [ExecutionOperationTypes.Delete], token))
                {
                    var task = await GovernedCatalogCommand.PrepareAsync(db, tasks, audit, entity, before, before with { IsDeleted = true }, null,
                        [ExecutionOperationTypes.Delete], "{}", "Eliminar política de acceso", reason.Text, token);
                    return UseCaseResponse.Ok(task);
                }
                db.AccessGovernancePolicies.Remove(entity); await db.SaveChangesAsync(token);
                dispatch.AddRange(await pendingTasks.RefreshAsync(id, false, token));
                await audit.WriteCapturedOperationReasonAsync("Delete", entityType, id, oldValues: before,
                    justification: reason.Text ?? "", required: reason.Required, cancellationToken: token);
                await FormalCatalogNotice.CaptureAsync(db, entity, [ExecutionOperationTypes.Delete], [], token,
                    contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(db, null, await CatalogResponsibilityNotice.ReadAsync(db, entity, token), token));
            }
            else throw new ValidationException("El tipo de política no admite esta operación.");
            return UseCaseResponse.NoContent();
        }, ct);
        if ((int)result.Status < 400) await pendingTasks.DispatchAsync(dispatch, ct);
        return result;
    }

    public async Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken ct = default)
    {
        var dispatch = new List<Guid>();
        await SataxisEfTransaction.ExecuteAsync(db, async token =>
        {
            dispatch.Clear();
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, token);
            var entityType = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                .Where(x => x.Id == taskId && !x.IsDeleted).Select(x => x.EntityType).SingleAsync(token);
            if (entityType is not (nameof(ActionGovernancePolicy) or nameof(AccessGovernancePolicy)))
                throw new InvalidOperationException("La tarea no corresponde a una política CM o PA.");
            var (task, snapshot, checkpoint) = await GovernedCatalogCommand.ReadAsync(db, taskId, entityType, Operations, token);
            if (checkpoint.Applied) return;
            await ApplyPolicyAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint),
                entityType, task.PayloadJson, checkpoint, dispatch, token);
        }, ct, IsolationLevel.Serializable);
        await pendingTasks.DispatchAsync(dispatch, ct);
    }

    internal Task<string> ApplyLocalPolicyAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplyPolicyAsync(ModelDefinitionApplication.FromRequest(request), request.EntityType,
            request.PayloadJson, null, [], ct);

    private async Task<string> ApplyPolicyAsync(ModelDefinitionApplication change, string entityType, string command,
        GovernedCommandApplicationCheckpoint? checkpoint, List<Guid> dispatch, CancellationToken token)
    {
        using var payload = JsonDocument.Parse(command);
        if (entityType is not (nameof(ActionGovernancePolicy) or nameof(AccessGovernancePolicy))
            || change.Request is not null && (payload.RootElement.GetProperty("operationVariant").GetString() != "CatalogDefinition"
                || entityType == nameof(AccessGovernancePolicy) && change.OperationType is not ("Create" or "UpdateAttributes")))
            throw new InvalidOperationException("La solicitud no corresponde a una definición local de política.");
        IReadOnlyList<string> noticeOperations = [change.OperationType];
        AccessGovernancePolicy? accessNotice = null;
        CatalogResponsibilityNotice.Snapshot? accessNoticeBefore = null;
        if (entityType == nameof(ActionGovernancePolicy))
        {
            var entity = await db.ActionGovernancePolicies.SingleAsync(x => x.Id == change.EntityId && !x.IsDeleted, token);
            await ConsoleUpdateExecution.RequireCurrentVersionAsync(db.Entry(entity), token);
            change.RequireVersion(entity.RowVersion);
            if (change.OperationType == ExecutionOperationTypes.Delete)
            {
                change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Delete]);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(ActionGovernancePolicyDefinition.From(ActionPut(entity)), Json), change.BeforeJson);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(ActionGovernancePolicyDefinition.From(ActionPut(entity)) with { IsDeleted = true }, Json), change.AfterJson);
                db.ActionGovernancePolicies.Remove(entity);
            }
            else
            {
                // El alias singular pertenece al transporte; la definición conserva OperationTypes.
                var metadata = GovernedModelUpdateIntent.Require<PutActionGovernancePolicyRequest>(change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement, "operationType");
                var definition = GovernedModelDefinitionJson.Read<ActionGovernancePolicyDefinition>(change.AfterJson, "La propuesta no conserva la política aprobada.", Json);
                if (definition.IsDeleted) throw new InvalidOperationException("La definición de la política no puede eliminarla implícitamente.");
                var after = definition.ToRequest(Convert.FromBase64String(change.Version));
                Validator.ValidateObject(after, new ValidationContext(after), true);
                await RequireActionBeforeAsync(entity, change, metadata.Version, token);
                noticeOperations = change.OperationType == ExecutionOperationTypes.Create
                    ? [ExecutionOperationTypes.Create] : DefinitionOperations(metadata.Intent!, after.Status);
                change.RequireOperations(payload.RootElement, noticeOperations);
                var desired = await ResolveActionAsync(after.ToSave(), entity, token);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(ActionGovernancePolicyDefinition.From(ActionPut(desired)), Json), change.AfterJson);
                ActionGovernancePolicyDefinitionRules.Apply(entity, after.ToSave(), true, db);
            }
            await db.SaveChangesAsync(token);
            await WriteApplicationAuditAsync(change, entityType, entity.PublicId, token);
        }
        else
        {
            var entity = await db.AccessGovernancePolicies.SingleAsync(x => x.Id == change.EntityId && !x.IsDeleted, token);
            await ConsoleUpdateExecution.RequireCurrentVersionAsync(db.Entry(entity), token);
            accessNotice = entity;
            accessNoticeBefore = change.OperationType == ExecutionOperationTypes.Create ? null : await CatalogResponsibilityNotice.ReadAsync(db, entity, token);
            change.RequireVersion(entity.RowVersion);
            var beforeStatus = entity.Status;
            var configurationChanged = false;
            if (change.OperationType == ExecutionOperationTypes.Delete)
            {
                change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Delete]);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(AccessGovernancePolicyDefinition.From(
                    PutAccessGovernancePolicyRequest.From(await boundary.ToResponseAsync(entity, token))), Json), change.BeforeJson);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(AccessGovernancePolicyDefinition.From(
                    PutAccessGovernancePolicyRequest.From(await boundary.ToResponseAsync(entity, token))) with { IsDeleted = true }, Json), change.AfterJson);
                await pendingTasks.RequireNoReservedTasksAsync(entity.PublicId, token);
                db.AccessGovernancePolicies.Remove(entity);
            }
            else
            {
                string[] requestOnly = change.OperationType == ExecutionOperationTypes.UpdateAttributes
                    ? new[] { "confirmGlobalScope", "status" } : ["confirmGlobalScope"];
                var metadata = GovernedModelUpdateIntent.Require<PutAccessGovernancePolicyRequest>(change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement, requestOnly);
                var dependencyJson = payload.RootElement.GetProperty("modelDefinitionJson").GetString()!;
                var dependencies = JsonSerializer.Deserialize<AccessPolicyDependencies>(dependencyJson, Json)
                    ?? throw new InvalidOperationException("La propuesta no conserva la confirmación y el ámbito aprobados.");
                var definition = GovernedModelDefinitionJson.Read<AccessGovernancePolicyDefinition>(change.AfterJson, "La propuesta no conserva la política aprobada.", Json);
                if (definition.IsDeleted) throw new InvalidOperationException("La definición de la política no puede eliminarla implícitamente.");
                var after = definition.ToRequest(Convert.FromBase64String(change.Version), dependencies.ConfirmGlobalScope);
                Validator.ValidateObject(after, new ValidationContext(after), true);
                if (change.OperationType == ExecutionOperationTypes.Create)
                {
                    if (after.Status != "Inactive")
                        throw new InvalidOperationException("El alta de la política de acceso debe aplicarse inactiva.");
                    if (entity.Status != "Inactive" || !await GovernancePolicyCreationState.IsPendingAsync(db, entityType, entity.Id, token))
                        throw new InvalidOperationException("La política ya no conserva su reserva de alta sin efecto.");
                    change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Create]);
                }
                else
                {
                    change.RequireBaseVersion(metadata.Version);
                    GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(AccessGovernancePolicyDefinition.From(
                        PutAccessGovernancePolicyRequest.From(await boundary.ToResponseAsync(entity, token))), Json), change.BeforeJson);
                    change.RequireOperations(payload.RootElement, AccessOperations(metadata.Intent!, after.Status));
                    noticeOperations = AccessOperations(metadata.Intent!, after.Status);
                    configurationChanged = AccessOperations(metadata.Intent!, after.Status).Contains(ExecutionOperationTypes.UpdateAttributes);
                    var onlyApprovals = configurationChanged && ApprovalPolicyFlowValidation.OnlyApprovalChanges(metadata.Intent!.ChangedProperties);
                    if (configurationChanged && !onlyApprovals && after.Status != "Inactive")
                        throw new InvalidOperationException("La edición de la definición de acceso debe dejar la política inactiva.");
                    if (configurationChanged && !onlyApprovals && entity.Status == "Active") await pendingTasks.RequireNoReservedTasksAsync(entity.PublicId, token);
                }
                var desired = await ResolveAccessAsync(after.ToSave(), entity.Id, token);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(AccessGovernancePolicyDefinition.From(
                    PutAccessGovernancePolicyRequest.From(await boundary.ToResponseAsync(desired, token))), Json), change.AfterJson);
                GovernedModelUpdateIntent.RequireSameJson(await AccessDependenciesAsync(desired, dependencies.ConfirmGlobalScope, token, dependencies.ReferenceProfile, dependencies), dependencyJson);
                if (desired.Status == "Active" && (!configurationChanged || !ApprovalPolicyFlowValidation.OnlyApprovalChanges(metadata.Intent!.ChangedProperties)))
                    await ValidateAccessActivationAsync(desired, dependencies.ConfirmGlobalScope, token);
                ApplyAccess(entity, desired);
            }
            await db.SaveChangesAsync(token);
            // Una definición aplicada por Worker queda inactiva sin una segunda
            // solicitud inmediata del editor: renovar aquí su gobierno pendiente.
            if (change.OperationType == ExecutionOperationTypes.Delete || beforeStatus != entity.Status && change.OperationType != ExecutionOperationTypes.Create)
            {
                if (change.Request is not null) throw new InvalidOperationException("La operación necesita reevaluar tareas de acceso.");
                dispatch.AddRange(await pendingTasks.RefreshAsync(entity.PublicId, entity.Status == "Active" && change.OperationType != ExecutionOperationTypes.Delete, token));
            }
            await WriteApplicationAuditAsync(change, entityType, entity.PublicId, token);
        }
        if (checkpoint is not null) await checkpoint.CompleteAsync(db, [], token);
        if (entityType == nameof(ActionGovernancePolicy))
        {
            var applied = await db.ActionGovernancePolicies.IgnoreQueryFilters().SingleAsync(policy => policy.Id == change.EntityId, token);
            await CatalogModelNotice.PublishAppliedAsync(db, applied, noticeOperations, token, change.JobId, request: change.Request);
        }
        else if (accessNotice is not null)
            await FormalCatalogNotice.CaptureAsync(db, accessNotice, noticeOperations, [], token, change.JobId,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(db, accessNoticeBefore, await CatalogResponsibilityNotice.ReadAsync(db, accessNotice, token), token), beforeValues: accessNoticeBefore?.PublicValues, request: change.Request);
        return change.AfterJson;
    }

    private async Task RequireActionBeforeAsync(ActionGovernancePolicy entity, ModelDefinitionApplication change,
        string? version, CancellationToken ct)
    {
        if (change.OperationType == ExecutionOperationTypes.Create)
        {
            if (entity.Status != "Inactive" || !await GovernancePolicyCreationState.IsPendingAsync(db, nameof(ActionGovernancePolicy), entity.Id, ct))
                throw new InvalidOperationException("La política ya no conserva su reserva de alta sin efecto.");
        }
        else
        {
            change.RequireBaseVersion(version);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(ActionGovernancePolicyDefinition.From(ActionPut(entity)), Json), change.BeforeJson);
        }
    }

    private Task WriteApplicationAuditAsync(ModelDefinitionApplication change, string entityType, Guid id, CancellationToken ct)
        => audit.WriteOperationReasonAsync(change.OperationType, entityType, id, change.BeforeJson,
            change.AfterJson, change.OperationReason.Reason, change.OperationReason.Context, cancellationToken: ct);
}
