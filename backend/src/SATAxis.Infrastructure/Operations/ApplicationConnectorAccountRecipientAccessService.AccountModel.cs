using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.AccountDiscovery;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private const string AccountModelVariant = "AccountModelProposal";

    private static SaveAccountModelRequest AccountModelRequest(Account account, string reason) => new()
    {
        RowVersion = account.RowVersion, Username = account.Username, Domain = account.Domain, IsPrivileged = account.IsPrivileged,
        Notes = account.Notes, Status = account.Status, OperationReason = reason
    };

    private Task<UseCaseResponse> SaveAccountStatusModelAsync(long personId, long accountId, string status, string reason, CancellationToken token)
        => ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var account = await _db.Accounts.SingleOrDefaultAsync(x => x.Id == accountId && x.PersonId == personId && !x.IsDeleted, ct);
            if (account is null) return UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.");
            var request = AccountModelRequest(account, reason);
            request.Status = status;
            return await SaveAccountModelCoreAsync(account, request, null, ct);
        }, token);

    public async Task<UseCaseResponse> SaveModelAsync(Guid personId, Guid accountId, SaveAccountModelRequest request,
        CancellationToken cancellationToken = default)
    {
        var submissionKey = AccountModelSubmissionKey();
        var result = await ConsoleUpdateExecution.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var account = await _db.Accounts.SingleOrDefaultAsync(x => x.PublicId == accountId && !x.IsDeleted
                && x.Person != null && x.Person.PublicId == personId && !x.Person.IsDeleted, ct);
            return account is null ? UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.")
                : await SaveAccountModelCoreAsync(account, request, null, ct, submissionKey: submissionKey);
        }, cancellationToken);
        return await CompleteAccountModelSubmissionAsync(result, cancellationToken);
    }

    private Guid? AccountModelSubmissionKey() => _db.Database.CurrentTransaction is null
        ? LocalModelChangeCatalog.SubmissionKey(_modelTasks) : null;

    private async Task<UseCaseResponse> CompleteAccountModelSubmissionAsync(UseCaseResponse result, CancellationToken ct)
    {
        if (result.Value is not AccountModelSaveResponse { Task.ApplicationStatus: ModelChangeRequestStatuses.Accepted } response)
            return result;
        var task = response.Task!;
        var tasks = RequireModelTasks();
        var applied = task.OperationType == ExecutionOperationTypes.UpdateMainAccount
            ? await GovernedCatalogCommand.ApplyAcceptedAsync(_db, tasks, task, new MainAccountService(_db, tasks, _audit).ApplyLocalSelectionAsync, ct)
            : await LocalDescriptiveModelChange.CompleteAsync(_db, tasks, _audit, task, ct);
        return UseCaseResponse.Ok(response with { Task = applied });
    }

    public async Task<UseCaseResponse> PreviewAccountModelApprovalsAsync(Guid personId, Guid accountId, SaveAccountModelRequest request,
        Guid requester, CancellationToken ct = default)
    {
        var requesterId = await ApprovalPreviewPresentation.RequireRequesterAsync(_db, requester, ct);
        var account = await _db.Accounts.SingleOrDefaultAsync(row => row.PublicId == accountId && !row.IsDeleted
            && row.Person != null && row.Person.PublicId == personId && !row.Person.IsDeleted, ct);
        return account is null ? UseCaseResponse.NotFound("No se encontró la Cuenta de la Identidad.")
            : await SaveAccountModelCoreAsync(account, request, null, ct, previewRequester: requesterId);
    }

    private async Task<UseCaseResponse> SaveAccountModelCoreAsync(Account account, SaveAccountModelRequest request,
        UpdateIntent? intent, CancellationToken ct, long? previewRequester = null, Guid? submissionKey = null)
    {
        await ConsoleUpdateExecution.RequireCurrentVersionAsync(_db.Entry(account), ct);
        ConsoleUpdateExecution.Validate(request, account.RowVersion);
        if (await ValidateAccountMutationAsync(account.Id, ct) is { } blocked) return blocked;
        if (account.AccountType != "Named") return UseCaseResponse.BadRequest("Sólo se puede editar el modelo de una Cuenta personal.");
        var before = await ReadAccountModelAsync(account, ct);
        if (request.RemovedRecipients.Any(x => x is null)
            || request.RemovedRecipients.Select(x => (x.BusinessApplicationId, x.ConnectorId)).Distinct().Count() != request.RemovedRecipients.Count)
            return UseCaseResponse.BadRequest("Los destinatarios retirados no pueden estar vacíos ni repetidos.");
        if (request.RemovedRecipients.Any(x => x.RowVersion is not { Length: 8 }))
            return UseCaseResponse.BadRequest("Debe indicar la versión original de cada vínculo que se retira.");
        var removed = request.RemovedRecipients.ToDictionary(x => (x.BusinessApplicationId, x.ConnectorId));
        if (request.AddedConnectorIds.Any(x => x == Guid.Empty)
            || request.AddedConnectorIds.Distinct().Count() != request.AddedConnectorIds.Count
            || removed.Keys.Any(x => x.BusinessApplicationId == Guid.Empty || x.ConnectorId == Guid.Empty))
            return UseCaseResponse.BadRequest("Los cambios de vínculos no pueden contener identificadores vacíos ni repetidos.");
        foreach (var removal in removed.Values)
        {
            var recipient = before.Recipients.SingleOrDefault(x => x.ApplicationId == removal.BusinessApplicationId && x.ConnectorId == removal.ConnectorId);
            if (recipient is null) return UseCaseResponse.Conflict("Uno de los destinatarios ya no pertenece a esta Cuenta.");
            UpdateVersion.RequireMatch(Convert.ToBase64String(removal.RowVersion), Convert.FromBase64String(recipient.RowVersion));
        }
        if (before.Recipients.Any(x => removed.ContainsKey((x.ApplicationId, x.ConnectorId)) && request.AddedConnectorIds.Contains(x.ConnectorId)))
            return UseCaseResponse.BadRequest("Un mismo Conector no puede agregarse y retirarse en la misma propuesta.");
        if (request.AddedConnectorIds.Count > 0 && request.Status != "Active")
            return UseCaseResponse.Conflict("Para agregar destinatarios, la Cuenta debe quedar activa en la propuesta.");
        if (request.Preparation is not null && (request.Status != "Active" || before.Status != "Active"))
            return UseCaseResponse.Conflict("La Cuenta debe estar activa para preparar sus destinatarios.");
        if (request.Preparation is not null && request.AddedConnectorIds.Contains(request.Preparation.ConnectorId))
            return UseCaseResponse.BadRequest("No se puede preparar y sincronizar los destinatarios del mismo Conector en la misma propuesta.");
        var additions = new List<AccountRecipientModelTarget>();
        try
        {
            foreach (var connectorId in request.AddedConnectorIds)
                additions.AddRange(await ResolveAccountConnectorTargetsAsync(account, connectorId, ct));
            if (request.Preparation is { } preparation)
                additions.AddRange(await ResolvePreparationTargetsAsync(account, preparation, ct));
        }
        catch (InvalidOperationException error) { return UseCaseResponse.Conflict(error.Message); }
        var after = before with
        {
            Username = request.Username.Trim(), Domain = string.IsNullOrWhiteSpace(request.Domain) ? null : request.Domain.Trim(),
            IsPrivileged = request.IsPrivileged, Notes = request.Notes?.Trim() ?? "", Status = request.Status,
            IsMainAccount = request.MainAccountChange?.IsMainAccount ?? before.IsMainAccount,
            Recipients = before.Recipients.Where(x => !removed.ContainsKey((x.ApplicationId, x.ConnectorId))).Concat(additions).OrderBy(x => x.RelationshipId).ToArray()
        };
        if (request.MainAccountChange is { } main && (main.CurrentMainAccountId != before.CurrentMainAccountId
            || main.CurrentMainAccountRevision != before.CurrentMainAccountRevision))
            return UseCaseResponse.Conflict("La selección de Cuenta principal cambió. Recargue los datos antes de guardar.");
        return await PrepareAccountModelChangeAsync(account, before, after, request.OperationReason ?? string.Empty, intent, ct,
            previewRequester: previewRequester, submissionKey: submissionKey);
    }

    private async Task<UseCaseResponse> PrepareAccountModelChangeAsync(Account account, AccountModelSnapshot before,
        AccountModelSnapshot after, string reason, UpdateIntent? intent, CancellationToken ct, string? summary = null,
        long? previewRequester = null, Guid? submissionKey = null)
    {
        var operations = AccountModelOperations(before, after);
        if (operations.Count == 0)
            return previewRequester.HasValue ? UseCaseResponse.Ok(new ApprovalPreviewDto([]))
                : UseCaseResponse.Ok(new AccountModelSaveResponse(account.PublicId, false, null));
        var required = await RequireAccountOperationsAsync(operations,
            operations.Contains(ExecutionOperationTypes.UpdateConnectors, StringComparer.Ordinal), ct);
        var scopes = operations.Select(operation => new ModelChangePolicyScope(nameof(Account), operation)).ToArray();
        try { RequireAccountRecipientShape(before, after); await ValidateAccountModelAsync(account, before, after, null, ct); }
        catch (InvalidOperationException error) { return UseCaseResponse.Conflict(error.Message); }
        var beforeJson = JsonSerializer.Serialize(before);
        var afterJson = JsonSerializer.Serialize(after);
        if (previewRequester is long requester)
        {
            var item = new ExecutionQueueItem
            {
                EntityType = nameof(Account), EntityId = account.Id, JobType = ExecutionQueueTypes.AccessModelReconciliation,
                OperationType = operations[0], RequestedBySysUserId = requester,
                PayloadJson = JsonSerializer.Serialize(new { beforeJson, afterJson })
            };
            return UseCaseResponse.Ok(await new ModelApprovalPreview(_db).ReadAsync(item, scopes, ct));
        }
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(_db, scopes, false, ct);
        try { reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode) ?? string.Empty; }
        catch (System.ComponentModel.DataAnnotations.ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        if (submissionKey is Guid key && before.Notes != after.Notes
            && SameAccountModelJson(JsonSerializer.Serialize(before with { Notes = after.Notes }), afterJson))
        {
            var noteIntent = intent ?? new UpdateIntent(["notes"], ["notes"]);
            var local = await LocalDescriptiveModelChange.PrepareNotesAsync(_db, RequireModelTasks(), _audit, account,
                after.Notes, noteIntent, reason, key, ct);
            return UseCaseResponse.Ok(new AccountModelSaveResponse(account.PublicId, true, local));
        }
        if (submissionKey is Guid mainKey && before.IsMainAccount != after.IsMainAccount
            && SameAccountModelJson(JsonSerializer.Serialize(before with { IsMainAccount = after.IsMainAccount }), afterJson))
        {
            var result = await new MainAccountService(_db, RequireModelTasks(), _audit).PrepareChangeAsync(before.PersonId,
                new ChangeMainAccountRequest
                {
                    AccountId = account.PublicId, RowVersion = account.RowVersion, IsMainAccount = after.IsMainAccount,
                    CurrentMainAccountId = before.CurrentMainAccountId, CurrentMainAccountRevision = before.CurrentMainAccountRevision,
                    OperationReason = reason
                }, mainKey, ct);
            return result.Value is AccessChangeTaskDto selection
                ? UseCaseResponse.Ok(new AccountModelSaveResponse(account.PublicId, true, selection)) : result;
        }
        var policies = new List<ResolvedActionGovernancePolicy>();
        foreach (var operation in operations)
            policies.Add(await ActionGovernancePolicyResolver.ResolveAsync(_db, nameof(Account), operation, ct));
        var immediate = policies.All(x => x.ExecutionMode == ActionExecutionModes.Immediate);
        if (immediate)
        {
            await ModelChangeAdmissionGuard.RequireWriteAsync(_db, nameof(Account), account.Id, ct, intent);
            if (before.Status != after.Status && after.Status == "Inactive")
                return await ApplyImmediateAccountDeactivationAsync(account, before, after, reason, intent, ct);
            if (!operations.Any(operation => operation is ExecutionOperationTypes.Activate or ExecutionOperationTypes.UpdateConnectors)
                || !await AccountModelNeedsContinuationAsync(account, before, after, ct))
            {
                await ApplyAccountModelCoreAsync(account, before, after, reason, null, intent, ct);
                return UseCaseResponse.Ok(new AccountModelSaveResponse(account.PublicId, true, null));
            }
        }
        var response = await RequireModelTasks().PrepareEntityAsync(new(nameof(Account), account.Id,
            ExecutionQueueTypes.AccessModelReconciliation, operations[0], summary ?? $"Guardar modelo de la Cuenta {account.Username}",
            reason, beforeJson, afterJson, [account.PersonId!.Value],
            OperationVariant: AccountModelVariant, UpdateIntent: intent, BaseRowVersion: Convert.ToBase64String(account.RowVersion),
            OperationTypes: operations, RequiredResourcePermissionKeys: required), ct);
        if ((int)response.Status >= 400 || response.Value is not AccessChangeTaskDto task) return response;
        var internalTaskId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).Where(row => row.PublicId == task.Id).Select(row => row.Id).SingleAsync(ct);
        await CaptureAccountModelAccessScopeAsync(account, before, after, internalTaskId, ct);
        if (immediate)
        {
            var inline = await _db.ExecutionQueueItems.SingleAsync(row => row.Id == internalTaskId, ct);
            inline.Status = ExecutionQueueStatuses.Running; inline.StartedAt = DateTimeOffset.UtcNow; await _db.SaveChangesAsync(ct);
            await ApplyAccountModelCoreAsync(account, before, after, reason, internalTaskId, intent, ct);
            var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(row => row.ExecutionQueueItemId == internalTaskId, ct);
            snapshot.AppliedAt = DateTimeOffset.UtcNow;
            snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson);
            inline.Status = ExecutionQueueStatuses.Completed; inline.FinishedAt = DateTimeOffset.UtcNow; await _db.SaveChangesAsync(ct);
            return UseCaseResponse.Ok(new AccountModelSaveResponse(account.PublicId, true, null));
        }
        await _audit.WriteCapturedOperationReasonAsync("RequestAccountModelChange", nameof(Account), account.PublicId, before,
            new { Proposed = after, TaskId = task.Id, UpdateIntent = intent }, justification: reason,
            required: requirements.EffectiveMode == OperationReasonMode.Required, cancellationToken: ct,
            message: "Se registró la propuesta completa de Cuenta; el modelo efectivo espera todas sus aprobaciones y su aplicación.");
        return UseCaseResponse.Ok(new AccountModelSaveResponse(account.PublicId, true, task));
    }

    public Task ApplyModelByInternalIdAsync(long internalTaskId, CancellationToken cancellationToken = default)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .SingleAsync(x => x.Id == internalTaskId && !x.IsDeleted, ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (payload.RootElement.GetProperty("operationVariant").GetString() == AccountDeactivationContinuation)
            {
                await ContinueAccountDeactivationAsync(task, ct);
                return;
            }
            if (task.EntityType != nameof(Account) || task.JobType != ExecutionQueueTypes.AccessModelReconciliation
                || task.Status != ExecutionQueueStatuses.Running || !task.EntityId.HasValue
                || payload.RootElement.GetProperty("operationVariant").GetString() != AccountModelVariant)
                throw new InvalidOperationException("La tarea no autoriza aplicar el modelo de Cuenta.");
            var snapshot = await _db.AccessChangeEntitySnapshots.SingleAsync(x => x.ExecutionQueueItemId == internalTaskId && !x.IsDeleted, ct);
            if (snapshot.EntityType != nameof(Account) || snapshot.EntityId != task.EntityId
                || !SameAccountModelJson(snapshot.BeforeJson, payload.RootElement.GetProperty("beforeJson").GetString()!)
                || !SameAccountModelJson(snapshot.AfterJson, payload.RootElement.GetProperty("afterJson").GetString()!))
                throw new InvalidOperationException("La propuesta de Cuenta no coincide con la tarea aprobada.");
            var before = ReadAccountModelSnapshot(snapshot.BeforeJson);
            var after = ReadAccountModelSnapshot(snapshot.AfterJson);
            if (before.AccountInternalId != task.EntityId || after.AccountInternalId != before.AccountInternalId
                || before.AccountId != after.AccountId || before.PersonInternalId != after.PersonInternalId
                || before.PersonId != after.PersonId || before.TechnicalPlatformId != after.TechnicalPlatformId
                || before.TargetIdentityRevision != after.TargetIdentityRevision
                || before.CurrentMainAccountId != after.CurrentMainAccountId || before.CurrentMainAccountRevision != after.CurrentMainAccountRevision)
                throw new InvalidOperationException("La propuesta no puede sustituir la identidad ni el origen de la Cuenta.");
            RequireAccountRecipientShape(before, after);
            var operations = AccountModelOperations(before, after);
            ModelChangeOperations.RequireCoverage(payload.RootElement, operations, task.OperationType);
            if (operations.Count == 0) throw new InvalidOperationException("La propuesta de Cuenta no contiene cambios.");
            if (snapshot.AppliedAt.HasValue) return;
            await ModelChangeApprovalGate.RequireAsync(_db, internalTaskId, ct);
            if (await ModelReconciliationCheckpointReader.ReadAsync(_db, task, ct) is null)
                throw new InvalidOperationException("La propuesta de Cuenta no conserva el alcance autorizado de reconciliación.");
            var account = await _db.Accounts.SingleAsync(x => x.Id == task.EntityId && !x.IsDeleted && x.PersonId == before.PersonInternalId, ct);
            UpdateVersion.RequireMatch(payload.RootElement.GetProperty("baseRowVersion").GetString(), account.RowVersion);
            var current = await ReadAccountModelAsync(account, ct);
            current = current with { Incident = before.Incident };
            if (before.IsMainAccount == after.IsMainAccount)
                current = current with { CurrentMainAccountId = before.CurrentMainAccountId, CurrentMainAccountRevision = before.CurrentMainAccountRevision };
            if (!SameAccountModelJson(JsonSerializer.Serialize(current), snapshot.BeforeJson))
                throw new InvalidOperationException("La Cuenta, sus vínculos o la selección principal cambiaron después de solicitar la aprobación.");
            await ValidateAccountModelAsync(account, before, after, internalTaskId, ct);
            var intent = payload.RootElement.TryGetProperty("updateIntent", out var update) && update.ValueKind != JsonValueKind.Null
                ? update.Deserialize<UpdateIntent>(ConsoleUpdateExecution.Json) : null;
            await ApplyAccountModelCoreAsync(account, before, after,
                payload.RootElement.GetProperty("reason").GetString() ?? string.Empty, internalTaskId, intent, ct);
            snapshot.AppliedAt = DateTimeOffset.UtcNow;
            snapshot.EffectiveSnapshotHash = ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(snapshot.AfterJson);
            await _db.SaveChangesAsync(ct);
        }, cancellationToken, IsolationLevel.Serializable);

    private async Task ValidateAccountModelAsync(Account account, AccountModelSnapshot before, AccountModelSnapshot after, long? taskId, CancellationToken ct)
    {
        if (before.Incident is not null) await ValidateAccountRecipientIncidentAsync(account, before, after, ct);
        if (after.Username.Length == 0 || after.Username.Length > 450 || after.Status is not ("Active" or "Inactive"))
            throw new InvalidOperationException("La propuesta contiene un nombre o estado de Cuenta no válido.");
        if ((before.Username != after.Username || before.Domain != after.Domain)
            && !(await AccountIdentityCorrectionPolicy.EligibleAsync(_db, [account.Id], ct)).Contains(account.Id))
            throw new InvalidOperationException(AccountIdentityCorrectionPolicy.BlockedMessage);
        var normalized = after.Username.ToUpperInvariant();
        if (before.Username != after.Username || before.Domain != after.Domain)
        {
            var connectorIds = await _db.AccountTechnicalConnections.IgnoreQueryFilters().Where(identity => identity.AccountId == account.Id)
                .Select(identity => identity.ConnectorId).ToArrayAsync(ct);
            if (await (from identity in _db.AccountTechnicalConnections.IgnoreQueryFilters()
                       join other in _db.Accounts.IgnoreQueryFilters() on identity.AccountId equals other.Id
                       where other.Id != account.Id
                           && connectorIds.Contains(identity.ConnectorId) && other.NormalizedUsername == normalized
                           && other.Domain == after.Domain
                       select other.Id).AnyAsync(ct))
                throw new InvalidOperationException("Ya existe otra Cuenta con ese nombre y dominio en uno de sus Conectores.");
        }
        if (before.Status != after.Status && after.Status == "Active")
        {
            var targets = after.Recipients.Where(x => ActiveEntityStatuses.Contains(x.Status)).ToArray();
            if (targets.Length == 0) throw new InvalidOperationException("La Cuenta no puede activarse sin Aplicaciones activas asociadas.");
            var calculation = await _effectiveAccess.CalculateAsync(before.PersonInternalId, DateTimeOffset.UtcNow, ct)
                ?? throw new InvalidOperationException("No se pudo calcular el acceso esperado de la Identidad.");
            foreach (var target in targets)
            {
                var relation = await _db.BusinessApplicationConnectors.AsNoTracking().SingleAsync(x => x.Id == target.RelationshipId && !x.IsDeleted, ct);
                if (!(await ResolveExpectedPhysicalAccessForConnectorAsync(calculation, relation.BusinessApplicationId,
                    account.TechnicalPlatformId, relation.ConnectorId, account.Id, TechnicalPermissionOperationTypes.Grant, ct)).HasTargets)
                    throw new InvalidOperationException("Una de las Aplicaciones propuestas ya no tiene acceso esperado para la Identidad.");
            }
        }
        if (before.IsMainAccount != after.IsMainAccount)
        {
            var previousId = await _db.Accounts.Where(x => x.PublicId == before.CurrentMainAccountId && !x.IsDeleted).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
            if ((await MainAccountService.FindBlockingTasksAsync(_db, before.PersonInternalId, previousId, taskId, ct)).Length > 0
                || (await MainAccountService.FindBlockingTasksAsync(_db, before.PersonInternalId, account.Id, taskId, ct)).Length > 0)
                throw new InvalidOperationException("Otra solicitud pendiente afecta a la Cuenta principal de la Identidad.");
            if (after.IsMainAccount && await MainAccountService.HasIdentityConflictAsync(_db, account.Id, ct))
                throw new InvalidOperationException("La Cuenta tiene un conflicto de identidad y no puede seleccionarse como principal.");
        }
        var additions = after.Recipients.Where(x => !before.Recipients.Any(y => y.RelationshipId == x.RelationshipId)).ToArray();
        foreach (var connector in additions.GroupBy(x => (x.ConnectorId, x.PrepareOnly)))
        {
            if (before.Incident is not null) continue; // La incidencia gobierna sólo su destino exacto.
            var current = connector.Key.PrepareOnly
                ? await ResolvePreparationTargetsAsync(account, new(connector.Key.ConnectorId, connector.Select(x => x.ApplicationId).ToArray()), ct)
                : await ResolveAccountConnectorTargetsAsync(account, connector.Key.ConnectorId, ct);
            if (!current.Select(x => (x.RelationshipId, x.PreparationVersions)).ToHashSet()
                .SetEquals(connector.Select(x => (x.RelationshipId, x.PreparationVersions))))
                throw new InvalidOperationException("Cambiaron las Aplicaciones del Conector. Debe revisar una propuesta nueva.");
        }
    }

    private async Task ApplyAccountModelCoreAsync(Account account, AccountModelSnapshot before, AccountModelSnapshot after,
        string reason, long? taskId, UpdateIntent? intent, CancellationToken ct, bool deferDeactivation = false)
    {
        var reasonContext = await AccountReasonContextAsync(taskId, reason, ct);
        if (before.Username != after.Username || before.Domain != after.Domain)
        {
            var identities = await _db.AccountTechnicalConnections.Where(x => x.AccountId == account.Id && !x.IsDeleted).ToArrayAsync(ct);
            var previous = identities.Select(x => new { x.Id, x.ConnectorId, x.ExternalAccountIdType, x.ExternalScope,
                x.ResolutionStatus, x.ObservedAccountName,
                x.ObservedStatus, x.LastReconciledAt, x.LastOperationStatus, x.ResolutionEvidenceJson }).ToArray();
            foreach (var identity in identities)
            {
                identity.ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.PendingResolution;
                identity.ExternalAccountId = null; identity.ExternalAccountIdType = null; identity.ExternalScope = null;
                identity.ObservedAccountName = null; identity.ObservedStatus = null;
                identity.LastReconciledAt = null; identity.LastOperationStatus = null;
                identity.ResolutionEvidenceJson = "{}";
            }
            await _audit.WriteAsync("AccountIdentityCorrected", nameof(Account), account.PublicId,
                oldValues: new { before.Username, before.Domain, Identities = previous },
                newValues: new { after.Username, after.Domain, TaskId = taskId }, justification: reason,
                cancellationToken: ct, message: "Se corrigió la identificación lógica de una Cuenta nunca resuelta. Debe verificarse nuevamente antes de aplicar accesos.");
        }
        account.Username = after.Username; account.Domain = after.Domain;
        account.IsPrivileged = after.IsPrivileged; account.Notes = after.Notes; account.NormalizeUsername();
        await _db.SaveChangesAsync(ct);
        var person = await _db.Persons.SingleAsync(x => x.Id == before.PersonInternalId && !x.IsDeleted, ct);
        var removedIds = before.Recipients.Where(x => !after.Recipients.Any(y => y.RelationshipId == x.RelationshipId)).Select(x => x.Id).ToArray();
        var removed = await _db.ApplicationConnectorAccountRecipients.Include(x => x.BusinessApplicationConnector)
            .Include(x => x.AccountTechnicalConnection).Where(x => removedIds.Contains(x.Id) && !x.IsDeleted).ToArrayAsync(ct);
        foreach (var link in removed) await StartRetirementAsync(person, account, link, reason, ct, reasonContext, taskId);
        var additions = after.Recipients.Where(x => !before.Recipients.Any(y => y.RelationshipId == x.RelationshipId)
            || x.RelationshipId == before.Incident?.RelationshipId).GroupBy(x => x.PrepareOnly).ToArray();
        if (additions.Length > 0)
        {
            account.Status = after.Status;
            await _db.SaveChangesAsync(ct);
            foreach (var addition in additions)
                RequireAccountModelSuccess(await ApplyRecipientAssignmentsAsync(person.Id,
                    new(account.Id, addition.Select(x => x.RelationshipId).ToArray(), reason,
                        before.Incident is null ? ApplicationConnectorAccountRecipientSelectionSources.Manual
                            : ApplicationConnectorAccountRecipientSelectionSources.IncidentResolution,
                        before.Incident?.Id, PrepareOnly: addition.Key), ct, taskId, applyingModel: true));
        }
        if (before.Status != after.Status)
        {
            if (deferDeactivation)
            {
                account.Status = "Inactive";
                await _db.SaveChangesAsync(ct);
                await CancelPendingGrantTasksForInactiveAccountAsync(account.Id, await ActiveAccountTechnicalConnectionIdsAsync(account.Id, ct), ct);
                await WriteAccountLifecycleAuditAsync("AccountDeactivated", account, reason,
                    "Cuenta desactivada; revisión de accesos pendiente en Worker.", taskId, ct);
            }
            else RequireAccountModelSuccess(after.Status == "Active"
                ? await ApplyAccountActivationAsync(person.Id, account.Id, new(reason), ct, taskId, validateActive: true, applyingModel: true)
                : await ApplyAccountDeactivationAsync(person.Id, account.Id, new(reason), ct, taskId, applyingModel: true));
        }
        if (before.IsMainAccount != after.IsMainAccount)
        {
            var previous = await _db.Accounts.SingleOrDefaultAsync(x => x.PersonId == person.Id && x.IsMainAccount && !x.IsDeleted, ct);
            if (previous is not null && previous.Id != account.Id)
            {
                previous.IsMainAccount = false;
                await _db.SaveChangesAsync(ct);
            }
            account.IsMainAccount = after.IsMainAccount;
            await _db.SaveChangesAsync(ct);
        }
        var applied = new { Model = after, TaskId = taskId, UpdateIntent = intent };
        if (taskId.HasValue)
        {
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(item => item.Id == taskId.Value && !item.IsDeleted)
                .Select(item => new { item.PublicId, item.PayloadJson }).SingleAsync(ct);
            var context = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea de Cuenta no conserva la procedencia del Motivo.");
            await _audit.WriteOperationReasonAsync("ApplyAccountModelChange", nameof(Account), account.PublicId, before,
                applied, reason, context, cancellationToken: ct,
                message: "Se aplicó el cambio completo del modelo de Cuenta. Los retiros conservan su verificación gobernada.");
        }
        else
            await _audit.WriteCapturedOperationReasonAsync("ApplyAccountModelChange", nameof(Account), account.PublicId, before,
                applied, reason, cancellationToken: ct,
                message: "Se aplicó el cambio completo del modelo de Cuenta. Los retiros conservan su verificación gobernada.");
        var operations = AccountModelOperations(before, after);
        var consequences = taskId.HasValue && (await _db.AccessRemediationTaskOrigins.AnyAsync(origin => origin.ExecutionQueueItemId == taskId.Value, ct)
            || await ExecutionQueueDependencyQuery.ReadCommitted(_db).AnyAsync(child => child.ParentExecutionQueueItemId == taskId.Value && !child.IsDeleted, ct)
            || await _db.ApplicationConnectorAccountRecipients.AnyAsync(recipient => removedIds.Contains(recipient.Id)
                && !recipient.IsDeleted && recipient.Status == RecipientRetirementSnapshot.Retiring, ct));
        string? factTitle = null;
        if (operations.SequenceEqual([ExecutionOperationTypes.UpdateConnectors]) && removedIds.Length == 1 && additions.Length == 0)
        {
            var destinationId = before.Recipients.Single(x => x.Id == removedIds[0]).ApplicationId;
            var destination = await _db.BusinessApplications.IgnoreQueryFilters().Where(x => x.PublicId == destinationId).Select(x => x.Name).SingleOrDefaultAsync(ct);
            factTitle = "Vínculo de la " + SATAxis.Application.Notifications.NotificationEventTitles.Named("Cuenta", account.Username)
                + " con " + SATAxis.Application.Notifications.NotificationEventTitles.Text(destination, 120) + " retirado";
        }
        if (!deferDeactivation)
            await FormalCatalogNotice.CaptureAsync(_db, account, operations, consequences ? [person.Id] : [], ct, taskId,
                retirementRecipientIds: removedIds, factTitle: factTitle,
                accountFinalOnly: operations.SequenceEqual([ExecutionOperationTypes.UpdateConnectors])
                    && removedIds.Length == 0 && additions.Length > 0 && additions.All(addition => addition.Key)
                    && before.Incident is null && after.Incident is null);
    }

    private async Task<OperationReasonContext> AccountReasonContextAsync(long? taskId, string reason, CancellationToken ct)
    {
        if (taskId.HasValue)
        {
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .Where(item => item.Id == taskId.Value && !item.IsDeleted)
                .Select(item => new { item.PublicId, item.PayloadJson }).SingleAsync(ct);
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var savedReason = payload.RootElement.TryGetProperty("reason", out var saved)
                ? saved.GetString() ?? string.Empty : string.Empty;
            if (!string.Equals(savedReason.Trim(), reason.Trim(), StringComparison.Ordinal))
                throw new InvalidOperationException("La tarea de Cuenta no conserva el mismo Motivo que su efecto derivado.");
            return OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId)
                ?? throw new InvalidOperationException("La tarea de Cuenta no conserva la procedencia del Motivo.");
        }
        var user = _requester?.SysUserPublicId;
        var hasReason = !string.IsNullOrWhiteSpace(reason);
        return new(hasReason ? user.HasValue ? "HumanCaptured" : "Unknown" : "Absent",
            user.HasValue ? "Human" : "Unknown", user,
            hasReason ? user.HasValue ? "Human" : "Unknown" : "None", hasReason ? user : null,
            null, false);
    }

    private async Task<AccountModelSnapshot> ReadAccountModelAsync(Account account, CancellationToken ct)
    {
        var personId = await _db.Persons.Where(x => x.Id == account.PersonId && !x.IsDeleted).Select(x => x.PublicId).SingleAsync(ct);
        var main = await _db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.PersonId == account.PersonId && x.IsMainAccount && !x.IsDeleted, ct);
        var recipients = await _db.ApplicationConnectorAccountRecipients.AsNoTracking()
            .Where(x => !x.IsDeleted && x.PersonId == account.PersonId && !x.AccountTechnicalConnection.IsDeleted
                && x.AccountTechnicalConnection.AccountId == account.Id)
            .Select(x => new { x.Id, x.RowVersion, x.BusinessApplicationConnectorId, x.AccountTechnicalConnectionId,
                ApplicationId = x.BusinessApplicationConnector.BusinessApplication.PublicId,
                ConnectorId = x.BusinessApplicationConnector.Connector.PublicId, x.Status, x.SelectionSource }).ToArrayAsync(ct);
        return new(account.Id, account.PublicId, account.PersonId!.Value, personId, account.TechnicalPlatformId,
            account.IdentityRevision, main?.PublicId, main?.IdentityRevision, account.IsMainAccount,
            account.Username, string.IsNullOrWhiteSpace(account.Domain) ? null : account.Domain.Trim(), account.IsPrivileged,
            account.Notes ?? "", account.Status,
            recipients.Select(x => new AccountRecipientModelTarget(x.Id, Convert.ToBase64String(x.RowVersion), x.BusinessApplicationConnectorId,
                x.AccountTechnicalConnectionId, x.ApplicationId, x.ConnectorId, x.Status, x.SelectionSource)).OrderBy(x => x.RelationshipId).ToArray());
    }

    private async Task<IReadOnlyList<AccountRecipientModelTarget>> ResolveAccountConnectorTargetsAsync(Account account, Guid connectorId, CancellationToken ct)
    {
        var workspace = await BuildWorkspaceAsync(account.PersonId!.Value, DateTimeOffset.UtcNow, ct);
        var platformId = await _db.TechnicalPlatforms.Where(x => x.Id == account.TechnicalPlatformId).Select(x => x.PublicId).SingleAsync(ct);
        var covered = workspace.Items.Where(x => ActiveEntityStatuses.Contains(x.Status)).Select(x => (x.BusinessApplicationId, x.ConnectorId)).ToHashSet();
        var expected = workspace.ExpectedAccess.Where(x => x.TechnicalPlatformId == platformId && x.ConnectorId == connectorId
            && !covered.Contains((x.BusinessApplicationId, x.ConnectorId))).Select(x => x.BusinessApplicationId).Distinct().ToArray();
        if (expected.Length == 0) throw new InvalidOperationException("El Conector no tiene Aplicaciones pendientes con acceso esperado para esta Cuenta.");
        var targets = await _db.BusinessApplicationConnectors.AsNoTracking().Where(x => !x.IsDeleted
            && !x.BusinessApplication.IsDeleted && x.BusinessApplication.Status == "Active"
            && !x.Connector.IsDeleted && ActiveEntityStatuses.Contains(x.Connector.Status)
            && x.Connector.PublicId == connectorId && x.Connector.TechnicalConnection.TechnicalPlatformId == account.TechnicalPlatformId
            && expected.Contains(x.BusinessApplication.PublicId))
            .Select(x => new AccountRecipientModelTarget(0, "", x.Id, 0, x.BusinessApplication.PublicId,
                x.Connector.PublicId, "Active", ApplicationConnectorAccountRecipientSelectionSources.Manual, false, null)).ToArrayAsync(ct);
        if (targets.Length != expected.Length) throw new InvalidOperationException("La composición del Conector cambió. Recargue los datos y revise la propuesta.");
        return targets;
    }

    private async Task<bool> PendingAccountModelTaskAsync(long accountId, long? ignoredTaskId, CancellationToken ct)
        => await ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().AnyAsync(x => !x.IsDeleted && x.Id != ignoredTaskId
            && x.EntityType == nameof(Account) && x.EntityId == accountId && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Queued
                || x.Status == ExecutionQueueStatuses.Retry || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed)
            && !_db.AccessChangeEntitySnapshots.Any(s => s.ExecutionQueueItemId == x.Id && !s.IsDeleted && s.AppliedAt.HasValue), ct);

    private static IReadOnlyList<string> AccountModelOperations(AccountModelSnapshot before, AccountModelSnapshot after)
    {
        var operations = new List<string>();
        if (before.Username != after.Username || before.Domain != after.Domain || before.IsPrivileged != after.IsPrivileged
            || before.Notes != after.Notes) operations.Add(ExecutionOperationTypes.UpdateAttributes);
        if (before.IsMainAccount != after.IsMainAccount) operations.Add(ExecutionOperationTypes.UpdateMainAccount);
        if (before.Status != after.Status) operations.Add(after.Status == "Active" ? ExecutionOperationTypes.Activate : ExecutionOperationTypes.Deactivate);
        if (after.Incident is not null || !before.Recipients.Select(x => x.RelationshipId).ToHashSet()
            .SetEquals(after.Recipients.Select(x => x.RelationshipId))) operations.Add(ExecutionOperationTypes.UpdateConnectors);
        return operations;
    }

    private static void RequireAccountModelSuccess(UseCaseResponse response)
    {
        if ((int)response.Status >= 400)
        {
            var detail = JsonSerializer.SerializeToElement(response.Value);
            throw new InvalidOperationException(detail.ValueKind == JsonValueKind.Object && detail.TryGetProperty("message", out var message)
                ? message.GetString() : "No se pudo aplicar el cambio completo de Cuenta.");
        }
    }
    private static bool SameAccountModelJson(string left, string right)
        => ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(left) == ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(right);
    private static AccountModelSnapshot ReadAccountModelSnapshot(string json) => JsonSerializer.Deserialize<AccountModelSnapshot>(json)
        ?? throw new InvalidOperationException("La fotografía del modelo de Cuenta no es válida.");

    private sealed record AccountModelSnapshot(long AccountInternalId, Guid AccountId, long PersonInternalId, Guid PersonId, long TechnicalPlatformId,
        Guid TargetIdentityRevision, Guid? CurrentMainAccountId, Guid? CurrentMainAccountRevision, bool IsMainAccount,
        string Username, string? Domain, bool IsPrivileged, string Notes, string Status, IReadOnlyList<AccountRecipientModelTarget> Recipients,
        AccountRecipientIncident? Incident = null);
    private sealed record AccountRecipientModelTarget(long Id, string RowVersion, long RelationshipId, long IdentityId,
        Guid ApplicationId, Guid ConnectorId, string Status, string SelectionSource,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool PrepareOnly = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RecipientPreparationVersions? PreparationVersions = null);

    private sealed record RecipientPreparationVersions(string Relationship, string Application, string Connector, string Connection);
}
