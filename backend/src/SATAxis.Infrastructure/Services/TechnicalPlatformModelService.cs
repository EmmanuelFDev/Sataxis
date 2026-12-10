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

public sealed class TechnicalPlatformModelService(SataxisDbContext db, ICrudService<TechnicalPlatform> crud,
    IAccessCatalogPublicBoundaryService boundary, IAccessChangeTaskApplicationService tasks, IAuditWriter audit,
    IResourcePermissionEvaluator? permissions = null)
    : ITechnicalPlatformModelService
{
    public const string OperationVariant = "TechnicalPlatformModel";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] SaveOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate];

    public Task<UseCaseResponse> CreateAsync(SaveTechnicalPlatformRequest request, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(tasks) is Guid key
            ? CreateLocalAsync(request, key, cancellationToken)
            : CreateCoreAsync(request, null, cancellationToken);

    internal async Task<UseCaseResponse> CreateLocalAsync(SaveTechnicalPlatformRequest request, Guid key, CancellationToken ct)
        => await CompleteLocalAsync(await CreateCoreAsync(request, key, ct), ct);

    private Task<UseCaseResponse> CreateCoreAsync(SaveTechnicalPlatformRequest request, Guid? submissionKey, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await CatalogResourcePermissions.RequireAsync(permissions, nameof(TechnicalPlatform), [ExecutionOperationTypes.Create], ct);
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var definition = TechnicalPlatformDefinition.From(Normalize(request));
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
                [new(nameof(TechnicalPlatform), ExecutionOperationTypes.Create)], false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode);
            var resolution = await boundary.ResolveAsync(definition.ToRequest(), ct);
            if (resolution.Value is null) return UseCaseResponse.NotFound("No se encontró una de las Identidades responsables indicadas.");
            var entity = await ResolveAsync(definition, 0, ct);
            var policy = await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(TechnicalPlatform), ExecutionOperationTypes.Create, ct);
            entity.CreationPending = submissionKey.HasValue || policy.ExecutionMode != ActionExecutionModes.Immediate;
            if (entity.CreationPending) entity.Status = "Inactive";
            var created = await crud.CreateAsync(entity, ct,
                OperationAuditReason.Captured(reason, requirements.EffectiveMode == OperationReasonMode.Required));
            if (!created.CreationPending)
            {
                await audit.WriteCapturedOperationReasonAsync("CreateTechnicalPlatform", nameof(TechnicalPlatform), created.PublicId,
                    null, definition, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct);
                await FormalCatalogNotice.CaptureAsync(db, created, [ExecutionOperationTypes.Create], [], ct,
                    contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(db, null, await CatalogResponsibilityNotice.ReadAsync(db, created, ct), ct));
                return UseCaseResponse.Created(await boundary.ToResponseAsync(created, ct));
            }
            var prepared = await PrepareAsync(created, null, definition, [ExecutionOperationTypes.Create], null, reason, requirements, submissionKey, ct);
            return UseCaseResponse.Created(prepared.Value);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task<UseCaseResponse> SaveAsync(Guid id, PutTechnicalPlatformRequest request, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(tasks) is Guid key
            ? SaveLocalAsync(id, request, key, cancellationToken)
            : SaveCoreAsync(id, request, null, cancellationToken);

    internal async Task<UseCaseResponse> SaveLocalAsync(Guid id, PutTechnicalPlatformRequest request, Guid key, CancellationToken ct)
        => await CompleteLocalAsync(await SaveCoreAsync(id, request, key, ct), ct);

    private async Task<UseCaseResponse> CompleteLocalAsync(UseCaseResponse result, CancellationToken ct)
    {
        if (result.Value is not TechnicalPlatformResponse { GovernedTask: { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task })
            return result;
        var service = (AccessChangeTaskApplicationService)tasks;
        var proposal = await db.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.PublicId == task.Id, ct);
        var applied = await service.ApplyAtSaveAsync(proposal, ApplyLocalDefinitionAsync, ct);
        var current = await db.TechnicalPlatforms.AsNoTracking().SingleAsync(x => x.Id == applied.EntityId, ct);
        var response = (await boundary.ToResponseAsync(current, ct)) with { GovernedTask = await service.LocalDetailAsync(applied, ct) };
        return result.Status == UseCaseHttpStatus.Created ? UseCaseResponse.Created(response) : UseCaseResponse.Ok(response);
    }

    private Task<UseCaseResponse> SaveCoreAsync(Guid id, PutTechnicalPlatformRequest request, Guid? submissionKey, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var current = await db.TechnicalPlatforms.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id, ct);
            if (current is null) return UseCaseResponse.NotFound("No se encontró la Plataforma Técnica.");
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), current.RowVersion);
            if (await TechnicalPlatformPendingChanges.ExistsAsync(db, current.Id, null, ct))
                throw new InvalidOperationException("La Plataforma Técnica tiene un cambio pendiente o fallido; resuelva esa tarea antes de modificarla.");
            Validator.ValidateObject(request, new(request), true);
            var after = TechnicalPlatformDefinition.From(Normalize(request.ToSaveRequest()));
            var resolution = await boundary.ResolveAsync(after.ToRequest(), ct);
            if (resolution.Value is null) return UseCaseResponse.NotFound("No se encontró una de las Identidades responsables indicadas.");
            var proposed = await ResolveAsync(after, current.Id, ct);
            var before = await DefinitionAsync(current, ct);
            var intent = PartialUpdateContract<PutTechnicalPlatformRequest>.Describe(ToPut(before, current.RowVersion),
                ToPut(after, current.RowVersion), JsonOptions, request.RequestedProperties);
            IReadOnlyList<string> operations = current.CreationPending ? [ExecutionOperationTypes.Create] : ModelChangeOperations.ForUpdate(intent, after.Status);
            if (operations.Count == 0) return UseCaseResponse.Ok(await boundary.ToResponseAsync(current, ct));
            await CatalogResourcePermissions.RequireAsync(permissions, nameof(TechnicalPlatform), operations, ct);
            await ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(TechnicalPlatform), current.Id, ct, intent);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
                operations.Select(operation => new ModelChangePolicyScope(nameof(TechnicalPlatform), operation)).ToArray(), false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode);
            var immediate = !submissionKey.HasValue;
            foreach (var operation in operations)
                immediate &= (await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(TechnicalPlatform), operation, ct)).ExecutionMode == ActionExecutionModes.Immediate;
            if (immediate)
            {
                var noticeBefore = await CatalogResponsibilityNotice.ReadAsync(db, current, ct);
                proposed.RowVersion = current.RowVersion;
                var updated = await crud.UpdateByInternalIdAsync(current.Id, proposed, ct, intent,
                    OperationAuditReason.Captured(reason, requirements.EffectiveMode == OperationReasonMode.Required))
                    ?? throw new InvalidOperationException("La Plataforma Técnica ya no está disponible.");
                await audit.WriteCapturedOperationReasonAsync("UpdateTechnicalPlatform", nameof(TechnicalPlatform), current.PublicId,
                    before, after, reason ?? string.Empty, requirements.EffectiveMode == OperationReasonMode.Required, ct);
                await FormalCatalogNotice.CaptureAsync(db, updated, operations, [], ct,
                    contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(db, noticeBefore,
                        await CatalogResponsibilityNotice.ReadAsync(db, updated, ct), ct), beforeValues: before, afterValues: after);
                return UseCaseResponse.Ok(await boundary.ToResponseAsync(updated, ct));
            }
            return await PrepareAsync(current, current.CreationPending ? null : before, after, operations,
                current.CreationPending ? null : intent, reason, requirements, submissionKey, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    public Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(db, taskId, nameof(TechnicalPlatform), task.EntityId ?? 0,
                ExecutionQueueTypes.TechnicalCatalogLifecycle, snapshot.AfterJson, SaveOperations, ct);
            if (checkpoint.Applied) return;
            await ApplyDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), task.PayloadJson, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplyDefinitionAsync(ModelDefinitionApplication.FromRequest(request), request.PayloadJson, null, ct);

    private async Task<string> ApplyDefinitionAsync(ModelDefinitionApplication change, string command,
        GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        if (payload.RootElement.GetProperty("operationVariant").GetString() != OperationVariant
            || change.Request is not null && (change.Request.EntityType != nameof(TechnicalPlatform)
                || payload.RootElement.GetProperty("jobType").GetString() != ExecutionQueueTypes.TechnicalCatalogLifecycle
                || !SaveOperations.Contains(change.OperationType)))
            throw new InvalidOperationException("La tarea no contiene un comando de Plataforma Técnica.");
        var current = await db.TechnicalPlatforms.AsNoTracking().SingleAsync(x => x.Id == change.EntityId, ct);
        var delta = change.Request is not null && ModelFieldDelta.Enabled(payload.RootElement);
        if (!delta) change.RequireVersion(current.RowVersion);
        var after = GovernedModelDefinitionJson.Read<TechnicalPlatformDefinition>(change.AfterJson, "Falta la definición aprobada de la Plataforma Técnica.", JsonOptions);
        var (version, intent) = GovernedModelUpdateIntent.Require<PutTechnicalPlatformRequest>(change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement);
        if (change.OperationType == ExecutionOperationTypes.Create)
        {
            if (!current.CreationPending || current.Status != "Inactive")
                throw new InvalidOperationException("El alta ya no conserva el borrador inactivo de Plataforma Técnica.");
            change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Create]);
        }
        else
        {
            var actual = await DefinitionAsync(current, ct);
            if (delta)
            {
                change.RequireBaseVersion(version);
                after = ModelFieldDelta.MergeProfile(change.BeforeJson, after, actual, intent!, JsonOptions, nameof(TechnicalPlatform));
            }
            else
            {
                UpdateVersion.RequireMatch(version, current.RowVersion);
                GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(actual, JsonOptions), change.BeforeJson);
            }
            change.RequireOperations(payload.RootElement, ModelChangeOperations.ForUpdate(intent, after.Status));
        }
        var expectedOwners = JsonSerializer.Deserialize<OwnerDependency[]>(payload.RootElement.GetProperty("modelDefinitionJson").GetString()!, JsonOptions)
            ?? throw new InvalidOperationException("Falta el contexto aprobado de responsables.");
        var actualOwners = await OwnersAsync(after, ct, expectedOwners.All(x => x.RowVersion.StartsWith("profile-v1:", StringComparison.Ordinal)));
        if (!expectedOwners.SequenceEqual(actualOwners))
            throw new ResourceVersionConflictException("Las Identidades responsables cambiaron desde la propuesta. Recargue los datos antes de guardar.");
        var proposed = await ResolveAsync(after, current.Id, ct);
        proposed.RowVersion = current.RowVersion;
        var noticeBefore = current.CreationPending ? null : await CatalogResponsibilityNotice.ReadAsync(db, current, ct);
        var updated = await crud.UpdateByInternalIdAsync(current.Id, proposed, ct, intent,
            OperationAuditReason.Reused(change.OperationReason))
            ?? throw new InvalidOperationException("La Plataforma Técnica ya no está disponible.");
        if (checkpoint is not null) await checkpoint.CompleteAsync(db, [], ct);
        await FormalCatalogNotice.CaptureAsync(db, updated,
            change.OperationType == ExecutionOperationTypes.Create ? [ExecutionOperationTypes.Create] : ModelChangeOperations.ForUpdate(intent, after.Status), [], ct, change.JobId,
            contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(db, noticeBefore, await CatalogResponsibilityNotice.ReadAsync(db, updated, ct), ct), beforeValues: noticeBefore?.PublicValues, request: change.Request);
        return JsonSerializer.Serialize(await DefinitionAsync(updated, ct), JsonOptions);
    }

    private async Task<UseCaseResponse> PrepareAsync(TechnicalPlatform current, TechnicalPlatformDefinition? before,
        TechnicalPlatformDefinition after, IReadOnlyList<string> operations, UpdateIntent? intent, string? reason,
        OperationReasonRequirements requirements, Guid? submissionKey, CancellationToken ct)
    {
        var command = new PrepareEntityAccessChangeTaskRequest(nameof(TechnicalPlatform), current.Id, ExecutionQueueTypes.TechnicalCatalogLifecycle,
            operations[0], "Guardar Plataforma Técnica", reason,
            before is null ? "{}" : JsonSerializer.Serialize(before, JsonOptions), JsonSerializer.Serialize(after, JsonOptions), [],
            OperationVariant: OperationVariant, ModelDefinitionJson: JsonSerializer.Serialize(await OwnersAsync(after, ct, submissionKey.HasValue), JsonOptions),
            UpdateIntent: intent, BaseRowVersion: before is null ? null : Convert.ToBase64String(current.RowVersion), OperationTypes: operations);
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
            task = GovernedCatalogCommand.RequireTask(prepared, "No se pudo registrar la propuesta de Plataforma Técnica.");
            var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
            await GovernedCommandApplicationCheckpoint.CaptureAsync<TechnicalPlatform>(db, taskId, current.Id, ct);
        }
        await audit.WriteCapturedChangeAsync("RequestTechnicalPlatformChange", nameof(TechnicalPlatform), current.PublicId,
            before, after, context: new { TaskId = task.Id }, justification: reason ?? string.Empty,
            required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
            message: "Se registró la propuesta completa de Plataforma Técnica; se conserva el modelo vigente hasta aplicarla.");
        return UseCaseResponse.Ok((await boundary.ToResponseAsync(current, ct)) with { GovernedTask = task });
    }

    private async Task<TechnicalPlatform> ResolveAsync(TechnicalPlatformDefinition definition, long id, CancellationToken ct)
    {
        var result = await boundary.ResolveAsync(definition.ToRequest(), ct);
        var entity = result.Value ?? throw new ValidationException("No se encontró alguna de las Identidades responsables indicadas.");
        if (await db.TechnicalPlatforms.IgnoreQueryFilters().AnyAsync(x => x.Id != id && x.Code == entity.Code, ct))
            throw new InvalidOperationException("Ya existe una Plataforma Técnica con ese código.");
        foreach (var property in db.Model.FindEntityType(typeof(TechnicalPlatform))!.GetProperties().Where(x => x.ClrType == typeof(string)))
        {
            var value = property.PropertyInfo?.GetValue(entity) as string;
            if (property.GetMaxLength() is int maximum && value?.Length > maximum)
                throw new ValidationException($"El campo {property.Name} admite como máximo {maximum} caracteres.");
        }
        return entity;
    }

    private async Task<TechnicalPlatformDefinition> DefinitionAsync(TechnicalPlatform current, CancellationToken ct)
        => TechnicalPlatformDefinition.From((PutTechnicalPlatformRequest.From(await boundary.ToResponseAsync(current, ct))).ToSaveRequest());

    private async Task<OwnerDependency[]> OwnersAsync(TechnicalPlatformDefinition definition, CancellationToken ct, bool semantic)
    {
        var ids = new[] { definition.TechnicalOwnerPersonId, definition.FunctionalOwnerPersonId, definition.SecurityOwnerPersonId }
            .Where(x => x.HasValue).Select(x => x!.Value).Distinct().Order().ToArray();
        var people = await db.Persons.AsNoTracking().Where(x => ids.Contains(x.PublicId)).ToArrayAsync(ct);
        if (people.Length != ids.Length) throw new ValidationException("Alguna Identidad responsable ya no está disponible.");
        return people.OrderBy(x => x.PublicId).Select(x => new OwnerDependency(x.PublicId, semantic
            ? "profile-v1:" + ApplicationConnectorAccountRecipientAccessService.AccountPersonInputsHash(x)
            : Convert.ToBase64String(x.RowVersion))).ToArray();
    }

    private static SaveTechnicalPlatformRequest Normalize(SaveTechnicalPlatformRequest request)
    {
        var result = request with { Code = request.Code?.Trim() ?? "", Name = request.Name?.Trim() ?? "", Type = request.Type?.Trim() ?? "",
            Description = request.Description?.Trim() ?? "", Criticality = request.Criticality?.Trim() ?? "", Environment = request.Environment?.Trim() ?? "",
            Status = request.Status?.Trim() ?? "" };
        if (new[] { result.Code, result.Name, result.Type, result.Criticality, result.Environment }.Any(string.IsNullOrWhiteSpace))
            throw new ValidationException("Debe indicar código, nombre, tipo, criticidad y entorno de la Plataforma Técnica.");
        if (!result.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) && !result.Status.Equals("Inactive", StringComparison.OrdinalIgnoreCase))
            throw new ValidationException("El estado de Plataforma Técnica debe ser Active o Inactive.");
        return result with { Status = result.Status.Equals("Active", StringComparison.OrdinalIgnoreCase) ? "Active" : "Inactive" };
    }

    private static PutTechnicalPlatformRequest ToPut(TechnicalPlatformDefinition request, byte[] version) => new()
    {
        RowVersion = version, Code = request.Code, Name = request.Name, Type = request.Type, Description = request.Description,
        Criticality = request.Criticality, TechnicalOwnerPersonId = request.TechnicalOwnerPersonId, FunctionalOwnerPersonId = request.FunctionalOwnerPersonId,
        SecurityOwnerPersonId = request.SecurityOwnerPersonId, Environment = request.Environment, Status = request.Status
    };

    private sealed record OwnerDependency(Guid Id, string RowVersion);
}
