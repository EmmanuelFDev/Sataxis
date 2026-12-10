using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    internal const string AccountCreationVariant = "AccountCreationPlan";

    public async Task<UseCaseResponse> CreateAccountsByConnectorAsync(Guid personId,
        CreatePersonAccountsByConnectorRequest request, CancellationToken cancellationToken = default)
    {
        try
        {
            return await ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                return await BuildAccountCreationPlanAsync(personId, request, ct);
            }, cancellationToken);
        }
        catch (InvalidOperationException error) { return UseCaseResponse.Conflict(error.Message); }
        catch (DbUpdateException) { return UseCaseResponse.Conflict("Otra operación cambió las Cuentas o sus destinatarios. Recargue los datos antes de crear la propuesta."); }
    }

    public async Task<UseCaseResponse> PreviewAccountCreationApprovalsAsync(Guid personId,
        CreatePersonAccountsByConnectorRequest request, Guid requester, CancellationToken ct = default)
    {
        var requesterId = await ApprovalPreviewPresentation.RequireRequesterAsync(_db, requester, ct);
        return await BuildAccountCreationPlanAsync(personId, request, ct, previewRequester: requesterId);
    }

    private async Task<UseCaseResponse> PrepareAccountCreationPlanAsync(long personId,
        CreatePersonAccountsByConnectorRequest source, InternalCreatePersonAccountsRequest plan,
        bool allowAccountReuseOnReplication,
        IReadOnlyList<AccountCreationScope> available,
        AccountCreationPlanSnapshot? approved, long? taskId, CancellationToken ct, long? previewRequester = null,
        OperationReasonContext? automaticReason = null, long? originTaskId = null)
    {
        var person = await _db.Persons.AsNoTracking().SingleAsync(x => x.Id == personId && !x.IsDeleted, ct);
        if (await HasPendingAccountCreationAsync(personId, taskId, ct))
            return UseCaseResponse.Conflict("La Identidad tiene un alta de Cuentas pendiente. Espere su resolución antes de crear otra propuesta.");
        if (source.Username.Trim().Length > 450 || source.Reason.Length > OperationReasonRules.MaximumLength)
            return UseCaseResponse.BadRequest("El nombre de Cuenta admite hasta 450 caracteres y el motivo hasta 4000.");
        var selectMain = source.IsMainAccount ?? (plan.Accounts.Count == 1
            && !await _db.Accounts.IgnoreQueryFilters().AnyAsync(x => x.PersonId == personId, ct));
        plan = plan with { IsMainAccount = selectMain, Accounts = plan.Accounts.Select(account => account with
        {
            Username = account.Username.Trim(), Domain = string.IsNullOrWhiteSpace(account.Domain) ? null : account.Domain.Trim(),
            Notes = account.Notes?.Trim(), Reason = account.Reason.Trim(),
            Recipients = account.Recipients.OrderBy(x => x.BusinessApplicationConnectorId).ToArray()
        }).ToArray() };
        var main = await _db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.PersonId == personId && x.IsMainAccount && !x.IsDeleted, ct);
        if (selectMain && (main is not null || plan.Accounts.Count != 1 || plan.Accounts[0].ExistingAccountId.HasValue))
            return UseCaseResponse.Conflict("Sólo un alta individual sin principal anterior puede seleccionar la Cuenta principal. Revise la selección.");
        if (selectMain && (await MainAccountService.FindBlockingTasksAsync(_db, personId, null, taskId, ct)).Length > 0)
            return UseCaseResponse.Conflict("Otra solicitud pendiente afecta a la Cuenta principal.");
        var reused = new List<AccountModelSnapshot>();
        foreach (var accountId in plan.Accounts.Where(x => x.ExistingAccountId.HasValue).Select(x => x.ExistingAccountId!.Value).Distinct().Order())
        {
            var account = await _db.Accounts.AsNoTracking().SingleAsync(x => x.Id == accountId && !x.IsDeleted, ct);
            if (account.AccountType != "Named") return UseCaseResponse.Conflict("Sólo se puede reutilizar una Cuenta personal.");
            reused.Add(await ReadAccountModelAsync(account, ct));
        }
        var targetIds = plan.Accounts.SelectMany(x => x.Recipients).Select(x => x.BusinessApplicationConnectorId).Distinct().Order().ToArray();
        if (await _db.ApplicationConnectorAccountRecipients.AnyAsync(x => x.PersonId == personId && !x.IsDeleted
            && targetIds.Contains(x.BusinessApplicationConnectorId)
            && (ActiveEntityStatuses.Contains(x.Status) || x.Status == RecipientRetirementSnapshot.Retiring), ct))
            return UseCaseResponse.Conflict("Uno de los destinos ya tiene una Cuenta receptora o un retiro pendiente.");
        var existingRecipients = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().Where(x => x.PersonId == personId && !x.IsDeleted
            && targetIds.Contains(x.BusinessApplicationConnectorId))
            .Select(x => new { x.BusinessApplicationConnectorId, x.AccountTechnicalConnection.AccountId }).ToArrayAsync(ct);
        foreach (var account in plan.Accounts)
            if (existingRecipients.Any(link => account.Recipients.Any(target => target.BusinessApplicationConnectorId == link.BusinessApplicationConnectorId)
                && account.ExistingAccountId != link.AccountId))
                return UseCaseResponse.Conflict("La vinculación conserva otra Cuenta receptora. Complete su retiro antes de sustituirla.");
        var targets = await _db.BusinessApplicationConnectors.AsNoTracking().Where(x => targetIds.Contains(x.Id) && !x.IsDeleted).OrderBy(x => x.Id)
            .Select(x => new AccountCreationTarget(x.Id, x.BusinessApplication.PublicId, x.Connector.PublicId,
                x.Connector.TechnicalConnection.TechnicalPlatformId,
                Convert.ToBase64String(x.RowVersion), Convert.ToBase64String(x.BusinessApplication.RowVersion),
                plan.PrepareOnly ? Convert.ToBase64String(x.Connector.RowVersion) : null,
                plan.PrepareOnly ? Convert.ToBase64String(x.Connector.TechnicalConnection.RowVersion) : null))
            .ToArrayAsync(ct);
        var scope = available.Where(x => source.Replicate || x.ConnectorId == source.FirstConnectorId)
            .Distinct().OrderBy(x => x.ConnectorId).ThenBy(x => x.ApplicationId).ToArray();
        var normalizedSource = source with { Username = source.Username.Trim(), Domain = string.IsNullOrWhiteSpace(source.Domain) ? null : source.Domain.Trim(),
            Notes = source.Notes?.Trim(), Reason = source.Reason.Trim(), IsMainAccount = selectMain,
            PreparationApplicationIds = source.PreparationApplicationIds?.Order().ToArray(),
            Decisions = source.Decisions.OrderBy(x => x.ConnectorId).ToArray() };
        var after = new AccountCreationPlanSnapshot(person.Id, person.PublicId, approved?.PersonInputsHash is not null
            ? approved.PersonRowVersion : Convert.ToBase64String(person.RowVersion),
            allowAccountReuseOnReplication, main?.PublicId, main?.IdentityRevision, scope, targets, reused.ToArray(), normalizedSource, plan,
            approved is { PersonInputsHash: null } ? null : AccountPersonInputsHash(person));
        if (approved is not null)
        {
            if (!SameAccountModelJson(JsonSerializer.Serialize(after), JsonSerializer.Serialize(approved)))
                throw new InvalidOperationException("La Identidad, sus Cuentas o los destinos cambiaron después de la aprobación. Debe revisar una propuesta nueva.");
            RequireAccountModelSuccess(await ApplyAccountCreationPlanCoreAsync(person.Id, plan, ct, taskId));
            return UseCaseResponse.Ok(new PersonAccountCreationResponse(person.PublicId, null));
        }
        var operations = AccountCreationOperations(after);
        var required = automaticReason is null && originTaskId is null
            ? await RequireAccountOperationsAsync(source.IsMainAccount == true
                ? operations.Append(ExecutionOperationTypes.UpdateMainAccount) : operations, targetIds.Length > 0, ct)
            : null;
        var scopes = operations.Select(operation => new ModelChangePolicyScope(nameof(Account), operation)).ToArray();
        var destinations = await _db.BusinessApplicationConnectors.AsNoTracking().Where(x => targetIds.Contains(x.Id) && !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, x => new ModelApprovalTechnicalTarget(x.BusinessApplicationId, x.ConnectorId), ct);
        var approvalTargets = operations.Select(operation =>
        {
            var links = plan.Accounts.Where(account => account.ExistingAccountId.HasValue == (operation == ExecutionOperationTypes.UpdateConnectors))
                .SelectMany(account => account.Recipients).Select(link => link.BusinessApplicationConnectorId).Distinct().ToArray();
            var resolved = links.All(destinations.ContainsKey) ? links.Select(link => destinations[link]).Distinct().ToArray() : [];
            return new ModelApprovalTargetScope(new(nameof(Account), operation), resolved);
        }).ToArray();
        if (previewRequester is long requester)
        {
            var item = new ExecutionQueueItem
            {
                EntityType = nameof(Person), EntityId = person.Id, JobType = ExecutionQueueTypes.AccessModelReconciliation,
                OperationType = operations[0], RequestedBySysUserId = requester,
                PayloadJson = JsonSerializer.Serialize(new { operationVariant = AccountCreationVariant, approvalTargetScopes = approvalTargets })
            };
            return UseCaseResponse.Ok(await new ModelApprovalPreview(_db).ReadAsync(item, scopes, ct));
        }
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db, scopes, false, ct);
        try { OperationReasonRules.NormalizeAndValidate(normalizedSource.Reason, requirements.EffectiveMode); }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        if (automaticReason is not null)
            automaticReason = automaticReason with { Required = requirements.EffectiveMode == OperationReasonMode.Required };
        var policies = new List<ResolvedActionGovernancePolicy>();
        foreach (var operation in operations) policies.Add(await ActionGovernancePolicyResolver.ResolveAsync(_db, nameof(Account), operation, ct));
        var immediate = policies.All(x => x.ExecutionMode == ActionExecutionModes.Immediate);
        var independent = IsIndependentAccountPlan(plan);
        var accessScope = independent ? await ReadAccountCreationScopeAsync(person.Id, plan, ct) : null;
        if (immediate && plan.RequirementResolution?.Recovery is null
            && (!independent || !await AccountCreationNeedsContinuationAsync(plan, accessScope!, ct)))
        {
            await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(Person), person.Id, ct, originTaskId: originTaskId);
            RequireAccountModelSuccess(await ApplyAccountCreationPlanCoreAsync(person.Id, plan, ct, null, automaticReason));
            return UseCaseResponse.Ok(new PersonAccountCreationResponse(person.PublicId, null));
        }
        var before = after with { Request = null, Plan = null };
        var summary = operations.Count > 1 ? "Crear Cuentas lógicas y vincular Cuentas receptoras"
            : operations[0] == ExecutionOperationTypes.Create ? "Crear Cuenta lógica" : "Vincular Cuenta receptora";
        var recoveryDependencies = plan.RequirementResolution is { Recovery: not null } recovered
            ? await ReadSynchronizationAccountRecoveryAdmissionOriginsAsync(recovered, ct) : null;
        var response = await RequireModelTasks().PrepareEntityAsync(new(nameof(Person), person.Id,
            ExecutionQueueTypes.AccessModelReconciliation, operations[0], $"{summary} de {person.FirstName} {person.LastName}",
            normalizedSource.Reason, JsonSerializer.Serialize(before), JsonSerializer.Serialize(after), [person.Id],
            OperationVariant: AccountCreationVariant, BaseRowVersion: after.PersonRowVersion,
            OperationTypes: operations, GovernanceEntityType: nameof(Account), ApprovalTargetScopes: approvalTargets,
            InternalOperationReasonContext: automaticReason, InternalParentExecutionQueueItemId: originTaskId,
            InternalAdmissionOriginTaskIds: recoveryDependencies, RequiredResourcePermissionKeys: required), ct);
        if ((int)response.Status >= 400 || response.Value is not AccessChangeTaskDto task) return response;
        var internalTaskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).Where(row => row.PublicId == task.Id).Select(row => row.Id).SingleAsync(ct);
        if (independent) await CaptureAccountCreationScopeAsync(internalTaskId, person.Id, accessScope!, ct);
        if (immediate)
        {
            var inline = await _db.ExecutionQueueItems.SingleAsync(row => row.Id == internalTaskId, ct);
            inline.Status = ExecutionQueueStatuses.Running; inline.StartedAt = DateTimeOffset.UtcNow; await _db.SaveChangesAsync(ct);
            RequireAccountModelSuccess(await ApplyAccountCreationPlanCoreAsync(person.Id, plan, ct, internalTaskId));
            var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == internalTaskId, ct);
            snapshot.AppliedAt = DateTimeOffset.UtcNow;
            snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson);
            inline.Status = ExecutionQueueStatuses.Completed; inline.FinishedAt = DateTimeOffset.UtcNow;
            await _db.SaveChangesAsync(ct);
            return UseCaseResponse.Ok(new PersonAccountCreationResponse(person.PublicId, null));
        }
        if (automaticReason is not null)
        {
            await _audit.WriteOperationReasonAsync("RequestPersonAccountCreation", nameof(Person), person.PublicId, before,
                new { Proposed = after, TaskId = task.Id }, normalizedSource.Reason,
                automaticReason,
                cancellationToken: ct, message: "Se solicitó la resolución gobernada de la Cuenta receptora.");
            return UseCaseResponse.Ok(new PersonAccountCreationResponse(person.PublicId, task));
        }
        await _audit.WriteCapturedOperationReasonAsync("RequestPersonAccountCreation", nameof(Person), person.PublicId, before,
            new { Proposed = after, TaskId = task.Id }, justification: normalizedSource.Reason,
            required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
            message: "Se registró el plan completo de Cuentas lógicas; las Cuentas y sus destinatarios esperan todas las aprobaciones.");
        return UseCaseResponse.Ok(new PersonAccountCreationResponse(person.PublicId, task));
    }

    public Task ApplyCreationPlanByInternalIdAsync(long internalTaskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct, retryBeforeBusiness: true);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.Id == internalTaskId && !x.IsDeleted, ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (task.EntityType != nameof(Person) || !task.EntityId.HasValue || task.OperationType is not (ExecutionOperationTypes.Create or ExecutionOperationTypes.UpdateConnectors)
                || task.JobType != ExecutionQueueTypes.AccessModelReconciliation || task.Status != ExecutionQueueStatuses.Running
                || payload.RootElement.GetProperty("operationVariant").GetString() != AccountCreationVariant
                || payload.RootElement.GetProperty("governanceEntityType").GetString() != nameof(Account))
                throw new InvalidOperationException("La tarea no autoriza aplicar este plan de Cuentas lógicas.");
            var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == internalTaskId && !x.IsDeleted, ct);
            var after = JsonSerializer.Deserialize<AccountCreationPlanSnapshot>(snapshot.AfterJson)
                ?? throw new InvalidOperationException("La propuesta no conserva el plan de Cuentas.");
            if (snapshot.EntityType != nameof(Person) || snapshot.EntityId != task.EntityId || after.PersonInternalId != task.EntityId
                || after.Request is null || after.Plan is null
                || !SameAccountModelJson(snapshot.BeforeJson, JsonSerializer.Serialize(after with { Request = null, Plan = null }))
                || !SameAccountModelJson(snapshot.BeforeJson, payload.RootElement.GetProperty("beforeJson").GetString()!)
                || !SameAccountModelJson(snapshot.AfterJson, payload.RootElement.GetProperty("afterJson").GetString()!)
                || payload.RootElement.GetProperty("baseRowVersion").GetString() != after.PersonRowVersion)
                throw new InvalidOperationException("El plan de Cuentas no coincide con la propuesta aprobada.");
            ModelChangeOperations.RequireCoverage(payload.RootElement, AccountCreationOperations(after), task.OperationType);
            if (snapshot.AppliedAt.HasValue) return;
            if (IsIndependentAccountPlan(after.Plan) && PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson) is null)
                throw new InvalidOperationException("El plan de Cuentas no conserva sus destinos de acceso. Debe revisarse una solicitud nueva.");
            await ModelChangeApprovalGate.RequireAsync(_db, internalTaskId, ct);
            var result = after.Plan.RequirementResolution is { } resolution
                ? await BuildLogicalAccountCreationAsync(await ReadLogicalAccountRegistrationAsync(resolution.RegistrationId, ct),
                    resolution, ct, after, internalTaskId)
                : after.Plan.PreparationTaskId is long preparationId
                    ? await ApplyScheduledAccountPlanAsync(preparationId, after, internalTaskId, ct)
                    : await BuildAccountCreationPlanAsync(after.PersonId, after.Request, ct, after, internalTaskId);
            RequireAccountModelSuccess(result);
            snapshot.AppliedAt = DateTimeOffset.UtcNow;
            snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson);
            await _db.SaveChangesAsync(ct);
        }, cancellationToken, IsolationLevel.Serializable);

    private async Task<UseCaseResponse> ApplyScheduledAccountPlanAsync(long preparationId, AccountCreationPlanSnapshot after,
        long taskId, CancellationToken ct)
    {
        var authority = await ScheduledLogicalAccountPreparation.ReadAuthorityAsync(_db, preparationId, ct);
        return authority is null
            ? UseCaseResponse.Conflict("La asignación dejó de autorizar la preparación anticipada de la Cuenta.")
            : await BuildScheduledLogicalAccountPlanAsync(authority, ct, after, taskId);
    }

    private static IReadOnlyList<string> AccountCreationOperations(AccountCreationPlanSnapshot proposal)
    {
        var accounts = proposal.Plan?.Accounts ?? throw new InvalidOperationException("El plan no conserva sus Cuentas propuestas.");
        var operations = new List<string>();
        if (accounts.Any(x => !x.ExistingAccountId.HasValue)) operations.Add(ExecutionOperationTypes.Create);
        if (accounts.Any(x => x.ExistingAccountId.HasValue)) operations.Add(ExecutionOperationTypes.UpdateConnectors);
        return operations;
    }

    private async Task<bool> HasPendingAccountCreationAsync(long personId, long? ignoredTaskId, CancellationToken ct)
        => await ReadPendingAccountCreationAsync(_db, personId, ignoredTaskId, ct) is not null;

    internal static async Task<ExecutionQueueItem?> ReadPendingAccountCreationAsync(
        SataxisDbContext db, long personId, long? ignoredTaskId, CancellationToken ct)
    {
        var candidates = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(db, nameof(Person), personId).BlockingModelOperations().AsNoTracking()
            .Where(x => !x.IsDeleted && x.Id != ignoredTaskId && x.EntityType == nameof(Person) && x.EntityId == personId
                && ActiveQueueStatuses.Contains(x.Status)).OrderBy(x => x.Id).ToArrayAsync(ct);
        return candidates.FirstOrDefault(x => x.OperationType == ExecutionOperationTypes.Delete || IsAccountCreationPlan(x.PayloadJson));
    }

    internal static bool IsAccountCreationPlan(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.TryGetProperty("operationVariant", out var variant) && variant.GetString() == AccountCreationVariant;
    }

    internal static (Guid[] CauseIds, long? PreparationId) ReadPreparationCauses(ExecutionQueueItem task)
    {
        if (task.JobType != ExecutionQueueTypes.AccessModelReconciliation || task.EntityType != nameof(Person)
            || !IsAccountCreationPlan(task.PayloadJson)) return ([], null);
        using var payload = JsonDocument.Parse(task.PayloadJson);
        var after = JsonSerializer.Deserialize<AccountCreationPlanSnapshot>(payload.RootElement.GetProperty("afterJson").GetString()!)
            ?? throw new InvalidOperationException("La propuesta no conserva el plan de Cuentas.");
        if (after.PersonInternalId != task.EntityId)
            throw new InvalidOperationException("La preparación de Cuenta no corresponde a la Identidad de la propuesta.");
        var resolution = after.Plan?.RequirementResolution;
        return (resolution is null ? [] : resolution.CauseIds.Append(resolution.RegistrationId).Distinct().ToArray(),
            after.Plan?.PreparationTaskId);
    }

    internal static string AccountPersonInputsHash(Person person)
        => ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(JsonSerializer.Serialize(new
        {
            person.PublicId, person.IsDeleted, person.CreationPending, person.AccountNameInputRevisionsJson,
            Profile = PersonUpdateSnapshot.Capture(person) with { Notes = null, RowVersion = [] }
        }));

    internal static bool HasPersonInputs(string? json)
        => json is not null && JsonSerializer.Deserialize<AccountCreationPlanSnapshot>(json)?.PersonInputsHash is { Length: 64 };

    internal static bool AllowsIndependentNotes(string payload, UpdateIntent? intent)
    {
        if (intent?.ChangedProperties is not ["notes"]) return false;
        try
        {
            using var document = JsonDocument.Parse(payload);
            var root = document.RootElement;
            return root.TryGetProperty("operationVariant", out var variant) && variant.GetString() == AccountCreationVariant
                && root.TryGetProperty("afterJson", out var after) && after.GetString() is string json
                && HasPersonInputs(json);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { return false; }
    }

    private sealed record AccountCreationPlanSnapshot(long PersonInternalId, Guid PersonId, string PersonRowVersion,
        bool AllowReuse, Guid? MainAccountId, Guid? MainAccountRevision, AccountCreationScope[] Scope, AccountCreationTarget[] Targets,
        AccountModelSnapshot[] ReusedAccounts, CreatePersonAccountsByConnectorRequest? Request, InternalCreatePersonAccountsRequest? Plan,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PersonInputsHash = null);
    private sealed record AccountCreationScope(Guid ApplicationId, Guid ConnectorId, Guid PlatformId);
    private sealed record AccountCreationTarget(long RelationshipId, Guid ApplicationId, Guid ConnectorId, long PlatformInternalId,
        string RowVersion, string ApplicationRowVersion,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ConnectorRowVersion = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ConnectionRowVersion = null);
}
