using System.Data;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private const string AutomaticAccountResolutionSource = "SATAxis.LogicalAccountAutomation";

    private Task<bool> IsAutomaticAccountResolutionEnabledAsync(CancellationToken ct)
        => _db.SystemParameters.AsNoTracking().AnyAsync(parameter => parameter.Key == LogicalAccountRecipientPolicy.ActionKey
            && parameter.Value == LogicalAccountRecipientPolicy.AttemptAutomatic, ct);

    private static IReadOnlyDictionary<(Guid Application, Guid Connector), AcceptedLogicalAccountDecision>? ReadExplicitAccountDecisions(
        ExecutionQueueItem? origin)
    {
        if (origin is null || !FormalLogicalAccountCause.Supports(origin)) return null;
        using var payload = JsonDocument.Parse(origin.PayloadJson);
        var decisions = payload.RootElement.TryGetProperty("logicalAccountDecisions", out var rows)
            && rows.ValueKind == JsonValueKind.Array ? rows.Deserialize<AcceptedLogicalAccountDecision[]>()
            : AgileAssignmentAccountChoices.Read(origin)?.Decisions;
        return decisions?.ToDictionary(row => (row.ApplicationId, row.ConnectorId));
    }

    private async Task ScheduleLogicalAccountResolutionAsync(FormalLogicalAccountCause cause, ExecutionQueueItem origin,
        ExecutionQueueItem evaluation, AccessDeviation incident, CancellationToken ct)
    {
        var registrationId = cause.RegistrationId(origin.PublicId);
        var id = FormalLogicalAccountCause.AutomationId(registrationId);
        if (_db.ExecutionQueueItems.Local.Any(item => item.PublicId == id)
            || await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AnyAsync(item => item.PublicId == id, ct))
            return;
        _db.ExecutionQueueItems.Add(new ExecutionQueueItem
        {
            PublicId = id, JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement, QueueName = ExecutionQueueNames.IamAccess,
            RequestSource = AutomaticAccountResolutionSource, EntityType = nameof(AccessDeviation), EntityId = incident.Id,
            OperationType = ExecutionOperationTypes.Create, OperationVersion = FormalLogicalAccountCause.Version,
            ParentExecutionQueueItemId = evaluation.Id, Status = ExecutionQueueStatuses.Queued,
            CorrelationId = origin.CorrelationId,
            AvailableAt = DateTimeOffset.UtcNow, MaxAttempts = 3,
            PayloadJson = JsonSerializer.Serialize(new { registrationId }),
            ProgressMessage = "En espera de la evaluación del acceso para resolver la Cuenta lógica."
        });
    }

    public async Task<LogicalAccountAutomationResult> ResolveLogicalAccountRequirementByInternalIdAsync(long internalTaskId, CancellationToken cancellationToken = default)
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct, retryBeforeBusiness: true);
            var task = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [internalTaskId]).AsNoTracking().SingleAsync(item =>
                !item.IsDeleted && item.JobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement
                && item.Status == ExecutionQueueStatuses.Running && item.OperationVersion == FormalLogicalAccountCause.Version, ct);
            if (task.RequestSource == ScheduledLogicalAccountPreparation.Source)
                return await PrepareScheduledLogicalAccountAsync(task, ct);
            if (task.RequestSource == SynchronizationAccountRecoverySource)
                return await RecoverSynchronizationAccountsAsync(task, ct);
            if (task.RequestSource != AutomaticAccountResolutionSource || task.EntityType != nameof(AccessDeviation))
                throw new InvalidOperationException("El trabajo no autoriza resolver una necesidad de Cuenta.");
            using var payload = JsonDocument.Parse(task.PayloadJson);
            var registrationId = payload.RootElement.GetProperty("registrationId").GetGuid();
            if (task.PublicId != FormalLogicalAccountCause.AutomationId(registrationId))
                throw new InvalidOperationException("La resolución de Cuenta no corresponde a la necesidad registrada.");
            var registration = await ReadLogicalAccountRegistrationAsync(registrationId, ct);
            var cause = FormalLogicalAccountCause.Read(registration);
            if (registration.EntityId != task.EntityId || task.ParentExecutionQueueItemId != cause.EvaluationTaskId)
                throw new InvalidOperationException("La resolución de Cuenta no coincide con la incidencia y evaluación registradas.");
            var incident = await _db.AccessDeviations.AsNoTracking().SingleOrDefaultAsync(row => row.Id == task.EntityId, ct);
            if (incident is null || !ActiveRecipientAccountDeviationStatuses.Contains(incident.Status))
                return new LogicalAccountAutomationResult("AlreadyResolved", "La incidencia de Cuenta ya no requiere intervención.", incident?.PublicId);
            var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [registration.ParentExecutionQueueItemId!.Value])
                .AsNoTracking().SingleAsync(item => !item.IsDeleted, ct);
            if (!(await cause.ReadEffectiveScopeAsync(_db, origin, null, ct)).HasTechnicalTargets)
            {
                await CloseObsoleteLogicalAccountCauseAsync(registration, cause, ct);
                return new("NoLongerRequired", "La causa dejó de justificar la preparación de Cuenta; no se generaron otorgamientos.", incident.PublicId);
            }
            var existingProposal = await ReadPendingLogicalAccountProposalAsync(cause.PersonId, registrationId, ct);
            if (existingProposal.HasValue) return PendingAutomaticAccountApplication(incident.PublicId, existingProposal.Value);
            if (await ReadPendingAccountCreationAsync(_db, cause.PersonId, null, ct) is { } blocker)
                return WaitingForAccountApplication(blocker, incident.PublicId);
            var result = await BuildLogicalAccountCreationAsync(registration,
                new(registrationId, incident.Id, Convert.ToBase64String(incident.RowVersion),
                    await ReadLogicalAccountCauseIdsAsync(cause.PersonId, cause.RelationshipId, ct)), ct);
            if (result.Value is LogicalAccountAutomationResult waiting) return waiting with { DeviationId = incident.PublicId };
            if (result.Value is PersonAccountCreationResponse created)
                return created.Task is not null
                    ? PendingAutomaticAccountApplication(incident.PublicId, created.Task.Id)
                    : new("Resolved", "Se aplicó la resolución de Cuenta lógica y su continuación de acceso.", incident.PublicId);
            var detail = JsonSerializer.SerializeToElement(result.Value);
            var message = detail.ValueKind == JsonValueKind.Object && detail.TryGetProperty("message", out var savedMessage)
                && savedMessage.ValueKind == JsonValueKind.String ? savedMessage.GetString()! : "La incidencia requiere una selección manual.";
            await LogicalAccountRequirementNotice.CaptureAsync(_db, incident, ct);
            return new("ManualRequired", message, incident.PublicId);
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private static LogicalAccountAutomationResult PendingAutomaticAccountApplication(Guid incidentId, Guid proposalId)
        => new("AwaitingAccountApplication", "La Cuenta receptora espera la aplicación de su propuesta gobernada.", incidentId, proposalId);

    private static LogicalAccountAutomationResult WaitingForAccountApplication(ExecutionQueueItem blocker, Guid? incidentId = null)
        => new(LogicalAccountAutomationResult.WaitingForAccountApplication,
            "La preparación espera que termine el cambio de Cuenta anterior; luego volverá a validar su necesidad y la Cuenta candidata.",
            incidentId, blocker.PublicId);

    private async Task<Guid?> ReadPendingLogicalAccountProposalAsync(long personId, Guid? registrationId, CancellationToken ct,
        long? preparationTaskId = null)
    {
        var candidates = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(_db, nameof(Person), personId)
            .AsNoTracking().Where(item => !item.IsDeleted && item.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && ActiveQueueStatuses.Contains(item.Status)).Select(item => new { item.PublicId, item.PayloadJson }).ToArrayAsync(ct);
        foreach (var item in candidates.Where(row => IsAccountCreationPlan(row.PayloadJson)))
        {
            using var payload = JsonDocument.Parse(item.PayloadJson);
            var after = JsonSerializer.Deserialize<AccountCreationPlanSnapshot>(payload.RootElement.GetProperty("afterJson").GetString()!);
            if (registrationId.HasValue && after?.Plan?.RequirementResolution?.RegistrationId == registrationId
                || preparationTaskId.HasValue && after?.Plan?.PreparationTaskId == preparationTaskId) return item.PublicId;
        }
        return null;
    }

    private Task<ExecutionQueueItem> ReadLogicalAccountRegistrationAsync(Guid id, CancellationToken ct)
        => ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(item => !item.IsDeleted
            && item.PublicId == id && item.JobType == ExecutionQueueTypes.LogicalAccountRequirement
            && item.RequestSource == FormalLogicalAccountCause.RegistrationSource && item.Status == ExecutionQueueStatuses.Completed, ct);

    private async Task<UseCaseResponse> BuildLogicalAccountCreationAsync(ExecutionQueueItem registration, LogicalAccountResolutionSelection selection,
        CancellationToken ct, AccountCreationPlanSnapshot? approved = null, long? taskId = null,
        AcceptedLogicalAccountDecision? decisionOverride = null)
    {
        var cause = FormalLogicalAccountCause.Read(registration);
        if (selection.Recovery is not null)
            await RequireSynchronizationAccountRecoveryAsync(selection.Recovery, registration, ct);
        var selectedDecision = decisionOverride ?? cause.Decision;
        var explicitChoice = selectedDecision?.Mode is LogicalAccountDecisionMode.Automatic or LogicalAccountDecisionMode.Manual or LogicalAccountDecisionMode.Reuse;
        byte[]? policyVersion = null;
        if (!explicitChoice)
        {
            var connector = await _db.Connectors.AsNoTracking().Include(row => row.TechnicalConnection)
                .SingleAsync(row => row.Id == cause.ConnectorId, ct);
            var person = await _db.Persons.AsNoTracking().SingleAsync(row => row.Id == cause.PersonId, ct);
            var (_, existing, _, _) = await FindAutomaticAccountCandidateAsync(_db, person, connector, ct);
            if (existing is not null)
            {
                if (await LogicalAccountCandidates.AutomaticLinkEnabledAsync(_db, ct))
                    policyVersion = await _db.SystemParameters.AsNoTracking().Where(row => row.Key == LogicalAccountRecipientPolicy.ExistingLinkKey)
                        .Select(row => row.RowVersion).SingleOrDefaultAsync(ct) ?? [0];
            }
            else policyVersion = await _db.SystemParameters.AsNoTracking().Where(parameter =>
                    parameter.Key == LogicalAccountRecipientPolicy.ActionKey && parameter.Value == LogicalAccountRecipientPolicy.AttemptAutomatic)
                .Select(parameter => parameter.RowVersion).SingleOrDefaultAsync(ct);
        }
        if (selection.RegistrationId != registration.PublicId || registration.EntityType != nameof(AccessDeviation)
            || selection.IncidentId != registration.EntityId || !explicitChoice && policyVersion is null)
            return UseCaseResponse.Conflict("La política vigente requiere resolver la incidencia de Cuenta de forma manual.");
        var incidentVersion = await _db.AccessDeviations.AsNoTracking().Where(incident => incident.Id == selection.IncidentId
            && incident.PersonId == cause.PersonId && incident.BusinessApplicationConnectorId == cause.RelationshipId
            && RecipientAccountDeviationTypes.Contains(incident.DeviationType)
            && ActiveRecipientAccountDeviationStatuses.Contains(incident.Status)).Select(incident => incident.RowVersion).SingleOrDefaultAsync(ct);
        var causeIds = await ReadLogicalAccountCauseIdsAsync(cause.PersonId, cause.RelationshipId, ct);
        if (incidentVersion is null || Convert.ToBase64String(incidentVersion) != selection.IncidentVersion
            || !causeIds.Contains(selection.RegistrationId) || !causeIds.SequenceEqual(selection.CauseIds))
            return UseCaseResponse.Conflict("La incidencia o sus causas cambiaron. Revise la resolución de la Cuenta.");
        var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [registration.ParentExecutionQueueItemId!.Value])
            .AsNoTracking().SingleAsync(item => !item.IsDeleted, ct);
        if (!(await cause.ReadEffectiveScopeAsync(_db, origin, null, ct)).HasTechnicalTargets)
            return UseCaseResponse.Conflict("La causa original dejó de justificar el acceso. Revise la incidencia antes de preparar una Cuenta.");
        var decision = selectedDecision;
        if (selection.Recovery is { } recovery)
        {
            var refreshed = await ReadSynchronizationRecoveryDecisionAsync(cause, recovery, approved, ct);
            if (refreshed.Issue is not null) return UseCaseResponse.Conflict(refreshed.Issue);
            decision = refreshed.Decision;
        }
        return await BuildLogicalAccountPlanAsync(cause.PersonId, cause.RelationshipId, cause.ConnectorId, cause.ConnectionId,
            origin, decision, ct, approved, taskId, selection, policyVersion);
    }

    private async Task<LogicalAccountAutomationResult> PrepareScheduledLogicalAccountAsync(ExecutionQueueItem task, CancellationToken ct)
    {
        if (await ScheduledLogicalAccountPreparation.HasPreparedAsync(_db, task, ct))
            return new("AlreadyResolved", "La Cuenta lógica ya quedó preparada para esta vigencia.");
        var authority = await ScheduledLogicalAccountPreparation.ReadAuthorityAsync(_db, task.Id, ct);
        if (authority is null) return new("NoLongerRequired", "La vigencia dejó de autorizar la preparación anticipada.");
        var existing = await ReadPendingLogicalAccountProposalAsync(authority.PersonId, null, ct, task.Id);
        if (existing.HasValue) return new("AwaitingAccountApplication", "La preparación espera la aplicación del plan de Cuenta.", ApprovalTaskId: existing);
        if (await ReadPendingAccountCreationAsync(_db, authority.PersonId, null, ct) is { } blocker)
            return WaitingForAccountApplication(blocker);
        var result = await BuildScheduledLogicalAccountPlanAsync(authority, ct);
        if (result.Value is LogicalAccountAutomationResult waiting) return waiting;
        if (result.Value is PersonAccountCreationResponse created)
            return created.Task is not null
                ? new("AwaitingAccountApplication", "La preparación espera la aplicación del plan de Cuenta.", ApprovalTaskId: created.Task.Id)
                : authority.LateIncidentId is not null
                    ? new("Resolved", "Se aplicó la Cuenta lógica y se continuó el acceso vigente.")
                    : new("Prepared", "Se preparó la Cuenta lógica. El acceso espera la vigencia de la asignación.");
        var detail = JsonSerializer.SerializeToElement(result.Value);
        return new("ManualRequired", detail.ValueKind == JsonValueKind.Object && detail.TryGetProperty("message", out var message)
            ? message.GetString()! : "El destino requiere revisión para preparar su Cuenta.");
    }

    private Task<UseCaseResponse> BuildScheduledLogicalAccountPlanAsync(ScheduledLogicalAccountPreparation.PreparationAuthority authority,
        CancellationToken ct, AccountCreationPlanSnapshot? approved = null, long? taskId = null)
        => BuildLogicalAccountPlanAsync(authority.PersonId, authority.RelationshipId, authority.ConnectorId, authority.ConnectionId,
            authority.Origin, authority.Decision, ct, approved, taskId, preparationTaskId: authority.Task.Id);

    private async Task<UseCaseResponse> BuildLogicalAccountPlanAsync(long personId, long relationshipId, long connectorId, long connectionId,
        ExecutionQueueItem origin, AcceptedLogicalAccountDecision? decision, CancellationToken ct,
        AccountCreationPlanSnapshot? approved, long? taskId, LogicalAccountResolutionSelection? selection = null,
        byte[]? policyVersion = null, long? preparationTaskId = null)
    {
        var target = await AccountPreparationTargets(personId)
            .Where(row => row.Id == relationshipId && row.ConnectorId == connectorId
                && row.Connector.TechnicalConnectionId == connectionId)
            .Include(row => row.BusinessApplication).Include(row => row.Connector.TechnicalConnection.TechnicalPlatform)
            .SingleOrDefaultAsync(ct);
        if (target is null || await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AnyAsync(link =>
            link.PersonId == personId && link.BusinessApplicationConnectorId == relationshipId
            && link.IsDeleted && link.RetirementSnapshotJson != "{}", ct))
            return UseCaseResponse.Conflict("El destino tiene un receptor, un retiro anterior o un cambio de configuración que requiere revisión.");
        var person = await _db.Persons.AsNoTracking().SingleAsync(row => row.Id == personId, ct);
        var manual = decision?.ManualAccount;
        var (name, existing, issue, namePolicyRevision) = manual is null
            ? await FindAutomaticAccountCandidateAsync(_db, person, target.Connector, ct)
            : (manual.Username, await FindMatchingManualAccountAsync(_db, person.Id, connectorId, connectionId,
                target.Connector.TechnicalConnection.TechnicalPlatformId, manual, ct), null, null);
        if (decision?.Mode == LogicalAccountDecisionMode.Reuse)
        {
            existing = (await LogicalAccountCandidates.ReadAsync(_db, personId, connectorId, connectionId, ct))
                .SingleOrDefault(account => account.PublicId == decision.ReusableAccountId);
            if (existing is null || existing.IdentityRevision != decision.ReusableIdentityRevision
                || existing.TechnicalPlatformId != target.Connector.TechnicalConnection.TechnicalPlatformId)
                return UseCaseResponse.Conflict("La Cuenta seleccionada cambió o ya no pertenece al Conector y Conexión Técnica de destino.");
            name = existing.Username; issue = null; namePolicyRevision = null;
        }
        if (approved is null && existing is not null)
        {
            var accountChange = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(_db, nameof(Account), existing.Id)
                .BlockingModelOperations().AsNoTracking().Where(item => !item.IsDeleted && item.Id != taskId
                    && item.JobType == ExecutionQueueTypes.AccessModelReconciliation && ActiveQueueStatuses.Contains(item.Status)
                    && !_db.AccessChangeEntitySnapshots.Any(snapshot => snapshot.ExecutionQueueItemId == item.Id
                        && !snapshot.IsDeleted && snapshot.AppliedAt.HasValue)).OrderBy(item => item.Id).FirstOrDefaultAsync(ct);
            if (accountChange is not null) return UseCaseResponse.Ok(WaitingForAccountApplication(accountChange));
        }
        if (decision?.Mode is LogicalAccountDecisionMode.Automatic or LogicalAccountDecisionMode.Reuse && (name != decision.ProposedName
            || namePolicyRevision != decision.NamePolicyRevision
            || existing?.PublicId != decision.ReusableAccountId
            || existing?.IdentityRevision != decision.ReusableIdentityRevision))
            return UseCaseResponse.Conflict("Cambió la Cuenta candidata o la regla de nombres. Revise la incidencia.");
        var currentPolicyVersion = policyVersion is null ? null : Convert.ToBase64String(policyVersion);
        if (approved is not null && selection is not null
            && (selection.PolicyVersion != currentPolicyVersion || selection.NamePolicyRevision != namePolicyRevision))
            return UseCaseResponse.Conflict("Cambió la política de resolución o la regla de nombres. Revise la propuesta de Cuenta.");
        if (name is null) return UseCaseResponse.Conflict(issue!);
        var reasonOrigin = selection?.Recovery is { } recoveredReason
            ? await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .SingleAsync(row => row.PublicId == recoveredReason.SynchronizationId && !row.IsDeleted, ct) : origin;
        var reason = OperationReasonContextStorage.ReadReason(reasonOrigin.PayloadJson).Trim();
        var context = reason.Length > 0 ? await OperationReasonContextStorage.FromOriginAsync(_db, reasonOrigin.Id, reason, false, ct)
            : new OperationReasonContext("SystemGenerated", "System", null, "System", null, reasonOrigin.PublicId, false);
        if (reason.Length == 0)
            reason = "SATAxis resolvió la necesidad de Cuenta lógica mediante la política de Gobierno y la causa de acceso registrada.";
        if (manual is not null)
        {
            reason = manual.Reason ?? string.Empty;
            context = decision!.ManualReasonContext! with { OriginTaskId = origin.PublicId };
        }
        var domain = existing?.Domain ?? manual?.Domain;
        var privileged = existing?.IsPrivileged ?? manual?.IsPrivileged ?? false;
        // Reutilizar (o vincular la Cuenta manual recién creada para otra Aplicación del mismo Conector)
        // no vuelve a seleccionar la Cuenta principal ni modifica su condición actual.
        var main = existing is null && (manual?.IsMainAccount ?? false);
        var command = new CreatePersonAccountsByConnectorRequest(name, domain, target.Connector.PublicId, false,
            [new(target.Connector.PublicId, existing is null ? PersonAccountConnectorDecisionActions.Create : PersonAccountConnectorDecisionActions.UseExisting,
                existing?.PublicId)], privileged, manual?.Notes, reason, main, [target.BusinessApplication.PublicId]);
        var plan = new InternalCreatePersonAccountsRequest(
            [new(name, domain, target.Connector.TechnicalConnection.TechnicalPlatformId, privileged, manual?.Notes, reason,
                [new(target.Id)], existing?.Id)], main, PrepareOnly: true,
            RequirementResolution: selection is null ? null : selection with
            { PolicyVersion = currentPolicyVersion, NamePolicyRevision = namePolicyRevision, IsManual = manual is not null },
            PreparationTaskId: preparationTaskId);
        return await PrepareAccountCreationPlanAsync(person.Id, command, plan, false,
            [new(target.BusinessApplication.PublicId, target.Connector.PublicId, target.Connector.TechnicalConnection.TechnicalPlatform!.PublicId)],
            approved, taskId, ct, automaticReason: context,
            originTaskId: selection?.Recovery is { } recovery
                ? await ExecutionQueueDependencyQuery.ReadCommitted(_db).Where(row => row.PublicId == recovery.SynchronizationId)
                    .Select(row => (long?)row.Id).SingleAsync(ct) : origin.Id);
    }

    internal static async Task<(string? Name, Account? Existing, string? Issue, string? NamePolicyRevision)>
        FindAutomaticAccountCandidateAsync(SataxisDbContext db, Person person, Connector connector, CancellationToken ct)
    {
        var platformId = connector.TechnicalConnection.TechnicalPlatformId;
        var linked = await LogicalAccountCandidates.ReadAsync(db, person.Id, connector.Id, connector.TechnicalConnectionId, ct);
        if (linked.Length > 1) return (null, null, "Hay más de una Cuenta candidata en este Conector. Seleccione la receptora de forma manual.", null);
        Account? candidate = linked.SingleOrDefault();
        string? namePolicyRevision = null;
        if (candidate is null)
        {
            var (name, issue, revision) = await new LogicalAccountRequirementPlanner(db)
                .ReadProposedNameAsync(person, connector, ct);
            if (name is null) return (null, null, issue, revision);
            namePolicyRevision = revision;
            var normalized = name.ToUpperInvariant();
            // Un nombre de otra Cuenta o de otro Conector no acredita una identidad para este destino.
            // Sólo se controla una colisión dentro del Conector exacto; la Plataforma no selecciona Cuentas.
            var collision = await (from identity in db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on identity.AccountId equals account.Id
                where !identity.IsDeleted && !account.IsDeleted && identity.ConnectorId == connector.Id
                    && identity.TechnicalConnectionId == connector.TechnicalConnectionId && account.NormalizedUsername == normalized
                select account.Id).AnyAsync(ct);
            return collision
                ? (null, null, "El nombre obtenido ya corresponde a una Cuenta del Conector de destino. Revise su titularidad, estado e identidad.", revision)
                : (name, null, null, revision);
        }
        if (!CanAutomaticallyUse(candidate, person.Id) || candidate.TechnicalPlatformId != platformId || await db.AccountTechnicalConnections.AsNoTracking().AnyAsync(identity =>
                identity.AccountId == candidate.Id && identity.ConnectorId == connector.Id
                && (identity.TechnicalConnectionId != connector.TechnicalConnectionId
                    || identity.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Conflict), ct))
            return (null, null, "La Cuenta candidata requiere revisión de su titularidad, estado, privilegios o identidad.", namePolicyRevision);
        return (candidate.Username, candidate, null, namePolicyRevision);
    }

    private static bool CanAutomaticallyUse(Account account, long personId)
        => LogicalAccountCandidates.CanLinkAutomatically(account, personId);

    private static async Task<Account?> FindMatchingManualAccountAsync(SataxisDbContext db, long personId,
        long connectorId, long connectionId, long platformId, ManualLogicalAccountDraft manual, CancellationToken ct)
    {
        var normalizedUsername = manual.Username.Trim().ToUpperInvariant();
        var normalizedDomain = string.IsNullOrWhiteSpace(manual.Domain) ? null : manual.Domain.Trim();
        var candidates = await LogicalAccountCandidates.ReadAsync(db, personId, connectorId, connectionId, ct);
        return candidates.SingleOrDefault(account =>
            account.TechnicalPlatformId == platformId
            && string.Equals(account.NormalizedUsername, normalizedUsername, StringComparison.Ordinal)
            && string.Equals(string.IsNullOrWhiteSpace(account.Domain) ? null : account.Domain.Trim(),
                normalizedDomain, StringComparison.OrdinalIgnoreCase));
    }

    private sealed record LogicalAccountResolutionSelection(Guid RegistrationId, long IncidentId, string IncidentVersion, Guid[] CauseIds,
        string? PolicyVersion = null, string? NamePolicyRevision = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool IsManual = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SynchronizationAccountRecovery? Recovery = null);
}
