using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class GovernancePolicyModelService(
    SataxisDbContext db, IAccessChangeTaskApplicationService tasks, IAccessGovernancePolicyDefinitionValidator accessDefinitions,
    IAccessPolicyPendingTaskCoordinator pendingTasks, IAuditWriter audit) : IGovernancePolicyModelService
{
    private static readonly JsonSerializerOptions Json = GovernedCatalogCommand.Json;
    private static readonly string[] Operations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate, ExecutionOperationTypes.Delete];
    private readonly AccessCatalogPublicBoundaryService boundary = new(db);

    private async Task<UseCaseResponse> ExecuteAsync(Func<CancellationToken, Task<UseCaseResponse>> action, CancellationToken ct)
    {
        try
        {
            return await SataxisEfTransaction.ExecuteAsync(db, async token =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, token);
                return await action(token);
            }, ct, IsolationLevel.Serializable);
        }
        catch (ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        catch (GovernancePolicyChangeBlockedException error) { return UseCaseResponse.Conflict(error.Message); }
        catch (ResourceVersionConflictException error) { return UseCaseResponse.Conflict(error.Message); }
        catch (DbUpdateConcurrencyException) { return UseCaseResponse.Conflict("La política cambió. Recargue la ficha antes de guardar."); }
        catch (JsonException) { return UseCaseResponse.BadRequest("La solicitud contiene propiedades o valores no admitidos."); }
    }

    private static IReadOnlyList<string> DefinitionOperations(UpdateIntent intent, string status)
    {
        var result = new List<string>();
        if (intent.ChangedProperties.Any(property => !property.Equals("status", StringComparison.OrdinalIgnoreCase)
            && !property.Equals("confirmGlobalScope", StringComparison.OrdinalIgnoreCase)))
            result.Add(ExecutionOperationTypes.UpdateAttributes);
        if (intent.ChangedProperties.Contains("status", StringComparer.OrdinalIgnoreCase))
            result.Add(status == "Active" ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate);
        return result;
    }

    private async Task<(string? Text, bool Required)> CaptureReasonAsync(string entityType, IReadOnlyList<string> operations,
        string? reason, CancellationToken ct)
    {
        var policy = await OperationReasonPolicyResolver.ResolveAsync(db,
            operations.Select(operation => new ModelChangePolicyScope(entityType, operation)).ToArray(), false, ct);
        return (OperationReasonRules.NormalizeAndValidate(reason, policy.EffectiveMode), policy.EffectiveMode == OperationReasonMode.Required);
    }

    public async Task<UseCaseResponse> ReadApprovalStructureLocksAsync(Guid policyId, bool access, CancellationToken ct = default)
        => UseCaseResponse.Ok(await ApprovalContinuityPersistence.ReadStructureLocksAsync(db, policyId, access, ct));

    private static ActionGovernancePolicyDto ActionDto(ActionGovernancePolicy value) => new(value.PublicId, value.Code,
        value.Name, value.EntityType, value.OperationType, value.ExecutionMode, value.RequiredApprovalCount,
        value.Status, value.CreatedAt, value.UpdatedAt)
    {
        RowVersion = value.RowVersion, ApprovalLevels = value.ApprovalLevels.ToList(), Flows = value.Flows.Where(flow => flow.Operations.Count > 0).ToList(), OperationReasonMode = value.OperationReasonMode,
        OperationTypes = value.ReadOperationTypes(),
    };

    private static PutActionGovernancePolicyRequest ActionPut(ActionGovernancePolicy value) => new()
    {
        RowVersion = value.RowVersion, Code = value.Code, Name = value.Name, EntityType = value.EntityType,
        OperationTypes = value.ReadOperationTypes(), ExecutionMode = value.ExecutionMode, OperationReasonMode = value.OperationReasonMode,
        RequiredApprovalCount = value.RequiredApprovalCount, ApprovalLevels = value.ApprovalLevels.ToList(), Flows = value.Flows.ToList(), Status = value.Status
    };

    private async Task<ActionGovernancePolicy> ResolveActionAsync(SaveActionGovernancePolicyRequest input, ActionGovernancePolicy? current, CancellationToken ct)
    {
        Validator.ValidateObject(input, new ValidationContext(input), true);
        var desired = new ActionGovernancePolicy { Id = current?.Id ?? 0, ExecutionMode = current?.ExecutionMode ?? ActionExecutionModes.Governed };
        try
        {
            ActionGovernancePolicyDefinitionRules.Validate(input);
            ActionGovernancePolicyDefinitionRules.Apply(desired, input, true);
            await ActionGovernancePolicyDefinitionRules.ValidatePersistenceAsync(db, desired, ct);
        }
        catch (ArgumentException error) { throw new ValidationException(error.Message); }
        catch (InvalidOperationException error) { throw new ValidationException(error.Message); }
        return desired;
    }

    public Task<UseCaseResponse> CreateActionAsync(SaveActionGovernancePolicyRequest input, CancellationToken ct = default)
        => SubmitActionAsync(null, input, null, ct);
    public Task<UseCaseResponse> UpdateActionAsync(Guid id, PutActionGovernancePolicyRequest input, CancellationToken ct = default)
        => SubmitActionAsync(id, null, _ => input, ct);
    public Task<UseCaseResponse> PatchActionAsync(Guid id, JsonElement payload, CancellationToken ct = default)
        => SubmitActionAsync(id, null, current => PartialUpdateContract<PutActionGovernancePolicyRequest>.Apply(current,
            PartialUpdateContract<PutActionGovernancePolicyRequest>.Read(payload, Json), Json), ct);

    internal Task<UseCaseResponse> SaveLocalActionAsync(Guid? id, SaveActionGovernancePolicyRequest? input,
        PutActionGovernancePolicyRequest? update, Guid key, CancellationToken ct)
        => SubmitActionAsync(id, input, _ => update!, ct, key);

    private async Task<UseCaseResponse> SubmitActionAsync(Guid? id, SaveActionGovernancePolicyRequest? input,
        Func<PutActionGovernancePolicyRequest, PutActionGovernancePolicyRequest>? read, CancellationToken ct, Guid? explicitKey = null)
    {
        var key = explicitKey ?? LocalModelChangeCatalog.SubmissionKey(tasks);
        var result = await SaveActionAsync(id, input, read, ct, key);
        if (result.Value is not ActionGovernancePolicyDto { GovernedTask.ApplicationStatus: ModelChangeRequestStatuses.Accepted } dto)
            return result;
        var task = await GovernedCatalogCommand.ApplyAcceptedAsync(db, tasks, dto.GovernedTask, ApplyLocalPolicyAsync, ct);
        var entity = await db.ActionGovernancePolicies.AsNoTracking().SingleAsync(x => x.PublicId == dto.Id, ct);
        return UseCaseResponse.Ok(ActionDto(entity) with { GovernedTask = task, CreationPending = dto.CreationPending && task.ApplicationStatus != ModelChangeRequestStatuses.Applied });
    }

    private Task<UseCaseResponse> SaveActionAsync(Guid? id, SaveActionGovernancePolicyRequest? input,
        Func<PutActionGovernancePolicyRequest, PutActionGovernancePolicyRequest>? read, CancellationToken ct, Guid? key = null)
        => ExecuteAsync(async token =>
        {
            var entity = id.HasValue ? await db.ActionGovernancePolicies.SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, token) : null;
            if (id.HasValue && entity is null) return UseCaseResponse.NotFound();
            if (entity is not null)
            {
                await ConsoleUpdateExecution.RequireCurrentVersionAsync(db.Entry(entity), token);
                if (await GovernedCatalogCommand.PendingAsync(db, nameof(ActionGovernancePolicy), entity.Id, token))
                    return UseCaseResponse.Conflict("La política tiene otro cambio pendiente.");
            }
            var creation = entity is null || await GovernancePolicyCreationState.IsPendingAsync(db, nameof(ActionGovernancePolicy), entity.Id, token);
            var current = entity is null ? null : ActionPut(entity);
            if (creation && current is not null) current.Status = "Inactive";
            var before = creation ? null : current;
            var request = entity is null ? null : read!(current!);
            if (request is not null) ConsoleUpdateExecution.Validate(request, entity!.RowVersion);
            var desired = await ResolveActionAsync(input ?? request!.ToSave(), entity, token);
            var after = ActionPut(desired);
            var intent = creation ? null : ActionGovernancePolicyDefinitionRules.DescribeUpdate(before!, after, request!, Json);
            IReadOnlyList<string> operations = creation ? [ExecutionOperationTypes.Create] : DefinitionOperations(intent!, after.Status);
            if (operations.Count == 0) return UseCaseResponse.Ok(ActionDto(entity!));
            if (!creation)
                await ApprovalContinuityPersistence.RequirePolicyStructureAsync(db, entity!.PublicId, false,
                    desired.Status == GovernancePolicyStatuses.Active, entity.Flows, desired.Flows, token);
            var reason = await CaptureReasonAsync(nameof(ActionGovernancePolicy), operations, input?.OperationReason ?? request?.OperationReason, token);
            if (key.HasValue || creation && entity is not null || await GovernedCatalogCommand.NeedsGovernanceAsync(db, nameof(ActionGovernancePolicy), operations, token))
            {
                if (entity is null)
                {
                    entity = desired; entity.Status = "Inactive";
                    db.ActionGovernancePolicies.Add(entity); await db.SaveChangesAsync(token);
                }
                var task = await GovernedCatalogCommand.PrepareAsync(db, tasks, audit, entity,
                    before is null ? null : ActionGovernancePolicyDefinition.From(before), ActionGovernancePolicyDefinition.From(after),
                    intent, operations, "{}", "Guardar política de cambio", reason.Text, token, key);
                return UseCaseResponse.Ok(ActionDto(entity) with { GovernedTask = task, CreationPending = creation });
            }
            var newRow = entity is null;
            entity ??= desired;
            ActionGovernancePolicyDefinitionRules.Apply(entity, after.ToSave(), creation, newRow ? null : db);
            if (newRow) db.ActionGovernancePolicies.Add(entity);
            await db.SaveChangesAsync(token);
            await audit.WriteCapturedChangeAsync(creation ? "Create" : operations[0], nameof(ActionGovernancePolicy), entity.PublicId,
                before is null ? null : ActionGovernancePolicyDefinition.From(before),
                ActionGovernancePolicyDefinition.From(after), context: new { UpdateIntent = intent,
                    BaseRowVersion = request is null ? null : Convert.ToBase64String(request.RowVersion) },
                justification: reason.Text ?? "", required: reason.Required, cancellationToken: token);
            await CatalogModelNotice.PublishAppliedAsync(db, entity, operations, token, beforeValues: before, afterValues: after);
            return UseCaseResponse.Ok(ActionDto(entity));
        }, ct);
}
