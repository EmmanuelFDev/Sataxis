using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed class BusinessProcessModelService(SataxisDbContext db, ICrudService<BusinessProcess> crud,
    IRelationshipPublicBoundaryService boundary, IAccessChangeTaskApplicationService tasks, IAuditWriter audit,
    IResourcePermissionEvaluator? permissions = null)
    : IBusinessProcessModelService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] PendingStatuses = [ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed];
    private static readonly string[] SaveOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate];

    public Task<UseCaseResponse> CreateAsync(SaveBusinessProcessRequest request, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(tasks) is Guid key
            ? CreateLocalAsync(request, key, cancellationToken)
            : CreateCoreAsync(request, null, cancellationToken);

    internal async Task<UseCaseResponse> CreateLocalAsync(SaveBusinessProcessRequest request, Guid key, CancellationToken ct)
        => await CompleteLocalAsync(await CreateCoreAsync(request, key, ct), ct);

    private Task<UseCaseResponse> CreateCoreAsync(SaveBusinessProcessRequest request, Guid? submissionKey, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(permissions, nameof(BusinessProcess),
                [ExecutionOperationTypes.Create], ct);
            var definition = Normalize(request);
            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(db,
                [new(nameof(BusinessProcess), ExecutionOperationTypes.Create)], false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, reasonRequirements.EffectiveMode);
            if (definition.CompanyId.HasValue && !await db.Companies.AnyAsync(x => x.PublicId == definition.CompanyId.Value, ct))
                return UseCaseResponse.NotFound("No se encontró la Empresa indicada.");
            var proposed = await ResolveAndValidateAsync(definition, 0, ct);
            var policy = await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(BusinessProcess), ExecutionOperationTypes.Create, ct);
            // El alta pendiente reserva una definición inactiva; no permite nuevas asociaciones.
            var immediate = submissionKey is null && policy.ExecutionMode == ActionExecutionModes.Immediate;
            proposed.Status = immediate ? definition.Status : "Inactive";
            proposed.CreationPending = !immediate;
            var created = await crud.CreateAsync(proposed, ct,
                OperationAuditReason.Captured(reason, reasonRequirements.EffectiveMode == OperationReasonMode.Required));
            if (immediate)
            {
                await audit.WriteCapturedOperationReasonAsync("CreateBusinessProcess", nameof(BusinessProcess), created.PublicId,
                    null, definition, reason ?? string.Empty, reasonRequirements.EffectiveMode == OperationReasonMode.Required, ct);
                await CatalogModelNotice.PublishAppliedAsync(db, created, [ExecutionOperationTypes.Create], ct);
                return UseCaseResponse.Created(await boundary.ToResponseAsync(created, ct));
            }
            var prepared = await PrepareAsync(created, null, definition, [ExecutionOperationTypes.Create], null, reason,
                submissionKey, requiredPermissions, ct);
            return UseCaseResponse.Created(prepared.Value);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task<UseCaseResponse> SaveAsync(Guid id, PutBusinessProcessRequest request, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(tasks) is Guid key
            ? SaveLocalAsync(id, request, key, cancellationToken)
            : SaveCoreAsync(id, request, null, cancellationToken);

    internal async Task<UseCaseResponse> SaveLocalAsync(Guid id, PutBusinessProcessRequest request, Guid key, CancellationToken ct)
        => await CompleteLocalAsync(await SaveCoreAsync(id, request, key, ct), ct);

    private async Task<UseCaseResponse> CompleteLocalAsync(UseCaseResponse result, CancellationToken ct)
    {
        if (result.Value is not BusinessProcessResponse { GovernedTask: { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task })
            return result;
        var service = (AccessChangeTaskApplicationService)tasks;
        var proposal = await db.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.PublicId == task.Id, ct);
        var applied = await service.ApplyAtSaveAsync(proposal, ApplyLocalDefinitionAsync, ct);
        var current = await db.BusinessProcesses.AsNoTracking().SingleAsync(x => x.Id == applied.EntityId, ct);
        var response = (await boundary.ToResponseAsync(current, ct)) with { GovernedTask = await service.LocalDetailAsync(applied, ct) };
        return result.Status == UseCaseHttpStatus.Created ? UseCaseResponse.Created(response) : UseCaseResponse.Ok(response);
    }

    private Task<UseCaseResponse> SaveCoreAsync(Guid id, PutBusinessProcessRequest request, Guid? submissionKey, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var current = await db.BusinessProcesses.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id, ct);
            if (current is null) return UseCaseResponse.NotFound("No se encontró el Proceso de Negocio.");
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), current.RowVersion);
            await RequireNoPendingAsync(current.Id, ct);
            Validator.ValidateObject(request, new(request), true);
            var after = Normalize(request.ToSaveRequest());
            var before = await DefinitionAsync(current, ct);
            var intent = PartialUpdateContract<PutBusinessProcessRequest>.Describe(ToPut(before, current.RowVersion),
                ToPut(after, current.RowVersion), JsonOptions, request.RequestedProperties);
            // Una creación rechazada/cancelada sigue siendo un borrador; activar no debe eludir Create.
            var draft = current.CreationPending;
            IReadOnlyList<string> operations = draft ? [ExecutionOperationTypes.Create] : ModelChangeOperations.ForUpdate(intent, after.Status);
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(permissions, nameof(BusinessProcess), operations, ct);
            if (after.CompanyId.HasValue && !await db.Companies.AnyAsync(x => x.PublicId == after.CompanyId.Value, ct))
                return UseCaseResponse.NotFound("No se encontró la Empresa indicada.");
            var proposed = await ResolveAndValidateAsync(after, current.Id, ct);
            if (operations.Count == 0) return UseCaseResponse.Ok(await boundary.ToResponseAsync(current, ct));
            await ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(BusinessProcess), current.Id, ct, intent);
            var reasonRequirements = await OperationReasonPolicyResolver.ResolveAsync(db,
                operations.Select(operation => new ModelChangePolicyScope(nameof(BusinessProcess), operation)).ToArray(), false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, reasonRequirements.EffectiveMode);
            var policies = new List<ResolvedActionGovernancePolicy>();
            foreach (var operation in operations)
                policies.Add(await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(BusinessProcess), operation, ct));
            if (submissionKey is null && policies.All(policy => policy.ExecutionMode == ActionExecutionModes.Immediate))
            {
                proposed.RowVersion = current.RowVersion;
                var updated = await crud.UpdateByInternalIdAsync(current.Id, proposed, ct, intent,
                    OperationAuditReason.Captured(reason, reasonRequirements.EffectiveMode == OperationReasonMode.Required))
                    ?? throw new InvalidOperationException("El Proceso de Negocio ya no está disponible.");
                await audit.WriteCapturedOperationReasonAsync("UpdateBusinessProcess", nameof(BusinessProcess), current.PublicId,
                    before, after, reason ?? string.Empty, reasonRequirements.EffectiveMode == OperationReasonMode.Required, ct);
                await CatalogModelNotice.PublishAppliedAsync(db, updated, operations, ct, beforeValues: before, afterValues: after);
                return UseCaseResponse.Ok(await boundary.ToResponseAsync(updated, ct));
            }
            return await PrepareAsync(current, draft ? null : before, after, operations, draft ? null : intent, reason,
                submissionKey, requiredPermissions, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(db, taskId, nameof(BusinessProcess), task.EntityId ?? 0,
                ExecutionQueueTypes.FormalOrganizationLifecycle, snapshot.AfterJson, SaveOperations, ct);
            if (checkpoint.Applied) return;
            await ApplyDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), task.PayloadJson, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplyDefinitionAsync(ModelDefinitionApplication.FromRequest(request), request.PayloadJson, null, ct);

    private async Task<string> ApplyDefinitionAsync(ModelDefinitionApplication change, string command,
        GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        if (change.Request is not null && (change.Request.EntityType != nameof(BusinessProcess)
            || payload.RootElement.GetProperty("jobType").GetString() != ExecutionQueueTypes.FormalOrganizationLifecycle
            || payload.RootElement.GetProperty("operationVariant").ValueKind != JsonValueKind.Null
            || !SaveOperations.Contains(change.OperationType)))
            throw new InvalidOperationException("La propuesta no corresponde a una definición de organización formal.");
        var current = await db.BusinessProcesses.AsNoTracking().SingleAsync(x => x.Id == change.EntityId, ct);
        var effectiveBefore = await DefinitionAsync(current, ct);
        var delta = change.Request is not null && ModelFieldDelta.Enabled(payload.RootElement);
        if (!delta) change.RequireVersion(current.RowVersion);
        var after = GovernedModelDefinitionJson.Read<BusinessProcessDefinition>(change.AfterJson, "El cambio no conserva la definición aprobada del Proceso de Negocio.", JsonOptions);
        var (version, intent) = GovernedModelUpdateIntent.Require<PutBusinessProcessRequest>(
            change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement);
        if (change.OperationType == ExecutionOperationTypes.Create)
        {
            if (current.Status != "Inactive" || !current.CreationPending)
                throw new InvalidOperationException("El alta ya no conserva su borrador inactivo.");
            change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Create]);
        }
        else
        {
            if (delta)
            {
                change.RequireBaseVersion(version);
                after = ModelFieldDelta.MergeProfile(change.BeforeJson, after, effectiveBefore, intent!, JsonOptions, nameof(BusinessProcess));
            }
            else
            {
                UpdateVersion.RequireMatch(version, current.RowVersion);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(effectiveBefore, JsonOptions), change.BeforeJson);
            }
            change.RequireOperations(payload.RootElement, ModelChangeOperations.ForUpdate(intent, after.Status));
        }
        var proposed = await ResolveAndValidateAsync(after, current.Id, ct);
        var dependency = payload.RootElement.GetProperty("modelDefinitionJson").GetString();
        var company = JsonSerializer.Deserialize<CompanyDependency>(dependency ?? "null", JsonOptions);
        if (after.CompanyId.HasValue)
        {
            var target = await db.Companies.AsNoTracking().SingleAsync(x => x.PublicId == after.CompanyId.Value, ct);
            if (company is null || company.Id != target.PublicId)
                throw new InvalidOperationException("La propuesta no conserva la Empresa de destino.");
            if (!company.IdentityOnly) UpdateVersion.RequireMatch(company.RowVersion, target.RowVersion);
            else if (target.CreationPending || target.IsDeleted)
                throw new InvalidOperationException("La Empresa de destino ya no está vigente.");
        }
        else if (company is not null) throw new InvalidOperationException("La Empresa no coincide con el alcance aprobado.");
        proposed.RowVersion = current.RowVersion;
        _ = await crud.UpdateByInternalIdAsync(current.Id, proposed, ct, intent,
            OperationAuditReason.Reused(change.OperationReason))
            ?? throw new InvalidOperationException("El Proceso de Negocio ya no está disponible.");
        if (checkpoint is not null) await checkpoint.CompleteAsync(db, [], ct);
        var applied = await db.BusinessProcesses.SingleAsync(process => process.Id == current.Id, ct);
        await CatalogModelNotice.PublishAppliedAsync(db, applied,
            change.OperationType == ExecutionOperationTypes.Create ? [ExecutionOperationTypes.Create]
                : ModelChangeOperations.ForUpdate(intent, after.Status), ct, change.JobId,
            beforeValues: change.Request is null ? null : effectiveBefore, request: change.Request);
        return change.Request is null ? change.AfterJson : JsonSerializer.Serialize(await DefinitionAsync(applied, ct), JsonOptions);
    }

    private async Task<UseCaseResponse> PrepareAsync(BusinessProcess current, BusinessProcessDefinition? before,
        BusinessProcessDefinition after, IReadOnlyList<string> operations, UpdateIntent? intent, string? reason, Guid? submissionKey,
        IReadOnlyList<string>? requiredPermissions, CancellationToken ct)
    {
        var identityOnly = submissionKey.HasValue && before is not null && before.CompanyId == after.CompanyId
            && intent is { ChangedProperties.Count: > 0 } && intent.ChangedProperties.All(x => x is "name" or "description");
        var company = after.CompanyId.HasValue
            ? await db.Companies.AsNoTracking().Where(x => x.PublicId == after.CompanyId.Value)
                .Select(x => new CompanyDependency(x.PublicId, Convert.ToBase64String(x.RowVersion), identityOnly)).SingleAsync(ct) : null;
        var command = new PrepareEntityAccessChangeTaskRequest(nameof(BusinessProcess), current.Id,
            ExecutionQueueTypes.FormalOrganizationLifecycle, operations[0], "Guardar Proceso de Negocio",
            reason,
            before is null ? "{}" : JsonSerializer.Serialize(before, JsonOptions), JsonSerializer.Serialize(after, JsonOptions), [],
            ModelDefinitionJson: JsonSerializer.Serialize(company, JsonOptions), UpdateIntent: intent,
            BaseRowVersion: before is null ? null : Convert.ToBase64String(current.RowVersion), OperationTypes: operations,
            RequiredResourcePermissionKeys: requiredPermissions);
        AccessChangeTaskDto task;
        if (submissionKey is Guid key)
        {
            var service = (AccessChangeTaskApplicationService)tasks;
            var proposal = await service.RegisterLocalAsync(current, command, key, ct);
            task = await service.LocalDetailAsync(proposal, ct);
        }
        else
        {
            var prepared = await tasks.PrepareEntityAsync(command, ct);
            task = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar la solicitud del Proceso de Negocio.");
            var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<BusinessProcess>(db, taskId, current.Id, ct);
        }
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
            operations.Select(operation => new ModelChangePolicyScope(nameof(BusinessProcess), operation)).ToArray(), false, ct);
        await audit.WriteCapturedChangeAsync("RequestBusinessProcessChange", nameof(BusinessProcess), current.PublicId,
            before, after, context: new { TaskId = task.Id }, reason ?? string.Empty,
            requirements.EffectiveMode == OperationReasonMode.Required, ct,
            message: "Se registró la propuesta completa del Proceso de Negocio, pendiente de aplicación.");
        return UseCaseResponse.Ok((await boundary.ToResponseAsync(current, ct)) with { GovernedTask = task });
    }

    private async Task<BusinessProcess> ResolveAndValidateAsync(BusinessProcessDefinition definition, long id, CancellationToken ct)
    {
        var normalized = Normalize(definition);
        var resolved = await boundary.ResolveAsync(new SaveBusinessProcessRequest(normalized.CompanyId, normalized.Code, normalized.Name, normalized.Description, normalized.Status), ct);
        var entity = resolved.Value ?? throw new ValidationException("No se encontró la Empresa indicada.");
        if (await db.BusinessProcesses.AnyAsync(x => x.Id != id && x.CompanyId == entity.CompanyId && x.Code == entity.Code, ct))
            throw new InvalidOperationException("Ya existe un Proceso de Negocio con ese código en el mismo ámbito de Empresa.");
        return entity;
    }

    private async Task RequireNoPendingAsync(long id, CancellationToken ct)
    {
        if (await ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                && x.EntityType == nameof(BusinessProcess) && x.EntityId == id && PendingStatuses.Contains(x.Status), ct))
            throw new InvalidOperationException("El Proceso de Negocio tiene un cambio pendiente; espere su resolución.");
    }

    private async Task<BusinessProcessDefinition> DefinitionAsync(BusinessProcess entity, CancellationToken ct) => new(
        entity.CompanyId.HasValue ? await db.Companies.IgnoreQueryFilters().Where(x => x.Id == entity.CompanyId.Value).Select(x => x.PublicId).SingleAsync(ct) : null,
        entity.Code, entity.Name, entity.Description, entity.Status);

    private static BusinessProcessDefinition Normalize(SaveBusinessProcessRequest input) => Normalize(new BusinessProcessDefinition(input.CompanyId, input.Code, input.Name, input.Description, input.Status));

    private static BusinessProcessDefinition Normalize(BusinessProcessDefinition input)
    {
        var value = new BusinessProcessDefinition(input.CompanyId, input.Code?.Trim() ?? "", input.Name?.Trim() ?? "",
            input.Description?.Trim() ?? "", input.Status?.Trim() ?? "");
        if (value.Code.Length is 0 or > 64 || value.Name.Length is 0 or > 160 || value.Description.Length > 1000)
            throw new ValidationException("El código, nombre o descripción del Proceso de Negocio no son válidos.");
        if (!value.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) && !value.Status.Equals("Inactive", StringComparison.OrdinalIgnoreCase))
            throw new ValidationException("El estado del Proceso de Negocio debe ser Active o Inactive.");
        return value with { Status = value.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) ? "Active" : "Inactive" };
    }

    private static PutBusinessProcessRequest ToPut(BusinessProcessDefinition value, byte[] version) => new()
    {
        CompanyId = value.CompanyId, Code = value.Code, Name = value.Name, Description = value.Description,
        Status = value.Status, RowVersion = version
    };

    private sealed record CompanyDependency(Guid Id, string RowVersion, bool IdentityOnly = false);
}
