using SATAxis.Infrastructure.Operations.ModelDefinitions;
using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class MatrixGroupManagementService
{
    private static readonly string[] DefinitionOperations = [ExecutionOperationTypes.Create, ExecutionOperationTypes.UpdateAttributes];

    public Task<OperationResult<MatrixGroupResponse>> CreateAsync(MatrixGroup input, CancellationToken cancellationToken = default, string? operationReason = null)
        => SaveDefinitionAsync(null, new PutMatrixGroupRequest { Name = input.Name, Description = input.Description, OperationReason = operationReason }, cancellationToken);

    public Task<OperationResult<MatrixGroupResponse>> UpdateAsync(Guid id, PutMatrixGroupRequest input, CancellationToken cancellationToken = default)
        => SaveDefinitionAsync(id, input, cancellationToken);

    private Task<OperationResult<MatrixGroupResponse>> SaveDefinitionAsync(Guid? id, PutMatrixGroupRequest request, CancellationToken ct)
        => LocalModelChangeCatalog.SubmissionKey(_tasks) is Guid key
            ? SaveLocalDefinitionAsync(id, request, key, ct)
            : SaveDefinitionCoreAsync(id, request, null, ct);

    internal async Task<OperationResult<MatrixGroupResponse>> SaveLocalDefinitionAsync(Guid? id, PutMatrixGroupRequest request, Guid key, CancellationToken token)
    {
        var result = await SaveDefinitionCoreAsync(id, request, key, token);
        if (result.Value?.GovernedTask is not { ApplicationStatus: ModelChangeRequestStatuses.Accepted } task) return result;
        var applied = await GovernedCatalogCommand.ApplyAcceptedAsync(_db, _tasks, task, ApplyLocalDefinitionAsync, token);
        var current = await GetDefinitionAsync(result.Value.Id, token)
            ?? throw new InvalidOperationException("No se encontró la definición registrada.");
        return OperationResult<MatrixGroupResponse>.Success(current with { GovernedTask = applied });
    }

    private Task<OperationResult<MatrixGroupResponse>> SaveDefinitionCoreAsync(Guid? id, PutMatrixGroupRequest request, Guid? submissionKey, CancellationToken ct)
        => GovernedCatalogCommand.ExecuteAsync(_db, async token =>
        {
            var current = id.HasValue ? await _db.MatrixGroups.IgnoreQueryFilters().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, token) : null;
            if (id.HasValue && current is null) return OperationResult<MatrixGroupResponse>.NotFound();
            if (current is not null)
            {
                await _db.Entry(current).ReloadAsync(token);
                ConsoleUpdateExecution.Validate(request, current.RowVersion);
                if (await GovernedCatalogCommand.PendingAsync(_db, nameof(MatrixGroup), current.Id, token))
                    return OperationResult<MatrixGroupResponse>.Conflict("El Grupo de Matrices tiene un cambio pendiente.");
            }
            var name = Normalize(request.Name);
            var description = Normalize(request.Description);
            if (name.Length == 0 || name.Length > 240) throw new ValidationException("El nombre del Grupo es obligatorio y admite hasta 240 caracteres.");
            var before = current is null ? null : PutMatrixGroupRequest.From(current);
            var after = new PutMatrixGroupRequest { Name = name, Description = description, RowVersion = current?.RowVersion ?? [] };
            var creation = current is null || current.CreationPending;
            var intent = creation ? null : PartialUpdateContract<PutMatrixGroupRequest>.Describe(before!, after, GovernedCatalogCommand.Json, request.RequestedProperties);
            string[] operations = creation ? [ExecutionOperationTypes.Create] : intent!.ChangedProperties.Count > 0 ? [ExecutionOperationTypes.UpdateAttributes] : [];
            if (operations.Length == 0) return OperationResult<MatrixGroupResponse>.Success(Response(current!));
            var requiredPermissions = await CatalogResourcePermissions.RequireAsync(_permissions, nameof(MatrixGroup), operations, token);
            if (current is not null) await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(MatrixGroup), current.Id, token, intent);
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db,
                operations.Select(operation => new ModelChangePolicyScope(nameof(MatrixGroup), operation)).ToArray(), false, token);
            var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode);
            if (current is null)
            {
                var order = await _db.MatrixGroups.IgnoreQueryFilters().Select(x => (int?)x.SortOrder).MaxAsync(token) ?? 0;
                current = new MatrixGroup { Name = name, Description = description, Code = await BuildUniqueCodeAsync(name, null, token), SortOrder = order + 1, CreationPending = true };
                _db.MatrixGroups.Add(current); await _db.SaveChangesAsync(token);
                after = new PutMatrixGroupRequest { Name = name, Description = description, RowVersion = current.RowVersion.ToArray() };
            }
            if (submissionKey.HasValue || await GovernedCatalogCommand.NeedsGovernanceAsync(_db, nameof(MatrixGroup), operations, token))
            {
                var task = await GovernedCatalogCommand.PrepareAsync(_db, _tasks, RequiredAudit(), current, creation ? null : MatrixGroupDefinition.From(before!), MatrixGroupDefinition.From(after),
                    intent, operations, "{}", "Guardar Grupo de Matrices", reason, token, submissionKey, requiredPermissions);
                return OperationResult<MatrixGroupResponse>.Success(Response(current) with { GovernedTask = task });
            }
            await PersistDefinitionAsync(current, after, creation, token, reason,
                requirements.EffectiveMode == OperationReasonMode.Required);
            await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, current, operations, token, beforeValues: before, afterValues: after);
            return OperationResult<MatrixGroupResponse>.Success(Response(current));
        }, ct);

    public Task ApplyDefinitionByInternalTaskIdAsync(long taskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var (task, snapshot, checkpoint) = await GovernedCatalogCommand.ReadAsync(_db, taskId, nameof(MatrixGroup), DefinitionOperations, ct);
            if (checkpoint.Applied) return;
            await ApplyDefinitionAsync(ModelDefinitionApplication.FromJob(task, snapshot, checkpoint), task.PayloadJson, task.PublicId, checkpoint, ct);
        }, cancellationToken, IsolationLevel.Serializable);

    internal Task<string> ApplyLocalDefinitionAsync(ModelChangeRequest request, CancellationToken ct)
        => ApplyDefinitionAsync(ModelDefinitionApplication.FromRequest(request), request.PayloadJson, request.PublicId, null, ct);

    private async Task<string> ApplyDefinitionAsync(ModelDefinitionApplication change, string command, Guid operationId,
        GovernedCommandApplicationCheckpoint? checkpoint, CancellationToken ct)
    {
        using var payload = JsonDocument.Parse(command);
        if (change.Request is not null && (change.Request.EntityType != nameof(MatrixGroup)
            || payload.RootElement.GetProperty("jobType").GetString() != ExecutionQueueTypes.OperationalCatalogLifecycle
            || payload.RootElement.GetProperty("operationVariant").GetString() != "CatalogDefinition"
            || !DefinitionOperations.Contains(change.OperationType)))
            throw new InvalidOperationException("La solicitud no corresponde a la definición aprobada.");
        var current = await _db.MatrixGroups.IgnoreQueryFilters().SingleAsync(x => x.Id == change.EntityId && !x.IsDeleted, ct);
        await _db.Entry(current).ReloadAsync(ct);
        var effectiveBefore = MatrixGroupDefinition.From(PutMatrixGroupRequest.From(current));
        var delta = change.Request is not null && ModelFieldDelta.Enabled(payload.RootElement);
        if (!delta) change.RequireVersion(current.RowVersion);
        var (version, intent) = GovernedModelUpdateIntent.Require<PutMatrixGroupRequest>(
            change.OperationType, change.BeforeJson, change.AfterJson, payload.RootElement);
        var after = GovernedModelDefinitionJson.Read<MatrixGroupDefinition>(change.AfterJson, "El cambio no conserva una definición aprobada válida.", GovernedCatalogCommand.Json).ToRequest(Convert.FromBase64String(change.Version));
        if (change.OperationType == ExecutionOperationTypes.Create)
        {
            if (!current.CreationPending) throw new InvalidOperationException("El Grupo ya no conserva una reserva de alta.");
            change.RequireOperations(payload.RootElement, [ExecutionOperationTypes.Create]);
        }
        else
        {
            change.RequireBaseVersion(version);
            if (delta)
                after = ModelFieldDelta.MergeProfile(change.BeforeJson, MatrixGroupDefinition.From(after), effectiveBefore,
                    intent!, GovernedCatalogCommand.Json, nameof(MatrixGroup)).ToRequest(current.RowVersion);
            else GovernedModelUpdateIntent.RequireSameJson(JsonSerializer.Serialize(effectiveBefore, GovernedCatalogCommand.Json), change.BeforeJson);
            change.RequireOperations(payload.RootElement, intent!.ChangedProperties.Count > 0 ? [ExecutionOperationTypes.UpdateAttributes] : []);
        }
        var reasonContext = OperationReasonContextStorage.ReadReused(command, operationId)
            ?? throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo.");
        await PersistDefinitionAsync(current, after, current.CreationPending, ct,
            OperationReasonContextStorage.ReadReason(command), reasonContext.Required, reasonContext);
        if (checkpoint is not null) await checkpoint.CompleteAsync(_db, [], ct);
        await CatalogResponsibilityNotice.CaptureAppliedAsync(_db, current, [change.OperationType], ct, change.JobId,
            beforeValues: change.Request is null ? null : delta ? JsonSerializer.SerializeToElement(effectiveBefore, GovernedCatalogCommand.Json) : JsonSerializer.Deserialize<JsonElement>(change.BeforeJson), request: change.Request);
        return change.Request is null ? change.AfterJson : JsonSerializer.Serialize(
            MatrixGroupDefinition.From(PutMatrixGroupRequest.From(current)), GovernedCatalogCommand.Json);
    }

    private async Task PersistDefinitionAsync(MatrixGroup current, PutMatrixGroupRequest after, bool creation, CancellationToken ct,
        string? reason, bool required, OperationReasonContext? reasonContext = null)
    {
        var before = PutMatrixGroupRequest.From(current);
        current.Name = after.Name; current.Description = after.Description; current.CreationPending = false;
        await _db.SaveChangesAsync(ct);
        var auditContext = new { UpdateIntent = creation ? null : PartialUpdateContract<PutMatrixGroupRequest>.Describe(before, after, GovernedCatalogCommand.Json), BaseRowVersion = Convert.ToBase64String(after.RowVersion) };
        if (reasonContext is null)
            await RequiredAudit().WriteCapturedChangeAsync(creation ? "Create" : "Update", nameof(MatrixGroup), current.PublicId,
                before: creation ? null : before, after, auditContext, justification: reason ?? string.Empty, required: required, cancellationToken: ct);
        else
            await RequiredAudit().WriteOperationChangeAsync(creation ? "Create" : "Update", nameof(MatrixGroup), current.PublicId,
                before: creation ? null : before, after, auditContext, reason ?? string.Empty, reasonContext, ct);
    }

    public async Task<MatrixGroupResponse?> GetDefinitionAsync(Guid id, CancellationToken ct = default)
    {
        var current = await _db.MatrixGroups.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, ct);
        if (current is null) return null;
        await DecorateDeletionStateAsync([current], ct); return Response(current);
    }

    public async Task<PagedResult<MatrixGroupResponse>> SearchDefinitionsAsync(PagedRequest request, CancellationToken ct = default)
    {
        var query = _db.MatrixGroups.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted);
        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            var search = request.Search.Trim();
            query = _db.Database.IsSqlServer()
                ? query.Where(x => EF.Functions.Collate(x.Name, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || EF.Functions.Collate(x.Code, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || EF.Functions.Collate(x.Description, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search))
                : query.Where(x => x.Name.Contains(search) || x.Code.Contains(search) || x.Description.Contains(search));
        }
        var total = await query.CountAsync(ct);
        var size = request.PageSize is > 0 and <= 1000 ? request.PageSize : 50;
        var page = Math.Clamp(request.Page, 1, Math.Max(1, (int)Math.Ceiling((double)total / size)));
        var desc = string.Equals(request.SortDir, "desc", StringComparison.OrdinalIgnoreCase);
        var ordered = request.SortBy?.ToLowerInvariant() switch
        {
            "code" => desc ? query.OrderByDescending(x => x.Code) : query.OrderBy(x => x.Code),
            "description" => desc ? query.OrderByDescending(x => x.Description) : query.OrderBy(x => x.Description),
            "sortorder" => desc ? query.OrderByDescending(x => x.SortOrder) : query.OrderBy(x => x.SortOrder),
            _ => desc ? query.OrderByDescending(x => x.Name) : query.OrderBy(x => x.Name)
        };
        var items = await ordered.ThenBy(x => x.Id).Skip((page - 1) * size).Take(size).ToArrayAsync(ct);
        await DecorateDeletionStateAsync(items, ct);
        return new(items.Select(Response).ToArray(), total, page, size);
    }

    private SATAxis.Application.Abstractions.IAuditWriter RequiredAudit() => _audit ?? throw new InvalidOperationException("La auditoría del catálogo no está disponible.");
    private static MatrixGroupResponse Response(MatrixGroup group) => new(group.PublicId, group.Code, group.Name,
        group.Description, group.SortOrder, group.RowVersion.ToArray(), group.CreationPending, group.DeletionPending,
        group.DeletionTaskId, group.CreatedAt, group.UpdatedAt);
}
