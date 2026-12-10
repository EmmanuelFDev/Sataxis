using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class SoDRuleLifecycleService
{
    private static readonly string[] DefinitionOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes,
        ExecutionOperationTypes.Activate, ExecutionOperationTypes.Deactivate];
    private AccessCatalogPublicBoundaryService Boundary => new(_db);

    public Task<OperationResult<SoDRuleResponse>> SaveDefinitionAsync(Guid? id, SaveSoDRuleRequest input,
        PutSoDRuleRequest? request = null, CancellationToken cancellationToken = default)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalDefinitionAsync(id, input, request, key, cancellationToken)
            : SaveDefinitionCoreAsync(id, input, request, null, cancellationToken);

    internal async Task<OperationResult<SoDRuleResponse>> SaveLocalDefinitionAsync(Guid? id, SaveSoDRuleRequest input, PutSoDRuleRequest? request, Guid key, CancellationToken token)
    {
        var result = await SaveDefinitionCoreAsync(id, input, request, key, token);
        if (result.Value?.GovernedTask is not { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task) return result;
        var applied = await GovernedCatalogCommand.ApplyAcceptedAsync(_db, _tasks, task, ApplyLocalDefinitionAsync, token);
        var current = await GetDefinitionAsync(result.Value.Id, token)
            ?? throw new InvalidOperationException("No se encontró la definición registrada.");
        return OperationResult<SoDRuleResponse>.Success(current with { GovernedTask = applied });
    }

    private Task<OperationResult<SoDRuleResponse>> SaveDefinitionCoreAsync(Guid? id, SaveSoDRuleRequest input, PutSoDRuleRequest? request, Guid? submissionKey, CancellationToken cancellationToken)
        => GovernedCatalogCommand.ExecuteAsync(_db, async ct =>
        {
            var current = id.HasValue ? await _db.SoDRules.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct) : null;
            if (id.HasValue && current is null) return OperationResult<SoDRuleResponse>.NotFound();
            if (current is not null)
            {
                await _db.Entry(current).ReloadAsync(ct); ConsoleUpdateExecution.Validate(request!, current.RowVersion);
                if (await GovernedCatalogCommand.PendingAsync(_db, nameof(SoDRule), current.Id, ct))
                    return OperationResult<SoDRuleResponse>.Conflict("La regla SoD tiene un cambio pendiente.");
            }
            var before = current is null ? null : PutSoDRuleRequest.From(await Boundary.ToResponseAsync(current, ct));
            var resolved = await Boundary.ResolveAsync(input, ct);
            if (resolved.Status == OperationStatus.NotFound) return OperationResult<SoDRuleResponse>.NotFound(resolved.Error);
            if (resolved.Status != OperationStatus.Success) throw new ValidationException(resolved.Error);
            var incoming = resolved.Value!;
            if (current is not null) incoming.SuggestedBySecurityMatrixVersionId = current.SuggestedBySecurityMatrixVersionId;
            var after = Copy(PutSoDRuleRequest.From(await Boundary.ToResponseAsync(incoming, ct)), current?.RowVersion ?? new byte[8]);
            Validator.ValidateObject(after, new ValidationContext(after), true);
            var normalized = await Boundary.ResolveAsync(after.ToSaveRequest(), ct);
            if (normalized.Status != OperationStatus.Success) throw new ValidationException(normalized.Error);
            normalized.Value!.SuggestedBySecurityMatrixVersionId = incoming.SuggestedBySecurityMatrixVersionId;
            incoming = normalized.Value;
            after = PutSoDRuleRequest.From(await Boundary.ToResponseAsync(incoming, ct));
            after = Copy(after, current?.RowVersion ?? []);
            if (await Boundary.ValidateSoDRuleScopeAsync(incoming, ct) is not null)
                throw new ValidationException("Los dos accesos deben existir y pertenecer al ámbito indicado por la regla SoD.");
            if (await _db.SoDRules.IgnoreQueryFilters().AnyAsync(x => x.Code == after.Code && (!id.HasValue || x.PublicId != id.Value), ct))
                return OperationResult<SoDRuleResponse>.Conflict("Ya existe o existió una regla SoD con ese Código.");
            var creation = current is null || current.CreationPending;
            var intent = creation ? null : PartialUpdateContract<PutSoDRuleRequest>.Describe(before!, after, GovernedCatalogCommand.Json, request!.RequestedProperties);
            if (current is not null) await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(SoDRule), current.Id, ct, intent);
            IReadOnlyList<string> operations = creation ? [ExecutionOperationTypes.Create] : Operations(intent!, after);
            if (operations.Count == 0) return OperationResult<SoDRuleResponse>.Success(await Boundary.ToResponseAsync(current!, ct));
            var permissionOperations = creation && after.Status == "Active"
                ? operations.Append(ExecutionOperationTypes.Activate) : operations;
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(SoDRule), permissionOperations, ct);
            if (current is null)
            {
                current = incoming; current.Status = "Inactive"; current.CreationPending = true;
                _db.SoDRules.Add(current); await _db.SaveChangesAsync(ct); after = Copy(after, current.RowVersion);
            }
            if (submissionKey.HasValue || await GovernedCatalogCommand.NeedsGovernanceAsync(_db, nameof(SoDRule), operations, ct))
            {
                var task = await GovernedCatalogCommand.PrepareAsync(_db, _tasks, RequiredAudit(), current, creation ? null : SoDRuleDefinition.From(before!), SoDRuleDefinition.From(after),
                    intent, operations, await DefinitionDependenciesAsync(incoming, ct), "Guardar regla SoD", request?.OperationReason ?? input.OperationReason, ct, submissionKey, requiredPermissions);
                return OperationResult<SoDRuleResponse>.Success((await GetDefinitionAsync(current.PublicId, ct))! with { GovernedTask = task });
            }
            var noticeBefore = creation ? null : await CatalogResponsibilityNotice.ReadAsync(_db, current, ct);
            await PersistDefinitionAsync(current, after, creation, ct);
            await FormalCatalogNotice.CaptureAsync(_db, current, operations, [], ct,
                contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore,
                    await CatalogResponsibilityNotice.ReadAsync(_db, current, ct), ct), beforeValues: before, afterValues: after);
            return OperationResult<SoDRuleResponse>.Success((await GetDefinitionAsync(current.PublicId, ct))!);
        }, cancellationToken);

    public Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var (task, snapshot, checkpoint) = await GovernedCatalogCommand.ReadAsync(_db, taskId, nameof(SoDRule), DefinitionOperations, ct);
            if (checkpoint.Applied) return;
            await ApplyDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), task.PayloadJson, task.PublicId, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplyDefinitionAsync(ModelDefinitionApplication.FromRequest(request), request.PayloadJson, request.PublicId, null, ct);

    private async Task<string> ApplyDefinitionAsync(ModelDefinitionApplication change, string command, Guid operationId,
        GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        if (change.Request is not null && (change.Request.EntityType != nameof(SoDRule)
            || payload.RootElement.GetProperty("jobType").GetString() != ExecutionQueueTypes.OperationalCatalogLifecycle
            || payload.RootElement.GetProperty("operationVariant").GetString() != "CatalogDefinition"
            || !DefinitionOperations.Contains(change.OperationType)))
            throw new InvalidOperationException("La solicitud no corresponde a la definición aprobada.");
        var current = await _db.SoDRules.IgnoreQueryFilters().SingleAsync(x => x.Id == change.EntityId && !x.IsDeleted, ct);
        await _db.Entry(current).ReloadAsync(ct);
        var delta = change.Request is not null && ModelFieldDelta.Enabled(payload.RootElement);
        if (!delta) change.RequireVersion(current.RowVersion);
        var (version, intent) = GovernedModelUpdateIntent.Require<PutSoDRuleRequest>(
            change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement);
        var after = GovernedModelDefinitionJson.Read<SoDRuleDefinition>(change.AfterJson, "El cambio no conserva una definición aprobada válida.", GovernedCatalogCommand.Json).ToRequest(Convert.FromBase64String(change.Version));
        Validator.ValidateObject(after, new ValidationContext(after), true);
        if (change.OperationType == ExecutionOperationTypes.Create)
        {
            if (!current.CreationPending || current.Status != "Inactive") throw new InvalidOperationException("La regla SoD ya no conserva su reserva inactiva.");
            change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Create]);
        }
        else
        {
            change.RequireBaseVersion(version);
            var effectiveBefore = SoDRuleDefinition.From(PutSoDRuleRequest.From(await Boundary.ToResponseAsync(current, ct)));
            if (delta)
                after = ModelFieldDelta.MergeProfile(change.BeforeJson, SoDRuleDefinition.From(after),
                    effectiveBefore, intent!, GovernedCatalogCommand.Json, nameof(SoDRule)).ToRequest(current.RowVersion);
            else GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(effectiveBefore, GovernedCatalogCommand.Json), change.BeforeJson);
            change.RequireOperations(payload.RootElement, Operations(intent!, after));
        }
        var resolved = await Boundary.ResolveAsync(after.ToSaveRequest(), ct);
        if (resolved.Status != OperationStatus.Success) throw new ValidationException(resolved.Error);
        if (await Boundary.ValidateSoDRuleScopeAsync(resolved.Value!, ct) is not null)
            throw new ValidationException("La regla SoD ya no conserva un ámbito válido.");
        GovernedModelUpdateIntent.RequireSameJson(await DefinitionDependenciesAsync(resolved.Value!, ct), payload.RootElement.GetProperty("modelDefinitionJson").GetString()!);
        var noticeBefore = current.CreationPending ? null : await CatalogResponsibilityNotice.ReadAsync(_db, current, ct);
        await PersistDefinitionAsync(current, after, current.CreationPending, ct);
        if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
        await FormalCatalogNotice.CaptureAsync(_db, current,
            change.OperationType == ExecutionOperationTypes.Create ? [ExecutionOperationTypes.Create] : Operations(intent!, after), [], ct, change.JobId,
            contextualRecipients: await CatalogResponsibilityNotice.RecipientsAsync(_db, noticeBefore, await CatalogResponsibilityNotice.ReadAsync(_db, current, ct), ct), beforeValues: noticeBefore?.PublicValues, request: change.Request);
        return change.Request is null ? change.AfterJson : JsonSerializer.Serialize(
            SoDRuleDefinition.From(PutSoDRuleRequest.From(await Boundary.ToResponseAsync(current, ct))), GovernedCatalogCommand.Json);
    }

    public async Task<SoDRuleResponse?> GetDefinitionAsync(Guid id, CancellationToken ct = default)
    {
        var current = await _db.SoDRules.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
        return current is null ? null : (await Boundary.ToResponseAsync(current, ct)) with { CreationPending = current.CreationPending };
    }

    private async Task PersistDefinitionAsync(SoDRule current, PutSoDRuleRequest after, bool creation, CancellationToken ct)
    {
        var before = await Boundary.ToResponseAsync(current, ct);
        var result = await Boundary.ResolveAsync(after.ToSaveRequest(), ct);
        if (result.Status != OperationStatus.Success) throw new ValidationException(result.Error);
        var value = result.Value!;
        current.Code = value.Code; current.Name = value.Name; current.Description = value.Description;
        current.TechnicalPlatformId = value.TechnicalPlatformId; current.BusinessApplicationId = value.BusinessApplicationId;
        current.FirstTechnicalRoleId = value.FirstTechnicalRoleId; current.SecondTechnicalRoleId = value.SecondTechnicalRoleId;
        current.FirstTechnicalPermissionId = value.FirstTechnicalPermissionId; current.SecondTechnicalPermissionId = value.SecondTechnicalPermissionId;
        current.IncompatibilityType = value.IncompatibilityType; current.DefinitionSource = value.DefinitionSource; current.Severity = value.Severity;
        current.RequiresAccessException = value.RequiresAccessException; current.ValidFrom = value.ValidFrom; current.ValidTo = value.ValidTo; current.Status = value.Status;
        current.CreationPending = false; await _db.SaveChangesAsync(ct);
        var auditBefore = PutSoDRuleRequest.From(before);
        await RequiredAudit().WriteChangeAsync(creation ? "Create" : "Update", nameof(SoDRule), current.PublicId,
            before: creation ? null : auditBefore, after,
            context: new { UpdateIntent = creation ? null : PartialUpdateContract<PutSoDRuleRequest>.Describe(auditBefore, after, GovernedCatalogCommand.Json), BaseRowVersion = Convert.ToBase64String(after.RowVersion) }, cancellationToken: ct,
            message: "Se aplicó la definición de la regla SoD; las evaluaciones siguientes usarán su vigencia y las violaciones históricas se conservan.");
    }

    private async Task<string> DefinitionDependenciesAsync(SoDRule value, CancellationToken ct)
    {
        var roleIds = new[] { value.FirstTechnicalRoleId, value.SecondTechnicalRoleId };
        var permissionIds = new[] { value.FirstTechnicalPermissionId, value.SecondTechnicalPermissionId };
        var roles = await _db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking().Where(x => roleIds.Contains(x.Id)).OrderBy(x => x.Id)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.Status }).ToArrayAsync(ct);
        var permissions = await _db.TechnicalPermissions.IgnoreQueryFilters().AsNoTracking().Where(x => permissionIds.Contains(x.Id)).OrderBy(x => x.Id)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.Status }).ToArrayAsync(ct);
        var applications = await _db.BusinessApplications.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == value.BusinessApplicationId)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.CreationPending }).ToArrayAsync(ct);
        var platforms = await _db.TechnicalPlatforms.IgnoreQueryFilters().AsNoTracking().Where(x => x.Id == value.TechnicalPlatformId)
            .Select(x => new { x.PublicId, Version = Convert.ToBase64String(x.RowVersion), x.IsDeleted, x.CreationPending }).ToArrayAsync(ct);
        return JsonSerializer.Serialize(new { Roles = roles, Permissions = permissions, Applications = applications, Platforms = platforms }, GovernedCatalogCommand.Json);
    }
    private static IReadOnlyList<string> Operations(UpdateIntent intent, PutSoDRuleRequest after) => ModelChangeOperations.ForChanges(
        intent.ChangedProperties.Any(x => x != "status"), false, intent.ChangedProperties.Contains("status"), after.Status);
    private static PutSoDRuleRequest Copy(PutSoDRuleRequest value, byte[] version)
    {
        var node = JsonSerializer.SerializeToNode(value, GovernedCatalogCommand.Json)!.AsObject();
        node["rowVersion"] = JsonSerializer.SerializeToNode(version);
        return node.Deserialize<PutSoDRuleRequest>(GovernedCatalogCommand.Json)!;
    }
    private SATAxis.Application.Abstractions.IAuditWriter RequiredAudit() => _audit ?? throw new InvalidOperationException("La auditoría de reglas SoD no está disponible.");
}
