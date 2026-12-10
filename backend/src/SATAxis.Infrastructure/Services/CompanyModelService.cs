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

public sealed partial class CompanyModelService(SataxisDbContext db, ICrudService<Company> crud,
    IAccessChangeTaskApplicationService tasks, IAuditWriter audit, FluentValidation.IValidator<Company>? validator = null,
    IResourcePermissionEvaluator? permissions = null) : ICompanyModelService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<UseCaseResponse> SaveAsync(Guid id, PutCompanyRequest request, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(tasks) is Guid key
            ? SaveLocalAsync(id, request, key, cancellationToken)
            : SaveCoreAsync(id, request, null, cancellationToken);

    internal async Task<UseCaseResponse> SaveLocalAsync(Guid id, PutCompanyRequest request, Guid key, CancellationToken ct)
    {
        var result = await SaveCoreAsync(id, request, key, ct);
        if (result.Value is not CompanyModelSaveResponse { GovernedTask: { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task })
            return result;
        var service = (AccessChangeTaskApplicationService)tasks;
        var proposal = await db.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.PublicId == task.Id, ct);
        var applied = await service.ApplyAtSaveAsync(proposal, ApplyLocalDefinitionAsync, ct);
        var current = await db.Companies.AsNoTracking().SingleAsync(x => x.Id == applied.EntityId, ct);
        return UseCaseResponse.Ok(Response(current, await service.LocalDetailAsync(applied, ct)));
    }

    private Task<UseCaseResponse> SaveCoreAsync(Guid id, PutCompanyRequest request, Guid? submissionKey, CancellationToken cancellationToken)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var current = await GetForManagementAsync(id, ct);
            if (current is null) return UseCaseResponse.NotFound("No se encontró la Empresa.");
            UpdateVersion.RequireMatch(Convert.ToBase64String(request.RowVersion), current.RowVersion);
            if (await ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().AnyAsync(x => !x.IsDeleted
                    && x.EntityType == nameof(Company) && x.EntityId == current.Id
                    && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled
                        || x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Retry
                        || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed), ct))
                throw new InvalidOperationException("La Empresa tiene un cambio pendiente. Espere su resolución antes de modificarla.");

            System.ComponentModel.DataAnnotations.Validator.ValidateObject(request, new(request), true);
            var proposed = Normalize(request);
            await ValidateAsync(proposed, current.Id, ct);
            if (current.CreationPending)
                return await SaveCreationDraftAsync(current, proposed, ct);
            var before = Snapshot(current);
            var after = new CompanyAttributes(proposed.Code, proposed.Name, proposed.LegalName, proposed.TaxId, proposed.Description);
            var intent = PartialUpdateContract<PutCompanyRequest>.Describe(ToPut(current), proposed, JsonOptions, request.RequestedProperties);
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(permissions, nameof(Company),
                [ExecutionOperationTypes.UpdateAttributes], ct);
            if (before == after) return UseCaseResponse.Ok(Response(current, null));
            await ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(Company), current.Id, ct, intent);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
                [new(nameof(Company), ExecutionOperationTypes.UpdateAttributes)], false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(proposed.OperationReason, requirements.EffectiveMode);
            var policy = await ActionGovernancePolicyResolver.ResolveAsync(db, nameof(Company), ExecutionOperationTypes.UpdateAttributes, ct);
            if (submissionKey is null && policy.ExecutionMode == ActionExecutionModes.Immediate)
            {
                var updated = await crud.UpdateByInternalIdAsync(current.Id, Entity(after, current.RowVersion), ct, intent,
                    OperationAuditReason.Captured(reason, requirements.EffectiveMode == OperationReasonMode.Required))
                    ?? throw new InvalidOperationException("La Empresa ya no está disponible.");
                await audit.WriteCapturedChangeAsync("UpdateCompany", nameof(Company), updated.PublicId, before,
                    after, context: new { ReasonRequirements = requirements }, justification: reason ?? string.Empty,
                    required: requirements.EffectiveMode == OperationReasonMode.Required,
                    cancellationToken: ct, message: "Se actualizó la Empresa.");
                await CatalogModelNotice.PublishAppliedAsync(db, updated, [ExecutionOperationTypes.UpdateAttributes], ct,
                    beforeValues: before, afterValues: Snapshot(updated));
                return UseCaseResponse.Ok(Response(updated, null));
            }
            var command = new PrepareEntityAccessChangeTaskRequest(
                nameof(Company), current.Id, ExecutionQueueTypes.FormalOrganizationLifecycle, ExecutionOperationTypes.UpdateAttributes,
                $"Actualizar atributos de la Empresa {current.Name}", reason,
                JsonSerializer.Serialize(before, JsonOptions), JsonSerializer.Serialize(after, JsonOptions), [],
                Execute: true, DryRun: false, UpdateIntent: intent, BaseRowVersion: Convert.ToBase64String(current.RowVersion),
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
                if (prepared.Value is not AccessChangeTaskDto registered || (int)prepared.Status >= 400) return prepared;
                task = registered;
                var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(db).Where(x => x.PublicId == task.Id).Select(x => x.Id).SingleAsync(ct);
                await GovernedCommandApplicationCheckpoint.CaptureAsync<Company>(db, taskId, current.Id, ct);
            }
            await audit.WriteCapturedChangeAsync("RequestCompanyAttributesChange", nameof(Company), current.PublicId,
                before, after, context: new { TaskId = task.Id }, justification: reason ?? string.Empty, cancellationToken: ct,
                required: requirements.EffectiveMode == OperationReasonMode.Required,
                message: "Se registró el cambio de atributos de la Empresa; la información vigente se conserva hasta su aplicación.");
            return UseCaseResponse.Ok(Response(current, task));
        }, cancellationToken, IsolationLevel.Serializable);

    public Task ApplyByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().SingleAsync(x => x.Id == taskId && !x.IsDeleted, ct);
            var snapshot = await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync(x => x.ExecutionQueueItemId == taskId && !x.IsDeleted, ct);
            var checkpoint = await GovernedCommandApplicationCheckpoint.ReadAsync(db, taskId, nameof(Company), task.EntityId ?? 0,
                ExecutionQueueTypes.FormalOrganizationLifecycle, snapshot.AfterJson, [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes], ct);
            if (checkpoint.Applied) return;
            var current = await db.Companies.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == task.EntityId && !x.IsDeleted, ct);
            checkpoint.RequireVersion(current.RowVersion);
            if (task.OperationType == ExecutionOperationTypes.Create)
            {
                await ApplyCreationByInternalTaskIdAsync(task, snapshot, current, checkpoint, ct);
                return;
            }
            await ApplyAttributesAsync(current, ModelDefinitionApplication.FromJob(task, snapshot, checkpoint),
                task.PayloadJson, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal async Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
    {
        var current = await db.Companies.AsNoTracking().SingleAsync(x => x.Id == request.EntityId, ct);
        if (request.EntityType != nameof(Company) || request.OperationType != ExecutionOperationTypes.UpdateAttributes || current.CreationPending)
            throw new InvalidOperationException("Sólo se pueden aplicar los atributos de una Empresa vigente.");
        var change = ModelDefinitionApplication.FromRequest(request);
        return await ApplyAttributesAsync(current, change, request.PayloadJson, null, ct);
    }

    private async Task<string> ApplyAttributesAsync(Company current, ModelDefinitionApplication change, string command,
        GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        var before = JsonSerializer.Deserialize<CompanyAttributes>(change.BeforeJson, JsonOptions)
            ?? throw new InvalidOperationException("El cambio no conserva la información original de la Empresa.");
        var after = JsonSerializer.Deserialize<CompanyAttributes>(change.AfterJson, JsonOptions)
            ?? throw new InvalidOperationException("El cambio no conserva la información propuesta de la Empresa.");
        change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.UpdateAttributes]);
        var (baseVersion, intent) = GovernedModelUpdateIntent.Require<PutCompanyRequest>(change.OperationType, change.BeforeJson,
            change.AfterJson, payload.RootElement, "reason");
        change.RequireBaseVersion(baseVersion);
        var actual = Snapshot(current);
        if (change.Request is not null && ModelFieldDelta.Enabled(payload.RootElement))
        {
            after = ModelFieldDelta.Merge(before, after, actual, intent!, JsonOptions);
            before = actual;
        }
        else
        {
            UpdateVersion.RequireMatch(baseVersion, current.RowVersion);
            if (actual != before)
                throw new InvalidOperationException("La información de la Empresa cambió después de solicitar la aprobación.");
        }
        await ValidateAsync(ToPut(Entity(after, current.RowVersion)), current.Id, ct);
        _ = await crud.UpdateByInternalIdAsync(current.Id, Entity(after, current.RowVersion), ct, intent,
            OperationAuditReason.Reused(change.OperationReason))
            ?? throw new InvalidOperationException("La Empresa ya no está disponible.");
        if (checkpoint is not null) await checkpoint.CompleteAsync(db, [], ct);
        var applied = await db.Companies.SingleAsync(company => company.Id == current.Id, ct);
        await CatalogModelNotice.PublishAppliedAsync(db, applied, [ExecutionOperationTypes.UpdateAttributes], ct,
            change.JobId, beforeValues: change.Request is null ? null : before, request: change.Request);
        return JsonSerializer.Serialize(Snapshot(applied), JsonOptions);
    }

    private async Task ValidateAsync(PutCompanyRequest input, long currentId, CancellationToken ct)
    {
        System.ComponentModel.DataAnnotations.Validator.ValidateObject(input, new(input), true);
        var entityType = db.Model.FindEntityType(typeof(Company))!;
        foreach (var (property, label, value) in new[]
        {
            (nameof(Company.Code), "código", input.Code), (nameof(Company.Name), "nombre", input.Name),
            (nameof(Company.LegalName), "razón social", input.LegalName), (nameof(Company.TaxId), "identificación fiscal", input.TaxId),
            (nameof(Company.Description), "descripción", input.Description)
        })
        {
            var maximum = entityType.FindProperty(property)!.GetMaxLength();
            if (maximum.HasValue && value?.Length > maximum.Value)
                throw new System.ComponentModel.DataAnnotations.ValidationException($"El campo {label} admite como máximo {maximum.Value} caracteres.");
        }
        if (await db.Companies.IgnoreQueryFilters().AnyAsync(x => x.Id != currentId && x.Code == input.Code, ct))
            throw new InvalidOperationException("Ya existe una Empresa con el mismo código.");
        if (validator is not null)
        {
            var validation = await validator.ValidateAsync(Entity(new(input.Code, input.Name, input.LegalName, input.TaxId, input.Description), input.RowVersion), ct);
            if (!validation.IsValid) throw new FluentValidation.ValidationException(validation.Errors);
        }
    }

    private static PutCompanyRequest Normalize(PutCompanyRequest input) => new()
    {
        RowVersion = input.RowVersion, Code = input.Code.Trim(), Name = input.Name.Trim(), LegalName = input.LegalName.Trim(),
        TaxId = string.IsNullOrWhiteSpace(input.TaxId) ? null : input.TaxId.Trim(), Description = input.Description.Trim(),
        OperationReason = input.OperationReason
    };

    private static CompanyAttributes Snapshot(Company company) => new(company.Code, company.Name, company.LegalName, company.TaxId, company.Description);
    private static PutCompanyRequest ToPut(Company company) => new()
    {
        RowVersion = company.RowVersion, Code = company.Code, Name = company.Name, LegalName = company.LegalName,
        TaxId = company.TaxId, Description = company.Description
    };
    private static Company Entity(CompanyAttributes attributes, byte[] version) => new()
    {
        Code = attributes.Code, Name = attributes.Name, LegalName = attributes.LegalName,
        TaxId = attributes.TaxId, Description = attributes.Description, RowVersion = version
    };
    private static CompanyModelSaveResponse Response(Company company, AccessChangeTaskDto? task) => new(
        company.PublicId, company.Code, company.Name, company.LegalName, company.TaxId, company.Description,
        company.RowVersion, company.CreatedAt, company.UpdatedAt, task) { CreationPending = company.CreationPending };

    private sealed record CompanyAttributes(string Code, string Name, string LegalName, string? TaxId, string Description);
}
