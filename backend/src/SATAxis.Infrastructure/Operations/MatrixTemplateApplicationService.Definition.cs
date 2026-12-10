using SATAxis.Application.Auth;
using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class MatrixTemplateApplicationService
{
    private static readonly string[] DefinitionOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes];

    public Task<OperationResult<MatrixTemplateResponse>> SaveDefinitionAsync(Guid? id, SaveMatrixTemplateRequest input,
        PutMatrixTemplateRequest? request = null, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalDefinitionAsync(id, input, request, key, cancellationToken)
            : SaveDefinitionCoreAsync(id, input, request, null, cancellationToken);

    internal async Task<OperationResult<MatrixTemplateResponse>> SaveLocalDefinitionAsync(Guid? id, SaveMatrixTemplateRequest input, PutMatrixTemplateRequest? request, Guid key, CancellationToken token)
    {
        var result = await SaveDefinitionCoreAsync(id, input, request, key, token);
        if (result.Value?.GovernedTask is not { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task) return result;
        var applied = await GovernedCatalogCommand.ApplyAcceptedAsync(_db, _tasks, task, ApplyLocalDefinitionAsync, token);
        var current = await GetDefinitionAsync(result.Value.Id, token)
            ?? throw new InvalidOperationException("No se encontró la definición registrada.");
        return OperationResult<MatrixTemplateResponse>.Success(current with { GovernedTask = applied });
    }

    private Task<OperationResult<MatrixTemplateResponse>> SaveDefinitionCoreAsync(Guid? id, SaveMatrixTemplateRequest input, PutMatrixTemplateRequest? request, Guid? submissionKey, CancellationToken cancellationToken)
        => GovernedCatalogCommand.ExecuteAsync(_db, async ct =>
        {
            var current = id.HasValue ? await _db.MatrixTemplates.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct) : null;
            if (id.HasValue && current is null) return OperationResult<MatrixTemplateResponse>.NotFound();
            if (current is not null)
            {
                await _db.Entry(current).ReloadAsync(ct); ConsoleUpdateExecution.Validate(request!, current.RowVersion);
                if (await GovernedCatalogCommand.PendingAsync(_db, nameof(MatrixTemplate), current.Id, ct))
                    return OperationResult<MatrixTemplateResponse>.Conflict("La Plantilla tiene un cambio pendiente.");
            }
            var before = current is null ? null : PutMatrixTemplateRequest.From((await GetDefinitionAsync(current.PublicId, ct))!);
            input = NormalizeDefinition(input);
            var resolved = await _boundary.ResolveTemplateWriteAsync(input, ct);
            if (resolved.Status == OperationStatus.NotFound) return OperationResult<MatrixTemplateResponse>.NotFound(resolved.Error);
            if (resolved.Status != OperationStatus.Success) throw new ValidationException(resolved.Error);
            if (await _db.MatrixTemplates.IgnoreQueryFilters().AnyAsync(x => x.Code == input.Code && (!id.HasValue || x.PublicId != id.Value), ct))
                return OperationResult<MatrixTemplateResponse>.Conflict("Ya existe o existió una Plantilla con ese Código.");
            var after = Put(input, current?.RowVersion ?? []);
            var creation = current is null || current.CreationPending;
            var intent = creation ? null : PartialUpdateContract<PutMatrixTemplateRequest>.Describe(before!, after, GovernedCatalogCommand.Json, request!.RequestedProperties);
            string[] operations = creation ? [ExecutionOperationTypes.Create] : intent!.ChangedProperties.Count > 0 ? [ExecutionOperationTypes.UpdateAttributes] : [];
            if (operations.Length == 0) return OperationResult<MatrixTemplateResponse>.Success((await GetDefinitionAsync(current!.PublicId, ct))!);
            var permissionOperations = new List<string>();
            if (creation) permissionOperations.Add(ExecutionOperationTypes.Create);
            else if (intent!.ChangedProperties.Any(property => property != "fields"))
                permissionOperations.Add(ExecutionOperationTypes.UpdateAttributes);
            if (creation ? after.Fields.Count > 0 : intent!.ChangedProperties.Contains("fields"))
                permissionOperations.Add(nameof(MatrixTemplatePermissions.UpdateFields));
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(MatrixTemplate), permissionOperations, ct);
            // RegisterLocalAsync comprueba la definición y registra su alcance en esta misma transacción.
            if (current is not null && !submissionKey.HasValue) await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(MatrixTemplate), current.Id, ct, intent);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                operations.Select(operation => new ModelChangePolicyScope(nameof(MatrixTemplate), operation)).ToArray(), false, ct);
            var reason = OperationReasonRules.NormalizeAndValidate(request?.OperationReason ?? input.OperationReason, requirements.EffectiveMode);
            if (current is null)
            {
                current = resolved.Value!; current.CreationPending = true;
                _db.MatrixTemplates.Add(current); await _db.SaveChangesAsync(ct);
                after = Put(input, current.RowVersion);
            }
            if (submissionKey.HasValue || await GovernedCatalogCommand.NeedsGovernanceAsync(_db, nameof(MatrixTemplate), operations, ct))
            {
                var task = await GovernedCatalogCommand.PrepareAsync(_db, _tasks, RequiredAudit(), current, creation ? null : MatrixTemplateDefinition.From(before!), MatrixTemplateDefinition.From(after),
                    intent, operations, await DefinitionDependenciesAsync(current.Id, resolved.Value!, ct,
                        submissionKey.HasValue && ModelFieldDelta.TemplateLabelsOnly(intent)), "Guardar Plantilla de Matriz", reason, ct, submissionKey, requiredPermissions);
                return OperationResult<MatrixTemplateResponse>.Success((await GetDefinitionAsync(current.PublicId, ct))! with { GovernedTask = task });
            }
            var noticeBefore = creation ? null : await CatalogResponsibilityNotice.ReadAsync(_db, current, ct);
            await PersistDefinitionAsync(current, resolved.Value!, after, creation, ct, reason,
                requirements.EffectiveMode == OperationReasonMode.Required);
            await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, current, operations, ct,
                before: noticeBefore, beforeValues: before, afterValues: after);
            return OperationResult<MatrixTemplateResponse>.Success((await GetDefinitionAsync(current.PublicId, ct))!);
        }, cancellationToken);

    public Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var (task, snapshot, checkpoint) = await GovernedCatalogCommand.ReadAsync(_db, taskId, nameof(MatrixTemplate), DefinitionOperations, ct);
            if (checkpoint.Applied) return;
            await ApplyDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), task.PayloadJson, task.PublicId, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplyDefinitionAsync(ModelDefinitionApplication.FromRequest(request), request.PayloadJson, request.PublicId, null, ct);

    private async Task<string> ApplyDefinitionAsync(ModelDefinitionApplication change, string command, Guid operationId,
        GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        if (change.Request is not null && (change.Request.EntityType != nameof(MatrixTemplate)
            || payload.RootElement.GetProperty("jobType").GetString() != ExecutionQueueTypes.OperationalCatalogLifecycle
            || payload.RootElement.GetProperty("operationVariant").GetString() != "CatalogDefinition"
            || !DefinitionOperations.Contains(change.OperationType)))
            throw new InvalidOperationException("La solicitud no corresponde a la definición aprobada.");
        var current = await _db.MatrixTemplates.IgnoreQueryFilters().SingleAsync(x => x.Id == change.EntityId && !x.IsDeleted, ct);
        await _db.Entry(current).ReloadAsync(ct);
        var delta = change.Request is not null && ModelFieldDelta.Enabled(payload.RootElement);
        var templateParts = delta && ModelFieldDelta.HasTemplateParts(payload.RootElement);
        if (!delta) change.RequireVersion(current.RowVersion);
        var (version, intent) = GovernedModelUpdateIntent.Require<PutMatrixTemplateRequest>(
            change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement);
        var after = GovernedModelDefinitionJson.Read<MatrixTemplateDefinition>(change.AfterJson, "El cambio no conserva una definición aprobada válida.", GovernedCatalogCommand.Json).ToRequest(Convert.FromBase64String(change.Version));
        if (change.OperationType == ExecutionOperationTypes.Create)
        {
            if (!current.CreationPending || await _db.MatrixTemplateFields.AnyAsync(x => x.MatrixTemplateId == current.Id, ct))
                throw new InvalidOperationException("La Plantilla ya no conserva su reserva de alta sin Campos efectivos.");
            change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Create]);
        }
        else
        {
            change.RequireBaseVersion(version);
            var effectiveBefore = MatrixTemplateDefinition.From(PutMatrixTemplateRequest.From((await GetDefinitionAsync(current.PublicId, ct))!));
            if (delta)
                after = ModelFieldDelta.MergeProfile(change.BeforeJson, MatrixTemplateDefinition.From(after),
                    effectiveBefore, intent!, GovernedCatalogCommand.Json, nameof(MatrixTemplate), templateParts).ToRequest(current.RowVersion);
            else GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(effectiveBefore, GovernedCatalogCommand.Json), change.BeforeJson);
            change.RequireOperations(payload.RootElement, intent!.ChangedProperties.Count > 0 ? [ExecutionOperationTypes.UpdateAttributes] : []);
        }
        var resolved = await _boundary.ResolveTemplateWriteAsync(NormalizeDefinition(after.ToSaveRequest()), ct);
        if (resolved.Status != OperationStatus.Success) throw new ValidationException(resolved.Error);
        var preserveFields = templateParts && ModelFieldDelta.TemplateLabelsOnly(intent);
        GovernedModelUpdateIntent.RequireSameJson(await DefinitionDependenciesAsync(current.Id, resolved.Value!, ct, preserveFields), payload.RootElement.GetProperty("modelDefinitionJson").GetString()!);
        var reasonContext = OperationReasonContextStorage.ReadReused(command, operationId)
            ?? throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo.");
        var noticeBefore = current.CreationPending ? null : await CatalogResponsibilityNotice.ReadAsync(_db, current, ct);
        await PersistDefinitionAsync(current, resolved.Value!, after, current.CreationPending, ct,
            OperationReasonContextStorage.ReadReason(command), reasonContext.Required, reasonContext, preserveFields);
        if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
        await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, current, [change.OperationType], ct, change.JobId, noticeBefore, request: change.Request);
        return change.Request is null ? change.AfterJson : JsonSerializer.Serialize(
            MatrixTemplateDefinition.From(PutMatrixTemplateRequest.From((await GetDefinitionAsync(current.PublicId, ct))!)), GovernedCatalogCommand.Json);
    }

    public async Task<MatrixTemplateResponse?> GetDefinitionAsync(Guid id, CancellationToken ct = default)
    {
        var template = await _db.MatrixTemplates.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
        if (template is null) return null;
        await DecorateTemplateDeletionStateAsync([template], ct);
        var fields = await _db.MatrixTemplateFields.AsNoTracking().Where(x => x.MatrixTemplateId == template.Id).ToArrayAsync(ct);
        return (await _boundary.ToTemplateResponseAsync(template, ct)) with
        { CreationPending = template.CreationPending, Fields = fields.OrderBy(x => x.InternalName, StringComparer.Ordinal).Select(FieldDefinition).ToArray() };
    }

    public async Task<OperationResult<MatrixTemplateFieldResponse>> AddFieldAsync(Guid templateId, SaveMatrixTemplateFieldRequest field,
        CancellationToken cancellationToken = default)
    {
        if (field.MatrixTemplateId != templateId) return OperationResult<MatrixTemplateFieldResponse>.Validation("El Campo debe pertenecer a la Plantilla indicada en la ruta.");
        if (string.IsNullOrWhiteSpace(field.InternalName)) return OperationResult<MatrixTemplateFieldResponse>.Validation("El Campo necesita un nombre interno.");
        var current = await GetDefinitionAsync(templateId, cancellationToken);
        if (current is null) return OperationResult<MatrixTemplateFieldResponse>.NotFound();
        if (current.Fields.Any(x => string.Equals(x.InternalName, field.InternalName.Trim(), StringComparison.OrdinalIgnoreCase)))
            return OperationResult<MatrixTemplateFieldResponse>.Conflict("La Plantilla ya tiene un Campo con ese nombre interno.");
        var definition = new MatrixTemplateFieldDefinition(field.InternalName, field.DisplayName, field.FieldType, field.IsRequired, field.SortOrder, field.Description);
        var input = PutMatrixTemplateRequest.From(current).ToSaveRequest() with { Fields = current.Fields.Append(definition).ToArray(),
            OperationReason = field.OperationReason };
        var result = await SaveDefinitionAsync(templateId, input, Put(input, field.RowVersion), cancellationToken);
        if (result.Status == OperationStatus.Conflict) return OperationResult<MatrixTemplateFieldResponse>.Conflict(result.Error!);
        if (result.Status != OperationStatus.Success) return OperationResult<MatrixTemplateFieldResponse>.Validation(result.Error!);
        if (result.Value!.GovernedTask is { } task)
            return OperationResult<MatrixTemplateFieldResponse>.Success(new(templateId, definition.InternalName.Trim(), definition.DisplayName.Trim(), definition.FieldType.Trim(),
                definition.IsRequired, definition.SortOrder, definition.Description?.Trim() ?? "", default, null, null, null, null, null, false, [])
                { IsProposed = true, GovernedTask = task });
        var entityId = await _db.MatrixTemplates.Where(x => x.PublicId == templateId).Select(x => x.Id).SingleAsync(cancellationToken);
        var stored = await _db.MatrixTemplateFields.SingleAsync(x => x.MatrixTemplateId == entityId && x.InternalName == definition.InternalName.Trim(), cancellationToken);
        return OperationResult<MatrixTemplateFieldResponse>.Success(await _boundary.ToTemplateFieldResponseAsync(stored, cancellationToken));
    }

    private async Task PersistDefinitionAsync(MatrixTemplate current, MatrixTemplate incoming, PutMatrixTemplateRequest after,
        bool creation, CancellationToken ct, string? reason, bool required, OperationReasonContext? reasonContext = null, bool preserveFields = false)
    {
        var before = await GetDefinitionAsync(current.PublicId, ct);
        current.Code = incoming.Code; current.Name = incoming.Name; current.Description = incoming.Description; current.MatrixType = incoming.MatrixType;
        current.TechnicalPlatformId = incoming.TechnicalPlatformId; current.BusinessApplicationId = incoming.BusinessApplicationId; current.CreationPending = false;
        if (!preserveFields)
        {
            var existing = await _db.MatrixTemplateFields.Where(x => x.MatrixTemplateId == current.Id).ToArrayAsync(ct);
            foreach (var field in existing.Where(x => !after.Fields.Any(y => string.Equals(y.InternalName, x.InternalName, StringComparison.OrdinalIgnoreCase)))) { field.IsDeleted = true; field.DeletedAt = DateTimeOffset.UtcNow; }
            foreach (var definition in after.Fields)
            {
                var field = existing.SingleOrDefault(x => string.Equals(x.InternalName, definition.InternalName, StringComparison.OrdinalIgnoreCase));
                if (field is null) { field = new MatrixTemplateField { MatrixTemplateId = current.Id, InternalName = definition.InternalName }; _db.MatrixTemplateFields.Add(field); }
                field.InternalName = definition.InternalName;
                field.DisplayName = definition.DisplayName; field.FieldType = definition.FieldType; field.IsRequired = definition.IsRequired;
                field.SortOrder = definition.SortOrder; field.Description = definition.Description;
            }
        }
        current.UpdatedAt = DateTimeOffset.UtcNow; await _db.SaveChangesAsync(ct);
        var comparableBefore = PutMatrixTemplateRequest.From(before!);
        var auditContext = new { UpdateIntent = creation ? null : PartialUpdateContract<PutMatrixTemplateRequest>.Describe(comparableBefore, after, GovernedCatalogCommand.Json), BaseRowVersion = Convert.ToBase64String(after.RowVersion) };
        if (reasonContext is null)
            await RequiredAudit().WriteCapturedChangeAsync(creation ? "Create" : "Update", nameof(MatrixTemplate), current.PublicId,
                before: creation ? null : comparableBefore, after, auditContext, justification: reason ?? string.Empty, required: required, cancellationToken: ct);
        else
            await RequiredAudit().WriteOperationChangeAsync(creation ? "Create" : "Update", nameof(MatrixTemplate), current.PublicId,
                before: creation ? null : comparableBefore, after, auditContext, reason ?? string.Empty, reasonContext, ct);
    }

    private async Task<string> DefinitionDependenciesAsync(long id, MatrixTemplate target, CancellationToken ct, bool preserveFields = false)
    {
        var fields = await _db.MatrixTemplateFields.AsNoTracking().IgnoreQueryFilters().Where(x => !preserveFields && x.MatrixTemplateId == id).OrderBy(x => x.Id)
            .Select(x => new { x.Id, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted }).ToArrayAsync(ct);
        var platforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == target.TechnicalPlatformId)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.CreationPending }).ToArrayAsync(ct);
        var applications = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Where(x => x.Id == target.BusinessApplicationId)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.CreationPending }).ToArrayAsync(ct);
        return JsonSerializer.Serialize(new { Fields = fields, Platforms = platforms, Applications = applications }, GovernedCatalogCommand.Json);
    }

    private static SaveMatrixTemplateRequest NormalizeDefinition(SaveMatrixTemplateRequest input)
    {
        if (string.IsNullOrWhiteSpace(input.Code) || string.IsNullOrWhiteSpace(input.Name) || string.IsNullOrWhiteSpace(input.MatrixType) || input.Fields is null || input.Fields.Any(x => x is null))
            throw new ValidationException("La Plantilla necesita Código, Nombre, Tipo y selección completa de Campos.");
        if (input.Name.Trim().Length > 200)
            throw new ValidationException("El nombre de la Plantilla admite hasta 200 caracteres.");
        var fields = input.Fields.Select(x => new MatrixTemplateFieldDefinition(x.InternalName?.Trim() ?? "", x.DisplayName?.Trim() ?? "",
            x.FieldType?.Trim() ?? "", x.IsRequired, x.SortOrder, x.Description?.Trim() ?? "")).OrderBy(x => x.InternalName, StringComparer.Ordinal).ToArray();
        if (fields.Any(x => x.InternalName.Length == 0 || x.DisplayName.Length == 0 || x.FieldType.Length == 0)
            || fields.Select(x => x.InternalName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != fields.Length)
            throw new ValidationException("Los Campos necesitan nombre interno único, nombre visible y tipo.");
        if (fields.Any(x => x.DisplayName.Length > 200))
            throw new ValidationException("El nombre visible de cada Campo admite hasta 200 caracteres.");
        return input with { Code = input.Code.Trim(), Name = input.Name.Trim(), Description = input.Description?.Trim() ?? "", MatrixType = input.MatrixType.Trim(), Fields = fields };
    }
    private static PutMatrixTemplateRequest Put(SaveMatrixTemplateRequest value, byte[] version) => new()
    { Code = value.Code, Name = value.Name, Description = value.Description, MatrixType = value.MatrixType,
        TechnicalPlatformId = value.TechnicalPlatformId, BusinessApplicationId = value.BusinessApplicationId, Fields = value.Fields,
        RowVersion = version.ToArray(), OperationReason = value.OperationReason };
    private static MatrixTemplateFieldDefinition FieldDefinition(MatrixTemplateField field) => new(field.InternalName, field.DisplayName, field.FieldType, field.IsRequired, field.SortOrder, field.Description);
    private SATAxis.Application.Abstractions.IAuditWriter RequiredAudit() => _audit ?? throw new InvalidOperationException("La auditoría de la Plantilla no está disponible.");
}
