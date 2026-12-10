using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class CostCenterApplicationService
{
    private static readonly JsonSerializerOptions ModelJson = new(JsonSerializerDefaults.Web);
    private static readonly string[] ModelOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate];
    private static readonly string[] ModelPendingStatuses = [ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed];

    public Task<UseCaseResponse> CreateAsync(SaveCostCenterRequest request, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? CreateLocalAsync(request, key, cancellationToken)
            : CreateCoreAsync(request, null, cancellationToken);

    internal async Task<UseCaseResponse> CreateLocalAsync(SaveCostCenterRequest request, Guid key, CancellationToken ct)
        => await CompleteLocalAsync(await CreateCoreAsync(request, key, ct), ct);

    private Task<UseCaseResponse> CreateCoreAsync(SaveCostCenterRequest request, Guid? submissionKey, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var definition = NormalizeModel(request);
            var requiredPermissions = await RequirePermissionsAsync([ExecutionOperationTypes.Create], definition.PersonIds.Length > 0, ct);
            var validation = await ValidateModelAsync(definition, null, ct);
            if (validation is not null) return validation;
            var policy = await ActionGovernancePolicyResolver.ResolveAsync(_db, nameof(CostCenter), ExecutionOperationTypes.Create, ct);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                [new(nameof(CostCenter), ExecutionOperationTypes.Create)], false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode);
            var auditReason = OperationAuditReason.Captured(reason, requirements.EffectiveMode == OperationReasonMode.Required);
            if (submissionKey is null && policy.ExecutionMode == ActionExecutionModes.Immediate)
            {
                await ModelChangeAdmissionGuard.RequireDefinitionAsync(_db, nameof(CostCenter), 0,
                    (CostCenterDefinition?)null, definition, ct);
                var immediate = await CreateImmediateAsync(ToSave(definition) with { OperationReason = reason }, auditReason, ct);
                if (immediate.Value is CostCenterResponse createdImmediate && (int)immediate.Status < 400)
                {
                    await _audit.WriteCapturedChangeAsync("CreateCostCenter", nameof(CostCenter), createdImmediate.Id,
                        before: null, after: definition, context: new { ReasonRequirements = requirements }, justification: reason ?? string.Empty,
                        required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                        message: "Se creó el Centro de Costo.");
                    var applied = await _db.CostCenters.SingleAsync(center => center.PublicId == createdImmediate.Id, ct);
                    await CatalogModelNotice.PublishAppliedAsync(_db, applied, [ExecutionOperationTypes.Create], ct);
                }
                return immediate;
            }
            var draft = await CreateImmediateAsync(ToSave(definition with { Status = "Inactive", PersonIds = [] }) with { OperationReason = reason }, auditReason, ct);
            if (draft.Value is not CostCenterResponse created || (int)draft.Status >= 400)
                throw new InvalidOperationException("No se pudo reservar el alta del Centro de Costo.");
            var center = await _db.CostCenters.SingleAsync(x => x.PublicId == created.Id, ct);
            center.CreationPending = true;
            await _db.SaveChangesAsync(ct);
            var result = await PrepareModelAsync(center, null, definition, [ExecutionOperationTypes.Create], null, reason,
                requirements, submissionKey, requiredPermissions, ct);
            return UseCaseResponse.Created(result.Value);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task<UseCaseResponse> UpdateAsync(Guid id, PutCostCenterRequest request, UpdateIntent updateIntent,
        CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? UpdateLocalAsync(id, request, updateIntent, key, cancellationToken)
            : UpdateCoreAsync(id, request, updateIntent, null, cancellationToken);

    internal async Task<UseCaseResponse> UpdateLocalAsync(Guid id, PutCostCenterRequest request, UpdateIntent updateIntent,
        Guid key, CancellationToken ct)
        => await CompleteLocalAsync(await UpdateCoreAsync(id, request, updateIntent, key, ct), ct);

    private async Task<UseCaseResponse> CompleteLocalAsync(UseCaseResponse result, CancellationToken ct)
    {
        if (result.Value is not CostCenterResponse { GovernedTask: { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task })
            return result;
        var service = (AccessChangeTaskApplicationService)_tasks!;
        var proposal = await _db.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.PublicId == task.Id, ct);
        var applied = await service.ApplyAtSaveAsync(proposal, ApplyLocalDefinitionAsync, ct);
        var id = await _db.CostCenters.Where(x => x.Id == applied.EntityId).Select(x => x.PublicId).SingleAsync(ct);
        var current = (await GetAsync(id, ct)).Value as CostCenterResponse
            ?? throw new InvalidOperationException("No se pudo consultar el Centro de Costo registrado.");
        var response = current with { GovernedTask = await service.LocalDetailAsync(applied, ct) };
        return result.Status == UseCaseHttpStatus.Created ? UseCaseResponse.Created(response) : UseCaseResponse.Ok(response);
    }

    private Task<UseCaseResponse> UpdateCoreAsync(Guid id, PutCostCenterRequest request, UpdateIntent updateIntent,
        Guid? submissionKey, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var current = await _db.CostCenters.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id, ct);
            if (current is null) return UseCaseResponse.NotFound("No se encontró el Centro de Costo.");
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), current.RowVersion);
            if (await HasModelPendingAsync(current.Id, ct))
                return UseCaseResponse.Conflict("El Centro de Costo tiene un cambio pendiente; espere su resolución.");
            Validator.ValidateObject(request, new(request), true);
            var before = await ReadModelAsync(current, ct);
            var after = NormalizeModel(request.ToSaveRequest());
            var intent = PartialUpdateContract<PutCostCenterRequest>.Describe(ToPut(before, current.RowVersion),
                ToPut(after, current.RowVersion), ModelJson, request.RequestedProperties ?? updateIntent.RequestedProperties);
            IReadOnlyList<string> operations = current.CreationPending ? [ExecutionOperationTypes.Create]
                : ModelChangeOperations.ForUpdate(intent, after.Status);
            var changesMembership = !before.PersonIds.ToHashSet().SetEquals(after.PersonIds);
            var requiredPermissions = await RequirePermissionsAsync(operations, changesMembership, ct);
            var validation = await ValidateModelAsync(after, current.Id, ct);
            if (validation is not null) return validation;
            if (operations.Count == 0) return await GetAsync(id, ct);
            await ModelChangeAdmissionGuard.RequireDefinitionAsync(_db, nameof(CostCenter), current.Id, before, after, ct, intent);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                operations.Select(operation => new ModelChangePolicyScope(nameof(CostCenter), operation)).ToArray(), false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode);
            var immediate = submissionKey is null;
            foreach (var operation in operations)
                immediate &= (await ActionGovernancePolicyResolver.ResolveAsync(_db, nameof(CostCenter), operation, ct)).ExecutionMode == ActionExecutionModes.Immediate;
            if (!immediate)
                return await PrepareModelAsync(current, current.CreationPending ? null : before, after, operations,
                    current.CreationPending ? null : intent, reason, requirements, submissionKey, requiredPermissions, ct);
            await ApplyModelAsync(current, after, intent,
                OperationAuditReason.Captured(reason, requirements.EffectiveMode == OperationReasonMode.Required), ct);
            await _audit.WriteCapturedChangeAsync("SaveCostCenter", nameof(CostCenter), current.PublicId,
                before, after, context: new { ReasonRequirements = requirements },
                justification: reason ?? string.Empty, required: requirements.EffectiveMode == OperationReasonMode.Required,
                cancellationToken: ct, message: "Se guardó el Centro de Costo y su selección de Identidades.");
            var applied = await _db.CostCenters.SingleAsync(center => center.Id == current.Id, ct);
            await CatalogModelNotice.PublishAppliedAsync(_db, applied, operations, ct, beforeValues: before, afterValues: after);
            return await GetAsync(id, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, taskId, nameof(CostCenter), task.EntityId ?? 0,
                ExecutionQueueTypes.FormalOrganizationLifecycle, snapshot.AfterJson, ModelOperations, ct);
            if (checkpoint.Applied) return;
            await ApplyDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), task.PayloadJson, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplyDefinitionAsync(ModelDefinitionApplication.FromRequest(request), request.PayloadJson, null, ct);

    private async Task<string> ApplyDefinitionAsync(ModelDefinitionApplication change, string command,
        GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        if (change.Request is not null && (change.Request.EntityType != nameof(CostCenter)
            || payload.RootElement.GetProperty("jobType").GetString() != ExecutionQueueTypes.FormalOrganizationLifecycle
            || payload.RootElement.GetProperty("operationVariant").ValueKind != JsonValueKind.Null
            || !ModelOperations.Contains(change.OperationType)))
            throw new InvalidOperationException("La propuesta no corresponde a una definición de organización formal.");
        var current = await _db.CostCenters.AsNoTracking().SingleAsync(x => x.Id == change.EntityId, ct);
        change.RequireVersion(current.RowVersion);
        var after = JsonSerializer.Deserialize<CostCenterDefinition>(change.AfterJson, ModelJson)
            ?? throw new InvalidOperationException("La tarea no conserva la definición aprobada del Centro de Costo.");
        var before = await ReadModelAsync(current, ct);
        var (version, intent) = GovernedModelUpdateIntent.Require<PutCostCenterRequest>(
            change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement);
        if (change.OperationType == ExecutionOperationTypes.Create)
        {
            if (!current.CreationPending || current.Status != "Inactive" || before.PersonIds.Length != 0)
                throw new InvalidOperationException("El alta del Centro de Costo ya no conserva su borrador inerte.");
            change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Create]);
            intent = PartialUpdateContract<PutCostCenterRequest>.Describe(ToPut(before, current.RowVersion), ToPut(after, current.RowVersion), ModelJson);
        }
        else
        {
            UpdateVersion.RequireMatch(version, current.RowVersion);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(before, ModelJson), change.BeforeJson);
            change.RequireOperations(payload.RootElement, ModelChangeOperations.ForUpdate(intent, after.Status));
        }
        var dependencies = payload.RootElement.GetProperty("modelDefinitionJson").GetString()
            ?? throw new InvalidOperationException("El Centro de Costo no conserva sus dependencias aprobadas.");
        var frozen = JsonSerializer.Deserialize<CostCenterDependencies>(dependencies, ModelJson)
            ?? throw new InvalidOperationException("Faltan las dependencias del Centro de Costo.");
        GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(
            await DependenciesAsync(before, after, ct, frozen.MembershipOnly, frozen.IdentityOnly), ModelJson), dependencies);
        var validation = await ValidateModelAsync(after, current.Id, ct);
        if (validation is not null) throw new InvalidOperationException("La selección o el ámbito del Centro de Costo ya no son válidos para aplicar la propuesta.");
        await ApplyModelAsync(current, after, intent!, OperationAuditReason.Reused(change.OperationReason), ct);
        if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
        var applied = await _db.CostCenters.SingleAsync(center => center.Id == current.Id, ct);
        await CatalogModelNotice.PublishAppliedAsync(_db, applied,
            change.OperationType == ExecutionOperationTypes.Create ? [ExecutionOperationTypes.Create]
                : ModelChangeOperations.ForUpdate(intent!, after.Status), ct, change.JobId,
            beforeValues: change.Request is null ? null : before, request: change.Request);
        return change.Request is null ? change.AfterJson : JsonSerializer.Serialize(await ReadModelAsync(applied, ct), ModelJson);
    }

    private async Task<UseCaseResponse> PrepareModelAsync(CostCenter current, CostCenterDefinition? before,
        CostCenterDefinition after, IReadOnlyList<string> operations, UpdateIntent? intent, string? reason,
        OperationReasonRequirements requirements, Guid? submissionKey, IReadOnlyList<string>? requiredPermissions, CancellationToken ct)
    {
        var currentModel = await ReadModelAsync(current, ct);
        var dependencies = await DependenciesAsync(currentModel, after, ct, submissionKey.HasValue, submissionKey.HasValue);
        var command = new PrepareEntityAccessChangeTaskRequest(nameof(CostCenter), current.Id, ExecutionQueueTypes.FormalOrganizationLifecycle,
                operations[0], $"Guardar Centro de Costo {current.Name}", reason,
                before is null ? "{}" : JsonSerializer.Serialize(before, ModelJson), JsonSerializer.Serialize(after, ModelJson),
                dependencies.Persons.Select(x => x.InternalId).ToArray(),
                ModelDefinitionJson: JsonSerializer.Serialize(dependencies, ModelJson), UpdateIntent: intent,
                BaseRowVersion: before is null ? null : Convert.ToBase64String(current.RowVersion), OperationTypes: operations,
                RequiredResourcePermissionKeys: requiredPermissions);
        AccessChangeTaskDto task;
        if (_tasks is null) throw new InvalidOperationException("No está disponible el gobierno de cambios del Centro de Costo.");
        if (submissionKey is Guid key)
        {
            var service = (AccessChangeTaskApplicationService)_tasks;
            var proposal = await service.RegisterLocalAsync(current, command, key, ct);
            task = await service.LocalDetailAsync(proposal, ct);
        }
        else
        {
            var prepared = await _tasks.PrepareEntityAsync(command, ct);
            task = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar el cambio completo del Centro de Costo.");
            var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<CostCenter>(_db, taskId, current.Id, ct);
        }
        await _audit.WriteCapturedChangeAsync("RequestCostCenterChange", nameof(CostCenter), current.PublicId, before,
            after, context: new { TaskId = task.Id }, justification: reason ?? string.Empty, cancellationToken: ct,
            required: requirements.EffectiveMode == OperationReasonMode.Required,
            message: "Se registró el cambio completo del Centro de Costo y sus Identidades; se conserva el modelo vigente hasta aplicarlo.");
        var response = (await GetAsync(current.PublicId, ct)).Value as CostCenterResponse
            ?? throw new InvalidOperationException("No se pudo consultar el Centro de Costo registrado.");
        return UseCaseResponse.Ok(response with { GovernedTask = task });
    }

    private Task<IReadOnlyList<string>?> RequirePermissionsAsync(IReadOnlyList<string> operations, bool changesMembership, CancellationToken ct) =>
        CatalogResourcePermissions.RequireAsync(_permissions, nameof(CostCenter),
            changesMembership ? operations.Append(CostCenterPermissions.ChangeMembershipAction) : operations, ct);

    private async Task ApplyModelAsync(CostCenter current, CostCenterDefinition after, UpdateIntent intent,
        OperationAuditReason auditReason, CancellationToken ct)
    {
        var result = await UpdateImmediateAsync(current.PublicId, ToPut(after, current.RowVersion, auditReason.Reason), intent, auditReason, ct);
        if ((int)result.Status >= 400) throw new InvalidOperationException("No se pudo aplicar el cambio completo del Centro de Costo.");
        if (current.CreationPending)
        {
            var stored = await _db.CostCenters.SingleAsync(x => x.Id == current.Id, ct);
            stored.CreationPending = false;
            await _db.SaveChangesAsync(ct);
            await WriteCostCenterAuditAsync("ApplyCostCenterCreation", current.PublicId, null, after, auditReason, ct);
        }
    }

    private async Task<UseCaseResponse?> ValidateModelAsync(CostCenterDefinition definition, long? id, CancellationToken ct)
    {
        if (definition.PersonIds.Any(x => x == Guid.Empty))
            return UseCaseResponse.BadRequest("La selección de Identidades contiene identificadores vacíos (GUID vacío).");
        if (definition.PersonIds.Distinct().Count() != definition.PersonIds.Length)
            return UseCaseResponse.BadRequest("La selección de Identidades contiene elementos duplicados.");
        long? companyId = null;
        if (definition.CompanyId.HasValue)
        {
            companyId = await PublicEntityIdResolver.ResolveIdAsync<Company>(_db, definition.CompanyId, ct);
            if (!companyId.HasValue) return UseCaseResponse.NotFound("No se encontró la Empresa indicada.");
        }
        var people = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => !x.CreationPending && definition.PersonIds.Contains(x.PublicId)).ToListAsync(ct);
        if (people.Count != definition.PersonIds.Length) return UseCaseResponse.BadRequest("La selección contiene Identidades que no existen.");
        var existing = id.HasValue ? await _db.Persons.AsNoTracking().Where(x => x.CostCenterId == id).Select(x => x.PublicId).ToArrayAsync(ct) : [];
        var errors = await ValidatePersonSelectionAsync(id, companyId, definition.Status, people,
            definition.PersonIds.Except(existing).Any(), id.HasValue, ct);
        if (errors.Count != 0) return BuildConflictError("No se pudo guardar el Centro de Costo:", errors);
        return await _lifecycle.ValidateCostCenterAsync(new() { Code = definition.Code, Name = definition.Name,
            CompanyId = companyId, Status = definition.Status }, id, people.Select(x => x.Id).ToArray(), ct);
    }

    private async Task<CostCenterDefinition> ReadModelAsync(CostCenter center, CancellationToken ct) => new(center.Code, center.Name,
        center.CompanyId.HasValue ? await _db.Companies.IgnoreQueryFilters().Where(x => x.Id == center.CompanyId).Select(x => (Guid?)x.PublicId).SingleAsync(ct) : null,
        center.Status, (await _db.Persons.AsNoTracking().Where(x => x.CostCenterId == center.Id).Select(x => x.PublicId).ToArrayAsync(ct)).Order().ToArray());

    private async Task<CostCenterDependencies> DependenciesAsync(CostCenterDefinition before, CostCenterDefinition after, CancellationToken ct, bool membershipOnly, bool identityOnly)
    {
        var ids = before.PersonIds.Union(after.PersonIds).ToArray();
        var people = await _db.Persons.AsNoTracking().IgnoreQueryFilters().Where(x => ids.Contains(x.PublicId)).OrderBy(x => x.Id)
            .Select(x => new PersonDependency(x.Id, x.PublicId, membershipOnly ? "" : Convert.ToBase64String(x.RowVersion), x.CompanyId, x.CostCenterId, x.IsDeleted)).ToArrayAsync(ct);
        var company = after.CompanyId.HasValue ? await _db.Companies.AsNoTracking().Where(x => x.PublicId == after.CompanyId)
            .Select(x => new CompanyDependency(x.PublicId, identityOnly ? "" : Convert.ToBase64String(x.RowVersion))).SingleAsync(ct) : null;
        return new(company, people, membershipOnly, identityOnly);
    }

    private Task<bool> HasModelPendingAsync(long id, CancellationToken ct)
        => ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.EntityType == nameof(CostCenter) && x.EntityId == id && ModelPendingStatuses.Contains(x.Status), ct);

    private static CostCenterDefinition NormalizeModel(SaveCostCenterRequest request)
    {
        var code = request.Code?.Trim() ?? ""; var name = request.Name?.Trim() ?? ""; var status = request.Status?.Trim() ?? "";
        var people = request.PersonIds?.ToArray() ?? [];
        if (code.Length is 0 or > 64 || name.Length is 0 or > 160)
            throw new ValidationException("El código, nombre o selección de Identidades del Centro de Costo no son válidos.");
        if (!status.Equals("Active", StringComparison.OrdinalIgnoreCase) && !status.Equals("Inactive", StringComparison.OrdinalIgnoreCase))
            throw new ValidationException("El estado del Centro de Costo debe ser Active o Inactive.");
        return new(code, name, request.CompanyId, status.Equals("Active", StringComparison.OrdinalIgnoreCase) ? "Active" : "Inactive", people.Order().ToArray());
    }

    private static SaveCostCenterRequest ToSave(CostCenterDefinition value) => new(value.Code, value.Name, value.CompanyId, value.Status, value.PersonIds);
    private static PutCostCenterRequest ToPut(CostCenterDefinition value, byte[] version, string? reason = null) => new()
    {
        Code = value.Code, Name = value.Name, CompanyId = value.CompanyId, Status = value.Status, PersonIds = value.PersonIds, RowVersion = version, OperationReason = reason
    };
    private sealed record CostCenterDefinition(string Code, string Name, Guid? CompanyId, string Status, Guid[] PersonIds);
    private sealed record CostCenterDependencies(CompanyDependency? Company, PersonDependency[] Persons,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        bool MembershipOnly = false,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
        bool IdentityOnly = false);
    private sealed record CompanyDependency(Guid Id, string RowVersion);
    private sealed record PersonDependency(long InternalId, Guid Id, string RowVersion, long? CompanyId, long? CostCenterId, bool IsDeleted);
}
