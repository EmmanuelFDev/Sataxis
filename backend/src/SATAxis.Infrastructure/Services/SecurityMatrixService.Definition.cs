using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Matrices;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class SecurityMatrixService
{
    public Task<OperationResult<SecurityMatrixResponse>> CreateDefinitionAsync(SaveSecurityMatrixRequest request,
        CancellationToken cancellationToken = default) => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? CreateLocalDefinitionAsync(request, key, cancellationToken)
            : SataxisEfTransaction.ExecuteAsync(_db, async ct =>
    {
        await CatalogResourcePermissions.RequireAsync(_permissions, nameof(SecurityMatrix), [ExecutionOperationTypes.Create], ct);
        var resolved = await _boundary.ResolveMatrixWriteAsync(request, ct);
        if (resolved.Status != OperationStatus.Success) return OperationResult<SecurityMatrixResponse>.NotFound(resolved.Error);
        var matrix = await new CrudService<SecurityMatrix>(_db, _audit).CreateAsync(resolved.Value!, ct);
        await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, matrix, [ExecutionOperationTypes.Create], ct);
        return OperationResult<SecurityMatrixResponse>.Success(await _boundary.ToMatrixResponseAsync(matrix, ct));
    }, cancellationToken, IsolationLevel.Serializable);

    internal async Task<OperationResult<SecurityMatrixResponse>> CreateLocalDefinitionAsync(
        SaveSecurityMatrixRequest request, Guid key, CancellationToken token)
    {
        var result = await GovernedCatalogCommand.ExecuteAsync<SecurityMatrixResponse>(_db, async ct =>
        {
            var permissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(SecurityMatrix), [ExecutionOperationTypes.Create], ct);
            var resolved = await _boundary.ResolveMatrixWriteAsync(request, ct);
            if (resolved.Status == OperationStatus.NotFound) return OperationResult<SecurityMatrixResponse>.NotFound(resolved.Error);
            if (resolved.Status != OperationStatus.Success) throw new ValidationException(resolved.Error);
            var proposed = resolved.Value!;
            var current = await _db.SecurityMatrices.IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => !x.IsDeleted && x.Code == proposed.Code, ct);
            if (current is not null)
            {
                if (!current.CreationPending || current.MatrixGroupId != proposed.MatrixGroupId)
                    return OperationResult<SecurityMatrixResponse>.Conflict("Ya existe una Matriz con ese código.");
                if (await HasLocalProposalAsync(current.Id, ct))
                    return OperationResult<SecurityMatrixResponse>.Conflict("La Matriz tiene un alta pendiente.");
                await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(SecurityMatrix), current.Id, ct);
            }
            else
            {
                current = new SecurityMatrix { MatrixGroupId = proposed.MatrixGroupId, Code = proposed.Code,
                    Name = proposed.Name, MatrixType = proposed.MatrixType, CreationPending = true };
                _db.SecurityMatrices.Add(current);
                await _db.SaveChangesAsync(ct);
            }
            var after = Put(request, current.RowVersion);
            ConsoleUpdateExecution.Validate(after, current.RowVersion);
            var task = await GovernedCatalogCommand.PrepareAsync(_db, RequireTaskService(), _audit, current,
                null, SecurityMatrixDefinition.From(after), null, [ExecutionOperationTypes.Create],
                await DefinitionDependenciesAsync(current, proposed, ct), "Crear Matriz de Seguridad", request.OperationReason, ct, key, permissions);
            var response = await _boundary.ToMatrixResponseAsync(current, ct);
            return OperationResult<SecurityMatrixResponse>.Success(response with { GovernedTask = task });
        }, token);
        return await CompleteLocalDefinitionAsync(result, token);
    }

    private Task<bool> HasLocalProposalAsync(long id, CancellationToken ct)
        => ModelChangeAdmissionGuard.OpenRequests(_db).AnyAsync(x => x.EntityType == nameof(SecurityMatrix) && x.EntityId == id, ct);

    public Task<OperationResult<SecurityMatrixResponse>> UpdateDefinitionAsync(Guid id, PutSecurityMatrixRequest request,
        CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalDefinitionAsync(id, request, key, cancellationToken)
            : SaveDefinitionCoreAsync(id, request, null, cancellationToken);

    internal async Task<OperationResult<SecurityMatrixResponse>> SaveLocalDefinitionAsync(Guid id, PutSecurityMatrixRequest request, Guid key, CancellationToken token)
    {
        var result = await SaveDefinitionCoreAsync(id, request, key, token);
        return await CompleteLocalDefinitionAsync(result, token);
    }

    private async Task<OperationResult<SecurityMatrixResponse>> CompleteLocalDefinitionAsync(
        OperationResult<SecurityMatrixResponse> result, CancellationToken token)
    {
        if (result.Value?.GovernedTask is not { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task) return result;
        var applied = await GovernedCatalogCommand.ApplyAcceptedAsync(_db, RequireTaskService(), task, ApplyLocalDefinitionAsync, token);
        var current = await _boundary.ToMatrixResponseAsync(await _db.SecurityMatrices.IgnoreQueryFilters().AsNoTracking()
            .SingleAsync(x => x.PublicId == result.Value.Id && !x.IsDeleted, token), token);
        return OperationResult<SecurityMatrixResponse>.Success(current with { GovernedTask = applied });
    }

    private Task<OperationResult<SecurityMatrixResponse>> SaveDefinitionCoreAsync(Guid id, PutSecurityMatrixRequest request, Guid? submissionKey, CancellationToken cancellationToken)
        => GovernedCatalogCommand.ExecuteAsync(_db, async ct =>
    {
        var current = await _db.SecurityMatrices.SingleOrDefaultAsync(x => x.PublicId == id, ct);
        if (current is null) return OperationResult<SecurityMatrixResponse>.NotFound();
        await _db.Entry(current).ReloadAsync(ct); ConsoleUpdateExecution.Validate(request, current.RowVersion);
        if (await HasLocalProposalAsync(current.Id, ct)
            || await GovernedCatalogCommand.PendingAsync(_db, nameof(SecurityMatrix), current.Id, ct))
            return OperationResult<SecurityMatrixResponse>.Conflict("La Matriz tiene un cambio pendiente.");
        await EnsureMatrixHasNoCertificationLockAsync(id, ct);
        var before = await _boundary.ToMatrixResponseAsync(current, ct);
        var input = request.ToSaveRequest(before.MatrixGroupId);
        var resolved = await _boundary.ResolveMatrixWriteAsync(input, ct);
        if (resolved.Status == OperationStatus.NotFound) return OperationResult<SecurityMatrixResponse>.NotFound(resolved.Error);
        if (resolved.Status != OperationStatus.Success) throw new ValidationException(resolved.Error);
        var after = Put(input, current.RowVersion);
        var intent = PartialUpdateContract<PutSecurityMatrixRequest>.Describe(PutSecurityMatrixRequest.From(before), after,
            GovernedCatalogCommand.Json, request.RequestedProperties);
        if (intent.ChangedProperties.Count == 0) return OperationResult<SecurityMatrixResponse>.Success(before);
        var permissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(SecurityMatrix), [ExecutionOperationTypes.UpdateAttributes], ct);
        await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(SecurityMatrix), current.Id, ct);
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
            [new ModelChangePolicyScope(nameof(SecurityMatrix), ExecutionOperationTypes.UpdateAttributes)], false, ct);
        var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode);
        var noticeBefore = await CatalogResponsibilityNotice.ReadAsync(_db, current, ct);
        var version = current.CurrentVersionId.HasValue
            ? await _db.SecurityMatrixVersions.SingleAsync(x => x.Id == current.CurrentVersionId && x.SecurityMatrixId == current.Id, ct) : null;
        var draft = version is not null && version.Status is not (SecurityMatrixVersionStatuses.Published or SecurityMatrixVersionStatuses.Archived);
        if (submissionKey.HasValue)
        {
            var proposal = await GovernedCatalogCommand.PrepareAsync(_db, RequireTaskService(), _audit, current,
                SecurityMatrixDefinition.From(PutSecurityMatrixRequest.From(before)), SecurityMatrixDefinition.From(after),
                intent, [ExecutionOperationTypes.UpdateAttributes], await DefinitionDependenciesAsync(current, resolved.Value!, ct),
                draft || !current.PublishedVersionId.HasValue ? "Modificar borrador de Matriz de Seguridad" : "Modificar definición efectiva de Matriz de Seguridad",
                reason, ct, submissionKey, permissions);
            return OperationResult<SecurityMatrixResponse>.Success(before with { GovernedTask = proposal });
        }
        if (draft || !current.PublishedVersionId.HasValue)
        {
            if (draft) version!.DefinitionJson = JsonSerializer.Serialize(SecurityMatrixHeaderDefinition.From(input), GovernedCatalogCommand.Json);
            if (!current.PublishedVersionId.HasValue) SecurityMatrixDefinitionProjection.Apply(current, resolved.Value!);
            current.UpdatedAt = DateTimeOffset.UtcNow; await _db.SaveChangesAsync(ct);
            await AuditDefinitionAsync(current, before, after, intent, draft, ct, reason,
                requirements.EffectiveMode == OperationReasonMode.Required);
            await FormalCatalogNotice.CaptureAsync(_db, current, [ExecutionOperationTypes.UpdateAttributes], [], ct,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore,
                    await CatalogResponsibilityNotice.ReadAsync(_db, current, ct), ct), beforeValues: before, afterValues: after,
                appliedActionLabel: draft ? "Actualización del borrador de Matriz; la versión publicada conserva su definición" : null,
                factTitle: draft ? "Borrador de la " + SATAxis.Application.Notifications.NotificationEventTitles.Named("Matriz de Seguridad", current.Name) + " actualizado" : null);
            return OperationResult<SecurityMatrixResponse>.Success(await _boundary.ToMatrixResponseAsync(current, ct));
        }
        if (await GovernedCatalogCommand.NeedsGovernanceAsync(_db, nameof(SecurityMatrix), [ExecutionOperationTypes.UpdateAttributes], ct))
        {
            var task = await GovernedCatalogCommand.PrepareAsync(_db, RequireTaskService(), _audit, current,
                SecurityMatrixDefinition.From(PutSecurityMatrixRequest.From(before)), SecurityMatrixDefinition.From(after), intent, [ExecutionOperationTypes.UpdateAttributes],
                await DefinitionDependenciesAsync(current, resolved.Value!, ct), "Modificar definición efectiva de Matriz de Seguridad", reason, ct, submissionKey, permissions);
            return OperationResult<SecurityMatrixResponse>.Success(before with { GovernedTask = task });
        }
        SecurityMatrixDefinitionProjection.Apply(current, resolved.Value!); current.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct); await AuditDefinitionAsync(current, before, after, intent, false, ct, reason,
            requirements.EffectiveMode == OperationReasonMode.Required);
        await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, current, [ExecutionOperationTypes.UpdateAttributes], ct,
            before: noticeBefore, beforeValues: before, afterValues: after);
        return OperationResult<SecurityMatrixResponse>.Success(await _boundary.ToMatrixResponseAsync(current, ct));
    }, cancellationToken);

    public Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var (task, snapshot, checkpoint) = await GovernedCatalogCommand.ReadAsync(_db, taskId, nameof(SecurityMatrix), [ExecutionOperationTypes.UpdateAttributes], ct);
            if (checkpoint.Applied) return;
            await ApplyDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), task.PayloadJson, task.PublicId, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplyDefinitionAsync(ModelDefinitionApplication.FromRequest(request), request.PayloadJson, request.PublicId, null, ct);

    private async Task<string> ApplyDefinitionAsync(ModelDefinitionApplication change, string command, Guid operationId,
        GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        if (change.Request is not null && (change.Request.EntityType != nameof(SecurityMatrix)
            || payload.RootElement.GetProperty("jobType").GetString() != ExecutionQueueTypes.OperationalCatalogLifecycle
            || payload.RootElement.GetProperty("operationVariant").GetString() != "CatalogDefinition"
            || change.OperationType is not (ExecutionOperationTypes.UpdateAttributes or ExecutionOperationTypes.Create)))
            throw new InvalidOperationException("La solicitud no corresponde a la definición aprobada.");
        var current = await _db.SecurityMatrices.IgnoreQueryFilters().SingleAsync(x => x.Id == change.EntityId && !x.IsDeleted, ct);
        await _db.Entry(current).ReloadAsync(ct); change.RequireVersion(current.RowVersion);
        var (version, intent) = GovernedModelUpdateIntent.Require<PutSecurityMatrixRequest>(
            change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement);
        var creation = change.OperationType == ExecutionOperationTypes.Create;
        if (creation != current.CreationPending || creation && (current.CurrentVersionId.HasValue || current.PublishedVersionId.HasValue))
            throw new InvalidOperationException("La reserva de la Matriz no coincide con la operación aprobada.");
        change.RequireOperations(payload.RootElement, [change.OperationType]);
        var before = await _boundary.ToMatrixResponseAsync(current, ct);
        if (!creation)
        {
            change.RequireBaseVersion(version);
            GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(
                SecurityMatrixDefinition.From(PutSecurityMatrixRequest.From(before)), GovernedCatalogCommand.Json), change.BeforeJson);
        }
        var after = GovernedModelDefinitionJson.Read<SecurityMatrixDefinition>(change.AfterJson, "El cambio no conserva una definición aprobada válida.", GovernedCatalogCommand.Json).ToRequest(Convert.FromBase64String(change.Version));
        ConsoleUpdateExecution.Validate(after, current.RowVersion);
        var resolved = await _boundary.ResolveMatrixWriteAsync(after.ToSaveRequest(before.MatrixGroupId), ct);
        if (resolved.Status != OperationStatus.Success) throw new ValidationException(resolved.Error);
        GovernedModelUpdateIntent.RequireSameJson(await DefinitionDependenciesAsync(current, resolved.Value!, ct), payload.RootElement.GetProperty("modelDefinitionJson").GetString()!);
        await EnsureMatrixHasNoCertificationLockAsync(current.PublicId, ct);
        var noticeBefore = creation ? null : await CatalogResponsibilityNotice.ReadAsync(_db, current, ct);
        var draft = before.EditingDraft;
        if (draft)
        {
            var target = await _db.SecurityMatrixVersions.SingleAsync(x => x.Id == current.CurrentVersionId
                && x.SecurityMatrixId == current.Id, ct);
            await _db.Entry(target).ReloadAsync(ct);
            if (target.Status is SecurityMatrixVersionStatuses.Published or SecurityMatrixVersionStatuses.Archived)
                throw new ResourceVersionConflictException("La versión de la Matriz ya no es editable.");
            target.DefinitionJson = JsonSerializer.Serialize(SecurityMatrixHeaderDefinition.From(after.ToSaveRequest(before.MatrixGroupId)),
                GovernedCatalogCommand.Json);
        }
        if (!draft || !current.PublishedVersionId.HasValue) SecurityMatrixDefinitionProjection.Apply(current, resolved.Value!);
        current.CreationPending = false;
        current.UpdatedAt = DateTimeOffset.UtcNow;
        var reasonContext = OperationReasonContextStorage.ReadReused(command, operationId)
            ?? throw new InvalidOperationException("La solicitud no conserva la procedencia del Motivo.");
        await _db.SaveChangesAsync(ct);
        if (creation)
            await _audit.WriteOperationChangeAsync("Create", nameof(SecurityMatrix), current.PublicId, null, after,
                new { TaskId = operationId }, OperationReasonContextStorage.ReadReason(command), reasonContext, ct);
        else
            await AuditDefinitionAsync(current, before, after, intent!, draft, ct,
                OperationReasonContextStorage.ReadReason(command), reasonContext.Required, reasonContext);
        if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
        if (draft)
            await FormalCatalogNotice.CaptureAsync(_db, current, [change.OperationType], [], ct, change.JobId,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore,
                    await CatalogResponsibilityNotice.ReadAsync(_db, current, ct), ct), beforeValues: noticeBefore?.PublicValues,
                appliedActionLabel: "Actualización del borrador de Matriz. La versión publicada conserva su definición.",
                factTitle: "Borrador de la " + SATAxis.Application.Notifications.NotificationEventTitles.Named("Matriz de Seguridad", current.Name)
                    + " actualizado", request: change.Request);
        else
            await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, current, [change.OperationType], ct, change.JobId,
                noticeBefore, request: change.Request);
        return change.Request is null ? change.AfterJson : JsonSerializer.Serialize(
            SecurityMatrixDefinition.From(PutSecurityMatrixRequest.From(await _boundary.ToMatrixResponseAsync(current, ct))), GovernedCatalogCommand.Json);
    }

    private Task AuditDefinitionAsync(SecurityMatrix matrix, SecurityMatrixResponse before, PutSecurityMatrixRequest after,
        UpdateIntent intent, bool draft, CancellationToken ct, string? reason, bool required,
        OperationReasonContext? reasonContext = null)
    {
        var comparableBefore = PutSecurityMatrixRequest.From(before);
        var auditContext = new { UpdateIntent = intent, BaseRowVersion = Convert.ToBase64String(after.RowVersion), Draft = draft };
        var action = draft ? "UpdateMatrixDraft" : "Update";
        var message = draft ? "Se actualizó la cabecera del borrador sin modificar la definición publicada." : "Se actualizó la definición efectiva de la Matriz.";
        return reasonContext is null
            ? _audit.WriteCapturedChangeAsync(action, nameof(SecurityMatrix), matrix.PublicId,
                comparableBefore, after, auditContext, justification: reason ?? string.Empty, required: required,
                cancellationToken: ct, message: message)
            : _audit.WriteOperationChangeAsync(action, nameof(SecurityMatrix), matrix.PublicId,
                comparableBefore, after, auditContext, reason ?? string.Empty, reasonContext, ct, message: message);
    }

    private async Task<string> DefinitionDependenciesAsync(SecurityMatrix matrix, SecurityMatrix incoming, CancellationToken ct)
    {
        var versions = await _db.SecurityMatrixVersions.IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.Id == matrix.CurrentVersionId || x.Id == matrix.PublishedVersionId).OrderBy(x => x.Id)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.Status, x.IsDeleted }).ToArrayAsync(ct);
        async Task<string> Version<T>(long? id) where T : SATAxis.Domain.Common.PublicEntity => id.HasValue
            ? await _db.Set<T>().AsNoTracking().Where(x => x.Id == id.Value).Select(x => Convert.ToBase64String(x.RowVersion)).SingleAsync(ct) : "";
        return JsonSerializer.Serialize(new { Versions = versions,
            Group = await Version<MatrixGroup>(matrix.MatrixGroupId), Platform = await Version<TechnicalPlatform>(incoming.TechnicalPlatformId),
            Application = await Version<BusinessApplication>(incoming.BusinessApplicationId), Unit = await Version<OrganizationUnit>(incoming.OrganizationUnitId),
            Owner = await Version<Person>(incoming.OwnerPersonId) }, GovernedCatalogCommand.Json);
    }

    private static PutSecurityMatrixRequest Put(SaveSecurityMatrixRequest input, byte[] rowVersion) => new()
    {
        Code = input.Code, Name = input.Name, Description = input.Description, MatrixType = input.MatrixType,
        TechnicalPlatformId = input.TechnicalPlatformId, BusinessApplicationId = input.BusinessApplicationId,
        OrganizationUnitId = input.OrganizationUnitId, OwnerPersonId = input.OwnerPersonId, EffectiveFrom = input.EffectiveFrom,
        EffectiveTo = input.EffectiveTo, Notes = input.Notes, RowVersion = rowVersion.ToArray()
    };
}
