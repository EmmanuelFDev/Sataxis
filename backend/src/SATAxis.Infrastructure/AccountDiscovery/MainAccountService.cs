using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class MainAccountService(SataxisDbContext db, IAccessChangeTaskApplicationService tasks, IAuditWriter audit)
    : IMainAccountService
{
    public const string OperationVariant = "MainAccountSelection";
    private static readonly string[] PendingStatuses = [ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Scheduled,
        ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Retry, ExecutionQueueStatuses.Running, ExecutionQueueStatuses.Failed];

    public Task<MainAccountSource> ReadAsync(Guid personId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(db, ct => ReadCoreAsync(personId, ct), cancellationToken, IsolationLevel.Serializable);

    private async Task<MainAccountSource> ReadCoreAsync(Guid personId, CancellationToken cancellationToken)
    {
        var person = await db.Persons.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == personId && !x.IsDeleted, cancellationToken);
        if (person is null) return new(personId, null, null, null, "PersonUnavailable", "La Identidad no está disponible.", []);
        var source = (await ReadSourcesAsync(db, [person], cancellationToken))[person.PublicId];
        return source.PendingTaskIds.Count > 0
            ? source with { PendingChanges = await ReadPendingChangesAsync(source.PendingTaskIds.ToArray(), cancellationToken) }
            : source;
    }

    public async Task<UseCaseResponse> ChangeAsync(Guid personId, ChangeMainAccountRequest request, CancellationToken cancellationToken = default)
    {
        var key = db.Database.CurrentTransaction is null ? LocalModelChangeCatalog.SubmissionKey(tasks) : null;
        var result = await PrepareChangeAsync(personId, request, key, cancellationToken);
        if (result.Value is not AccessChangeTaskDto { ApplicationStatus: ModelChangeRequestStatuses.Accepted } local) return result;
        return UseCaseResponse.Ok(await GovernedCatalogCommand.ApplyAcceptedAsync(db, tasks, local, ApplyLocalSelectionAsync, cancellationToken));
    }

    internal Task<UseCaseResponse> PrepareChangeAsync(Guid personId, ChangeMainAccountRequest request, Guid? key, CancellationToken cancellationToken)
        => ConsoleUpdateExecution.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var person = await db.Persons.SingleOrDefaultAsync(x => x.PublicId == personId && !x.IsDeleted, ct);
            if (person is null) return UseCaseResponse.NotFound("No se encontró la Identidad.");
            var account = await db.Accounts.SingleOrDefaultAsync(x => x.PublicId == request.AccountId && x.PersonId == person.Id && !x.IsDeleted, ct);
            if (account is null) return UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.");
            if (account.AccountType != "Named") return UseCaseResponse.BadRequest("Sólo una Cuenta personal puede ser principal.");
            var previous = await db.Accounts.SingleOrDefaultAsync(x => x.PersonId == person.Id && x.IsMainAccount && !x.IsDeleted, ct);
            if (request.RowVersion is null || !request.RowVersion.SequenceEqual(account.RowVersion)
                || previous?.PublicId != request.CurrentMainAccountId || previous?.IdentityRevision != request.CurrentMainAccountRevision)
                return UseCaseResponse.Conflict("La Cuenta o la selección principal cambió. Recargue los datos antes de guardar.");
            if (account.IsMainAccount == request.IsMainAccount) return UseCaseResponse.Ok(await ReadAsync(personId, ct));
            var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
                [new ModelChangePolicyScope(nameof(Account), ExecutionOperationTypes.UpdateMainAccount)], false, ct);
            string reason;
            try { reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason, requirements.EffectiveMode) ?? string.Empty; }
            catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
            if ((await FindBlockingTasksAsync(db, person.Id, previous?.Id, null, ct)).Length != 0
                || (await FindBlockingTasksAsync(db, person.Id, account.Id, null, ct)).Length != 0)
                return UseCaseResponse.Conflict("La Identidad ya tiene una solicitud pendiente que afecta a la Cuenta principal.");
            if (request.IsMainAccount && await HasIdentityConflictAsync(db, account.Id, ct))
                return UseCaseResponse.Conflict("No se puede seleccionar una Cuenta con conflicto de identidad.");
            var before = new Selection(personId, account.PublicId, account.IdentityRevision,
                previous?.PublicId, previous?.IdentityRevision, account.IsMainAccount, account.Username);
            var after = before with { IsMainAccount = request.IsMainAccount };
            var command = new PrepareEntityAccessChangeTaskRequest(nameof(Account), account.Id, ExecutionQueueTypes.AccessModelReconciliation,
                ExecutionOperationTypes.UpdateMainAccount, "Cambiar Cuenta principal de la Identidad", reason,
                JsonSerializer.Serialize(before), JsonSerializer.Serialize(after), [person.Id],
                OperationVariant: OperationVariant, BaseRowVersion: Convert.ToBase64String(account.RowVersion));
            UseCaseResponse response;
            if (key is Guid submissionKey && tasks is AccessChangeTaskApplicationService service)
                response = UseCaseResponse.Ok(await service.LocalDetailAsync(await service.RegisterLocalAsync(account, command, submissionKey, ct), ct));
            else
                response = await tasks.PrepareEntityAsync(command, ct);
            if (response.Status is not (UseCaseHttpStatus.Ok or UseCaseHttpStatus.Created))
                throw new InvalidOperationException("No se pudo registrar el cambio de Cuenta principal.");
            await audit.WriteCapturedOperationReasonAsync("RequestMainAccountChange", nameof(Account), account.PublicId, before, after,
                justification: reason, required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
                message: "Se registró el cambio de Cuenta principal.");
            return response;
        }, cancellationToken);

    public Task ApplyAsync(long accountId, long executionQueueItemId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == executionQueueItemId && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("No se encontró la solicitud de Cuenta principal.");
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (task.EntityType != nameof(Account) || task.EntityId != accountId || task.Status != ExecutionQueueStatuses.Running
                || task.OperationType != ExecutionOperationTypes.UpdateMainAccount || task.JobType != ExecutionQueueTypes.AccessModelReconciliation
                || !payload.RootElement.TryGetProperty("operationVariant", out var variant) || variant.GetString() != OperationVariant)
                throw new InvalidOperationException("La tarea no autoriza aplicar este cambio de Cuenta principal.");
            var snapshot = await db.AccessChangeEntitySnapshots.SingleOrDefaultAsync(x => x.ExecutionQueueItemId == task.Id && !x.IsDeleted, ct)
                ?? throw new InvalidOperationException("La solicitud no conserva su fotografía aprobada.");
            var before = ReadSelection(snapshot.BeforeJson);
            var after = ReadSelection(snapshot.AfterJson);
            if (snapshot.EntityType != nameof(Account) || snapshot.EntityId != accountId
                || after != (before with { IsMainAccount = !before.IsMainAccount })
                || ReadSelection(payload.RootElement.GetProperty("beforeJson").GetString()!) != before
                || ReadSelection(payload.RootElement.GetProperty("afterJson").GetString()!) != after)
                throw new InvalidOperationException("La fotografía de Cuenta principal no coincide con la solicitud aprobada.");
            ModelChangeOperations.RequireCoverage(payload.RootElement, [ExecutionOperationTypes.UpdateMainAccount], task.OperationType);
            if (snapshot.AppliedAt.HasValue) return true; // Reintentar nunca reaplica una selección ya consumida.
            await ModelChangeApprovalGate.RequireAsync(db, task.Id, ct);
            await ApplySelectionAsync(accountId, before, after, task.Id, null, task.PublicId, task.PayloadJson, ct);
            snapshot.AppliedAt = DateTimeOffset.UtcNow;
            snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson);
            await db.SaveChangesAsync(ct);
            return true;
        }, cancellationToken, IsolationLevel.Serializable);

    internal async Task<string> ApplyLocalSelectionAsync(ModelChangeRequest request, CancellationToken ct)
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
        using var payload = JsonDocument.Parse(request.PayloadJson);
        var root = payload.RootElement;
        if (request.EntityType != nameof(Account) || request.OperationType != ExecutionOperationTypes.UpdateMainAccount
            || root.GetProperty("operationVariant").GetString() != OperationVariant)
            throw new InvalidOperationException("La ficha no autoriza aplicar la selección de Cuenta principal.");
        var change = ModelDefinitionApplication.FromRequest(request);
        change.RequireOperations(root, [ExecutionOperationTypes.UpdateMainAccount]);
        var before = ReadSelection(change.BeforeJson);
        var after = ReadSelection(change.AfterJson);
        if (after != (before with { IsMainAccount = !before.IsMainAccount }))
            throw new InvalidOperationException("La fotografía de Cuenta principal contiene otros cambios.");
        await ApplySelectionAsync(request.EntityId, before, after, null, request, request.PublicId, request.PayloadJson, ct);
        return change.AfterJson;
    }

    private async Task ApplySelectionAsync(long accountId, Selection before, Selection after, long? workerId,
        ModelChangeRequest? request, Guid originId, string payloadJson, CancellationToken ct)
    {
        var person = await db.Persons.SingleOrDefaultAsync(x => x.PublicId == before.PersonId && !x.IsDeleted, ct)
            ?? throw new InvalidOperationException("La Identidad aprobada ya no está disponible.");
        var account = await db.Accounts.SingleOrDefaultAsync(x => x.Id == accountId && !x.IsDeleted && x.PersonId == person.Id, ct)
            ?? throw new InvalidOperationException("La Cuenta aprobada ya no pertenece a la Identidad.");
        if (request is not null) ModelDefinitionApplication.FromRequest(request).RequireVersion(account.RowVersion);
        var previous = await db.Accounts.SingleOrDefaultAsync(x => x.PersonId == person.Id && x.IsMainAccount && !x.IsDeleted, ct);
        if (account.PublicId != before.AccountId || account.IdentityRevision != before.TargetIdentityRevision
            || account.Username != before.Username
            || account.IsMainAccount != before.IsMainAccount || account.AccountType != "Named"
            || previous?.PublicId != before.CurrentMainAccountId || previous?.IdentityRevision != before.CurrentMainAccountRevision)
            throw new InvalidOperationException("La Cuenta o su selección cambió después de la solicitud. Debe crear una solicitud nueva.");
        if ((await FindBlockingTasksAsync(db, person.Id, previous?.Id, workerId, ct, request?.PublicId)).Length > 0
            || (await FindBlockingTasksAsync(db, person.Id, account.Id, workerId, ct, request?.PublicId)).Length > 0)
            throw new InvalidOperationException("Otra solicitud pendiente afecta a la Cuenta principal.");
        if (after.IsMainAccount && await HasIdentityConflictAsync(db, account.Id, ct))
            throw new InvalidOperationException("La Cuenta aprobada tiene un conflicto de identidad.");
        if (previous is not null && previous.Id != account.Id)
        {
            previous.IsMainAccount = false;
            await db.SaveChangesAsync(ct);
        }
        account.IsMainAccount = after.IsMainAccount;
        await db.SaveChangesAsync(ct);
        var reason = OperationReasonContextStorage.ReadReason(payloadJson) ?? "";
        var reasonContext = OperationReasonContextStorage.ReadReused(payloadJson, originId)
            ?? throw new InvalidOperationException("La tarea de Cuenta principal no conserva la procedencia del Motivo.");
        await audit.WriteOperationReasonAsync("ApplyMainAccountChange", nameof(Account), account.PublicId, before, after,
            reason, reasonContext, cancellationToken: ct,
            message: "Se aplicó el cambio de Cuenta principal.");
        await FormalCatalogNotice.CaptureAsync(db, account, [ExecutionOperationTypes.UpdateMainAccount], [], ct, workerId,
            beforeValues: before, request: request,
            afterValues: after with { CurrentMainAccountId = after.IsMainAccount ? account.PublicId : null });
    }

    internal static async Task<Guid[]> FindBlockingTasksAsync(SataxisDbContext db, long personId, long? sourceAccountId, long? ignoredTaskId,
        CancellationToken ct, Guid? ignoredLocalId = null)
    {
        var accountIds = db.Accounts.IgnoreQueryFilters().Where(x => x.PersonId == personId).Select(x => x.Id);
        var candidates = await ExecutionQueueDependencyQuery.ReadCommitted(db).BlockingModelOperations().AsNoTracking().Where(x => !x.IsDeleted && x.Id != ignoredTaskId
            && PendingStatuses.Contains(x.Status) && x.EntityId.HasValue
            && ((x.EntityType == nameof(Account) && (x.EntityId == sourceAccountId || accountIds.Contains(x.EntityId.Value)))
                || (x.EntityType == nameof(Person) && x.EntityId == personId
                    && (x.OperationType == ExecutionOperationTypes.Delete || x.OperationType == ExecutionOperationTypes.Create
                        || x.OperationType == ExecutionOperationTypes.UpdateConnectors))))
            .Select(x => new { x.PublicId, x.EntityType, x.EntityId, x.OperationType, x.PayloadJson,
                Applied = db.AccessChangeEntitySnapshots.Any(snapshot => snapshot.ExecutionQueueItemId == x.Id
                    && !snapshot.IsDeleted && snapshot.AppliedAt.HasValue) }).ToArrayAsync(ct);
        var direct = await PendingLocalSelections(db).Where(row => accountIds.Contains(row.EntityId) && row.PublicId != ignoredLocalId)
            .Select(row => row.PublicId).ToArrayAsync(ct);
        return candidates.Where(x =>
        {
            if (x.EntityType == nameof(Person))
            {
                if (x.OperationType == ExecutionOperationTypes.Delete) return true;
                using var plan = JsonDocument.Parse(x.PayloadJson);
                return !x.Applied && plan.RootElement.TryGetProperty("operationVariant", out var variant)
                    && variant.GetString() == "AccountCreationPlan";
            }
            using var payload = JsonDocument.Parse(x.PayloadJson);
            if (payload.RootElement.TryGetProperty("operationVariant", out var value) && (value.GetString() == OperationVariant
                || value.GetString() == "AccountModelProposal" && ChangesIdentity(payload.RootElement)))
                return !x.Applied;
            return x.EntityId == sourceAccountId && !x.Applied && (x.OperationType == ExecutionOperationTypes.Delete
                || (x.OperationType is ExecutionOperationTypes.UpdateAttributes or ExecutionOperationTypes.UpdateOwnership or ExecutionOperationTypes.UpdateMainAccount)
                    && ChangesIdentity(payload.RootElement));
        }).Select(x => x.PublicId).Concat(direct).ToArray();
    }

    private static IQueryable<ModelChangeRequest> PendingLocalSelections(SataxisDbContext context) => context.ModelChangeRequests.AsNoTracking()
        .Where(row => !row.IsDeleted && row.EntityType == nameof(Account) && row.OperationType == ExecutionOperationTypes.UpdateMainAccount
            && (row.Status == ModelChangeRequestStatuses.PendingApproval || row.Status == ModelChangeRequestStatuses.Accepted
                || row.Status == ModelChangeRequestStatuses.Failed));

    internal static bool ChangesIdentity(JsonElement payload)
    {
        // Una propuesta incompleta no puede acreditar que la fuente seguirá siendo la misma.
        if (!payload.TryGetProperty("beforeJson", out var beforeJson) || !payload.TryGetProperty("afterJson", out var afterJson)) return true;
        try
        {
            using var before = JsonDocument.Parse(beforeJson.GetString() ?? "{}");
            using var after = JsonDocument.Parse(afterJson.GetString() ?? "{}");
            var first = before.RootElement.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            var second = after.RootElement.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.ToString(), StringComparer.OrdinalIgnoreCase);
            if (first.Count == 0 || second.Count == 0) return true;
            return new[] { "PersonId", "Username", "Domain", "AccountType", "IsMainAccount", "IsDeleted", "ExternalAccountId", "ExternalAccountIdType", "ExternalScope" }
                .Any(key => first.GetValueOrDefault(key) != second.GetValueOrDefault(key));
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException or ArgumentException) { return true; }
    }

    internal static async Task<bool> HasIdentityConflictAsync(SataxisDbContext db, long accountId, CancellationToken ct)
    {
        var links = await db.AccountTechnicalConnections.AsNoTracking().Include(x => x.Connector)
            .Where(x => x.AccountId == accountId && !x.IsDeleted).ToArrayAsync(ct);
        return links.Any(x => x.ResolutionStatus is AccountTechnicalConnectionResolutionStatuses.Conflict or AccountTechnicalConnectionResolutionStatuses.Recreated
            || !string.IsNullOrWhiteSpace(x.ExternalAccountId) && (x.Connector is null || !CurrentIdentityScopeMatches(x.Connector, x.ExternalScope)));
    }

    private async Task<IReadOnlyList<MainAccountPendingChange>> ReadPendingChangesAsync(Guid[] ids, CancellationToken ct)
    {
        var pending = await ExecutionQueueDependencyQuery.ReadCommitted(db).AsNoTracking().Where(x => ids.Contains(x.PublicId))
            .Select(x => new { x.PublicId, x.PayloadJson }).ToArrayAsync(ct);
        var direct = await PendingLocalSelections(db).Where(x => ids.Contains(x.PublicId))
            .Select(x => new { x.PublicId, x.PayloadJson }).ToArrayAsync(ct);
        return pending.Concat(direct).Select(task =>
        {
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var reason = payload.RootElement.TryGetProperty("reason", out var reasonValue) ? reasonValue.GetString() ?? "" : "";
            var summary = payload.RootElement.TryGetProperty("action", out var action) ? action.GetString() ?? "Cambio pendiente" : "Cambio pendiente";
            if (payload.RootElement.TryGetProperty("operationVariant", out var variant)
                && variant.GetString() is OperationVariant or "AccountModelProposal")
            {
                var selection = ReadSelection(payload.RootElement.GetProperty("afterJson").GetString()!);
                return new MainAccountPendingChange(task.PublicId, summary, reason,
                    selection.AccountId, selection.Username, selection.IsMainAccount);
            }
            return new MainAccountPendingChange(task.PublicId, summary, reason, null, null, null);
        }).ToArray();
    }

    private static Selection ReadSelection(string json) => JsonSerializer.Deserialize<Selection>(json)
        ?? throw new InvalidOperationException("La fotografía de Cuenta principal no es válida.");

    private sealed record Selection(Guid PersonId, Guid AccountId, Guid TargetIdentityRevision,
        Guid? CurrentMainAccountId, Guid? CurrentMainAccountRevision, bool IsMainAccount, string Username);
}
