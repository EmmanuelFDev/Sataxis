using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    internal const string SynchronizationAccountRecoverySource = "SATAxis.SynchronizationAccountRecovery";
    private static readonly JsonSerializerOptions RecoveryJson = new(JsonSerializerDefaults.Web);

    private sealed record SynchronizationRecoveryTarget(AccountAccessSynchronizationTarget Target,
        Guid RegistrationId, Guid ProposalId);
    private sealed record SynchronizationRecoveryRequest(Guid RegistrationId, Guid SynchronizationId,
        SynchronizationRecoveryTarget[] Targets);
    private sealed record SynchronizationAccountRecovery(Guid SynchronizationId, Guid FailedProposalId,
        string FailedProposalVersion, Guid PreparationTaskId, long AccountId);

    private static Guid SynchronizationRecoveryId(Guid originId)
        => new(SHA256.HashData(Encoding.UTF8.GetBytes(SynchronizationAccountRecoverySource + originId)).AsSpan(0, 16));

    private async Task<bool> TryScheduleSynchronizationAccountRecoveryAsync(ExecutionQueueItem origin,
        IReadOnlyCollection<AccountAccessSynchronizationTarget> targets, CancellationToken ct)
    {
        var candidates = await ReadSynchronizationRecoveryTargetsAsync(origin.EntityId!.Value, targets, ct);
        if (candidates.Length == 0) return false;
        var id = SynchronizationRecoveryId(origin.PublicId);
        if (!await ExecutionQueueDependencyQuery.ReadCommitted(_db).AnyAsync(x => x.PublicId == id, ct))
        {
            var first = await ReadLogicalAccountRegistrationAsync(candidates[0].RegistrationId, ct);
            _db.ExecutionQueueItems.Add(new ExecutionQueueItem
            {
                PublicId = id, JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement,
                QueueName = ExecutionQueueNames.IamAccess, RequestSource = SynchronizationAccountRecoverySource,
                EntityType = nameof(AccessDeviation), EntityId = first.EntityId,
                OperationType = ExecutionOperationTypes.Create, OperationVersion = FormalLogicalAccountCause.Version,
                ParentExecutionQueueItemId = origin.Id, Status = ExecutionQueueStatuses.Queued,
                CorrelationId = origin.CorrelationId, RequestedBySysUserId = origin.RequestedBySysUserId,
                AvailableAt = DateTimeOffset.UtcNow, MaxAttempts = 3,
                PayloadJson = JsonSerializer.Serialize(new SynchronizationRecoveryRequest(first.PublicId, origin.PublicId, candidates), RecoveryJson),
                ProgressMessage = "En espera de resolver las Cuentas receptoras de la sincronización."
            });
        }
        return true;
    }

    private async Task<SynchronizationRecoveryTarget[]> ReadSynchronizationRecoveryTargetsAsync(long personId,
        IReadOnlyCollection<AccountAccessSynchronizationTarget> targets, CancellationToken ct)
    {
        if (!await LogicalAccountCandidates.AutomaticLinkEnabledAsync(_db, ct)) return [];
        var candidates = new List<SynchronizationRecoveryTarget>();
        foreach (var target in targets.Where(x => !x.ApplicationConnectorAccountRecipientId.HasValue))
        {
            var relationship = await _db.BusinessApplicationConnectors.AsNoTracking()
                .Where(x => x.BusinessApplicationId == target.BusinessApplicationId && x.ConnectorId == target.ConnectorId)
                .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
            if (!relationship.HasValue) continue;
            var registrations = await FormalLogicalAccountCause.ReadPendingAsync(_db, personId, relationship.Value, ct);
            foreach (var registration in registrations.OrderByDescending(x => x.Id))
            {
                var cause = FormalLogicalAccountCause.Read(registration);
                if (cause.Decision?.Mode is LogicalAccountDecisionMode.Manual or LogicalAccountDecisionMode.Deferred) continue;
                var proposal = await ReadAccountProposalForCauseAsync(cause.PersonId, registration.PublicId, ct);
                if (proposal is null || !ActiveQueueStatuses.Contains(proposal.Status) && proposal.Status != ExecutionQueueStatuses.Failed)
                    continue; // Nunca reactivar una decisión rechazada, cancelada o aplicada.
                if (!await IsRecoverableAccountProposalAsync(proposal, registration, target, ct)) continue;
                candidates.Add(new(target, registration.PublicId, proposal.PublicId));
            }
        }
        return candidates.ToArray();
    }

    private async Task<LogicalAccountAutomationResult> RecoverSynchronizationAccountsAsync(ExecutionQueueItem preparation, CancellationToken ct)
    {
        var request = JsonSerializer.Deserialize<SynchronizationRecoveryRequest>(preparation.PayloadJson, RecoveryJson)
            ?? throw new InvalidOperationException("La recuperación no conserva su solicitud de sincronización.");
        var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [preparation.ParentExecutionQueueItemId ?? 0])
            .AsNoTracking().SingleAsync(x => !x.IsDeleted, ct);
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson);
        if (preparation.PublicId != SynchronizationRecoveryId(origin.PublicId)
            || origin.PublicId != request.SynchronizationId || origin.RequestSource != ExplicitSynchronizationSource
            || origin.Status != ExecutionQueueStatuses.Completed || origin.EntityType != nameof(Person)
            || checkpoint is null || checkpoint.EntityType != nameof(Person) || checkpoint.EntityId != origin.EntityId
            || !checkpoint.PersonScopes.TryGetValue(origin.EntityId!.Value, out var scope)
            || scope.SynchronizationTargets is null || scope.AccountIds is null || request.Targets.Length == 0
            || request.Targets.Any(x => !scope.SynchronizationTargets.Contains(x.Target)))
            throw new InvalidOperationException("La recuperación no coincide con los destinos de la sincronización autorizada.");
        var personId = origin.EntityId.Value;
        async Task<LogicalAccountAutomationResult> NeedsAttentionAsync(string message)
            => await RecordSynchronizationRecoveryOutcomeAsync(origin.Id, new("ManualRequired", message), ct);
        var first = await ReadLogicalAccountRegistrationAsync(request.RegistrationId, ct);
        if (first.PublicId != request.Targets[0].RegistrationId || first.EntityId != preparation.EntityId
            || FormalLogicalAccountCause.Read(first).PersonId != personId)
            throw new InvalidOperationException("La recuperación no pertenece a la necesidad de Cuenta registrada.");
        // El registro de la continuación es el recibo de negocio. Reejecutar el handler
        // después de perder su cierre no vuelve a registrar las consultas físicas.
        var continuation = await ExecutionQueueDependencyQuery.ReadCommittedForParents(_db, [origin.Id]).Where(x => !x.IsDeleted
            && x.RequestSource == ExplicitSynchronizationSource && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
            && x.EntityType == nameof(Person) && x.EntityId == personId && x.Status == ExecutionQueueStatuses.Completed)
            .Select(x => x.ResultJson).FirstOrDefaultAsync(ct);
        if (continuation is not null)
        {
            var saved = JsonNode.Parse(origin.ResultJson)?["accountRecovery"]?.Deserialize<LogicalAccountAutomationResult>();
            if (saved?.Outcome == "Resolved") return saved;
            var count = PolicyAccessReconciliationCheckpoint.Read(continuation)?.PersonScopes
                .GetValueOrDefault(personId)?.SynchronizationTargets?.Count ?? 0;
            return await RecordSynchronizationRecoveryOutcomeAsync(origin.Id,
                new("Resolved", $"Se continuó la sincronización con {count} consultas de acceso."), ct);
        }
        if (await ReadPendingAccountCreationAsync(_db, personId, preparation.Id, ct) is { } pendingAccountPlan)
            return WaitingForAccountApplication(pendingAccountPlan);

        foreach (var target in request.Targets)
        {
            if (await ReadRecoveredRecipientAsync(personId, target.Target, ct) is not null) continue;
            var registration = await ReadLogicalAccountRegistrationAsync(target.RegistrationId, ct);
            var cause = FormalLogicalAccountCause.Read(registration);
            var causalOrigin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [registration.ParentExecutionQueueItemId!.Value])
                .AsNoTracking().SingleAsync(x => !x.IsDeleted, ct);
            if (!(await cause.ReadEffectiveScopeAsync(_db, causalOrigin, target.Target.AccountId, ct)).HasTechnicalTargets) continue;
            var incident = await _db.AccessDeviations.AsNoTracking().SingleOrDefaultAsync(x => x.Id == registration.EntityId && !x.IsDeleted, ct);
            if (incident is null || !ActiveRecipientAccountDeviationStatuses.Contains(incident.Status))
                return await NeedsAttentionAsync("La incidencia de Cuenta requiere revisión antes de continuar la sincronización.");
            var latest = await ReadAccountProposalForCauseAsync(personId, registration.PublicId, ct);
            if (latest is null) return await NeedsAttentionAsync("No se encontró la propuesta de Cuenta que debe recuperarse.");
            if (ActiveQueueStatuses.Contains(latest.Status))
                return WaitingForAccountApplication(latest, incident.PublicId);
            var previous = ReadAccountCreationSnapshot(latest);
            if (previous.Plan?.RequirementResolution?.Recovery?.SynchronizationId == origin.PublicId)
                return await NeedsAttentionAsync("La nueva propuesta de Cuenta no pudo aplicarse. Revise su resultado antes de solicitar otra sincronización.");
            if (latest.PublicId != target.ProposalId || latest.Status != ExecutionQueueStatuses.Failed
                || !await IsRecoverableAccountProposalAsync(latest, registration, target.Target, ct))
                return await NeedsAttentionAsync("La propuesta anterior cambió o no permite una recuperación automática.");
            if (!await LogicalAccountCandidates.AutomaticLinkEnabledAsync(_db, ct))
                return await NeedsAttentionAsync("La política vigente requiere resolver el vínculo de Cuenta de forma explícita.");
            var candidateError = await SynchronizationRecoveryCandidateErrorAsync(cause, target.Target.AccountId, ct);
            if (candidateError is not null) return await NeedsAttentionAsync(candidateError);
            var recoveryOrigins = await GetSynchronizationRecoveryOriginsByInternalIdAsync(personId, scope.SynchronizationTargets.ToArray(), ct);
            await RecoverSynchronizationOperabilityByInternalIdAsync(personId, scope.SynchronizationTargets.ToArray(), origin.Id, recoveryOrigins, ct);
            latest = await ReadAccountProposalForCauseAsync(personId, registration.PublicId, ct)
                ?? throw new InvalidOperationException("No se encontró la propuesta de Cuenta que debe recuperarse.");
            var recovery = new SynchronizationAccountRecovery(origin.PublicId, latest.PublicId,
                Convert.ToBase64String(latest.RowVersion), preparation.PublicId, target.Target.AccountId);
            var result = await BuildLogicalAccountCreationAsync(registration,
                new(registration.PublicId, incident.Id, Convert.ToBase64String(incident.RowVersion),
                    await ReadLogicalAccountCauseIdsAsync(personId, cause.RelationshipId, ct), Recovery: recovery), ct);
            if (result.Value is LogicalAccountAutomationResult waiting) return waiting;
            if (result.Value is not PersonAccountCreationResponse created)
            {
                var detail = JsonSerializer.SerializeToElement(result.Value);
                return await NeedsAttentionAsync(detail.ValueKind == JsonValueKind.Object && detail.TryGetProperty("message", out var message)
                    ? message.GetString()! : "La Cuenta receptora requiere revisión manual.");
            }
            if (created.Task is not null)
                return new(LogicalAccountAutomationResult.WaitingForAccountApplication,
                    "La sincronización espera la aplicación de la Cuenta receptora.", incident.PublicId, created.Task.Id);
        }

        var accounts = await _db.Accounts.AsNoTracking().Where(x => !x.IsDeleted && x.PersonId == personId
            && scope.AccountIds!.Contains(x.Id)).Select(x => x.PublicId).ToArrayAsync(ct);
        if (accounts.Length != scope.AccountIds!.Distinct().Count())
            return await NeedsAttentionAsync("Una Cuenta del alcance aprobado dejó de pertenecer a la Identidad.");
        var currentTargets = await GetSynchronizationTargetsByInternalIdAsync(personId,
            new(AccountAccessSynchronizationSelection.ConnectorApplications, accounts), ct);
        var targets = new List<AccountAccessSynchronizationTarget>();
        foreach (var target in scope.SynchronizationTargets)
        {
            var accountChange = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(_db, nameof(Account), target.AccountId)
                .BlockingModelOperations().AsNoTracking().Where(x => !x.IsDeleted
                    && x.JobType == ExecutionQueueTypes.AccessModelReconciliation && ActiveQueueStatuses.Contains(x.Status)
                    && !_db.AccessChangeEntitySnapshots.Any(snapshot => snapshot.ExecutionQueueItemId == x.Id
                        && !snapshot.IsDeleted && snapshot.AppliedAt.HasValue)).OrderBy(x => x.Id).FirstOrDefaultAsync(ct);
            if (accountChange is not null) return WaitingForAccountApplication(accountChange);
            var current = currentTargets.SingleOrDefault(x => x.AccountId == target.AccountId
                && x.AccountTechnicalConnectionId == target.AccountTechnicalConnectionId && x.ConnectorId == target.ConnectorId
                && x.BusinessApplicationId == target.BusinessApplicationId && x.TechnicalConnectionId == target.TechnicalConnectionId);
            if (current is null || target.ApplicationConnectorAccountRecipientId.HasValue
                && current.ApplicationConnectorAccountRecipientId != target.ApplicationConnectorAccountRecipientId)
                return await NeedsAttentionAsync("Un receptor del alcance aprobado cambió. Solicite una nueva sincronización.");
            if (await ValidateAccountMutationAsync(target.AccountId, ct) is { } blocked)
                return await NeedsAttentionAsync(JsonSerializer.SerializeToElement(blocked.Value).GetProperty("message").GetString()!);
            targets.Add(current);
        }
        var person = await _db.Persons.AsNoTracking().SingleAsync(x => x.Id == personId && !x.IsDeleted && !x.CreationPending, ct);
        var progress = new PolicyAccessReconciliationProgress();
        var generated = await QueueSynchronizationTargetsAsync(person, targets,
            OperationReasonContextStorage.ReadReason(origin.PayloadJson), scope, null, progress, ct,
            includeInactiveCatalogTargets: true, authorizationOriginId: origin.Id, recoverAccounts: false);
        if (progress.Issues.Count > 0) return await NeedsAttentionAsync(string.Join(" ", progress.Issues));
        return await RecordSynchronizationRecoveryOutcomeAsync(origin.Id,
            new("Resolved", $"Se continuó la sincronización con {generated} consultas de acceso."), ct);
    }

    private async Task<LogicalAccountAutomationResult> RecordSynchronizationRecoveryOutcomeAsync(long originId,
        LogicalAccountAutomationResult result, CancellationToken ct)
    {
        var origin = await _db.ExecutionQueueItems.SingleAsync(x => x.Id == originId && !x.IsDeleted, ct);
        var json = JsonNode.Parse(origin.ResultJson)?.AsObject()
            ?? throw new InvalidOperationException("La sincronización no conserva su resultado de planificación.");
        json["message"] = result.Message;
        json["accountRecovery"] = JsonSerializer.SerializeToNode(result);
        origin.ResultJson = json.ToJsonString();
        origin.ProgressMessage = result.Message;
        origin.LastProgressAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(ct);
        return result;
    }

    private Task<long?> ReadRecoveredRecipientAsync(long personId, AccountAccessSynchronizationTarget target, CancellationToken ct)
        => _db.ApplicationConnectorAccountRecipients.AsNoTracking().Where(x => !x.IsDeleted && x.PersonId == personId
            && ActiveEntityStatuses.Contains(x.Status) && x.AccountTechnicalConnectionId == target.AccountTechnicalConnectionId
            && x.AccountTechnicalConnection.AccountId == target.AccountId && !x.AccountTechnicalConnection.IsDeleted
            && x.AccountTechnicalConnection.TechnicalConnectionId == target.TechnicalConnectionId
            && x.BusinessApplicationConnector.BusinessApplicationId == target.BusinessApplicationId
            && x.BusinessApplicationConnector.ConnectorId == target.ConnectorId && !x.BusinessApplicationConnector.IsDeleted)
            .Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);

    private async Task<ExecutionQueueItem?> ReadAccountProposalForCauseAsync(long personId, Guid registrationId, CancellationToken ct)
    {
        var reference = registrationId.ToString("D");
        var proposals = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(_db, nameof(Person), personId)
            .AsNoTracking().Where(x => !x.IsDeleted && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && x.PayloadJson.Contains(AccountCreationVariant) && x.PayloadJson.Contains(reference))
            .OrderByDescending(x => x.Id).ToArrayAsync(ct);
        return proposals.FirstOrDefault(x => IsAccountCreationPlan(x.PayloadJson)
            && ReadAccountCreationSnapshot(x).Plan?.RequirementResolution?.RegistrationId == registrationId);
    }

    private static AccountCreationPlanSnapshot ReadAccountCreationSnapshot(ExecutionQueueItem proposal)
    {
        using var payload = JsonDocument.Parse(proposal.PayloadJson);
        return JsonSerializer.Deserialize<AccountCreationPlanSnapshot>(payload.RootElement.GetProperty("afterJson").GetString()!)
            ?? throw new InvalidOperationException("La propuesta no conserva el plan de Cuentas.");
    }

    private async Task<bool> IsRecoverableAccountProposalAsync(ExecutionQueueItem proposal, ExecutionQueueItem registration,
        AccountAccessSynchronizationTarget target, CancellationToken ct)
    {
        var cause = FormalLogicalAccountCause.Read(registration);
        if (proposal.EntityType != nameof(Person) || proposal.EntityId != cause.PersonId
            || cause.ConnectorId != target.ConnectorId || cause.ConnectionId != target.TechnicalConnectionId
            || cause.Decision?.Mode is LogicalAccountDecisionMode.Manual or LogicalAccountDecisionMode.Deferred) return false;
        if (!await _db.BusinessApplicationConnectors.AsNoTracking().AnyAsync(x => x.Id == cause.RelationshipId
            && x.BusinessApplicationId == target.BusinessApplicationId && x.ConnectorId == target.ConnectorId, ct)) return false;
        if (!await _db.AccessDeviations.AsNoTracking().AnyAsync(x => x.Id == registration.EntityId
            && x.PersonId == cause.PersonId && ActiveRecipientAccountDeviationStatuses.Contains(x.Status), ct)) return false;
        var after = ReadAccountCreationSnapshot(proposal);
        var resolution = after.Plan?.RequirementResolution;
        if (after.PersonInternalId != cause.PersonId || after.Plan is not { PrepareOnly: true } plan
            || resolution is null || resolution.RegistrationId != registration.PublicId || resolution.IsManual
            || plan.Accounts.Count != 1 || plan.Accounts[0].ExistingAccountId != target.AccountId
            || plan.Accounts[0].Recipients.Count != 1 || plan.Accounts[0].Recipients[0].BusinessApplicationConnectorId != cause.RelationshipId)
            return false;
        var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ExecutionQueueItemId == proposal.Id && !x.IsDeleted, ct);
        if (snapshot is null || snapshot.AppliedAt.HasValue || snapshot.EntityType != nameof(Person)
            || snapshot.EntityId != cause.PersonId || !SameAccountModelJson(snapshot.AfterJson, JsonSerializer.Serialize(after))) return false;
        if (await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
            && x.PersonId == cause.PersonId && x.BusinessApplicationConnectorId == cause.RelationshipId, ct)) return false;
        using var payload = JsonDocument.Parse(proposal.PayloadJson);
        return payload.RootElement.GetProperty("governanceEntityType").GetString() == nameof(Account)
            && SameAccountModelJson(snapshot.BeforeJson, payload.RootElement.GetProperty("beforeJson").GetString()!)
            && SameAccountModelJson(snapshot.BeforeJson, JsonSerializer.Serialize(after with { Request = null, Plan = null }))
            && payload.RootElement.GetProperty("baseRowVersion").GetString() == after.PersonRowVersion
            && snapshot.EntityId == after.PersonInternalId;
    }

    private async Task RequireSynchronizationAccountRecoveryAsync(SynchronizationAccountRecovery recovery,
        ExecutionQueueItem registration, CancellationToken ct)
    {
        var cause = FormalLogicalAccountCause.Read(registration);
        var preparation = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleAsync(x => x.PublicId == recovery.PreparationTaskId && !x.IsDeleted, ct);
        if (preparation.RequestSource != SynchronizationAccountRecoverySource || !ActiveQueueStatuses.Contains(preparation.Status))
            throw new InvalidOperationException("La preparación de recuperación ya no está vigente.");
        var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [preparation.ParentExecutionQueueItemId ?? 0])
            .AsNoTracking().SingleAsync(x => !x.IsDeleted, ct);
        var request = JsonSerializer.Deserialize<SynchronizationRecoveryRequest>(preparation.PayloadJson, RecoveryJson)!;
        var target = request.Targets.SingleOrDefault(x => x.RegistrationId == registration.PublicId && x.Target.AccountId == recovery.AccountId);
        var scope = PolicyAccessReconciliationCheckpoint.Read(origin.ResultJson);
        var failed = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleAsync(x => x.PublicId == recovery.FailedProposalId && !x.IsDeleted, ct);
        if (origin.PublicId != recovery.SynchronizationId || request.SynchronizationId != origin.PublicId
            || origin.RequestSource != ExplicitSynchronizationSource || origin.Status != ExecutionQueueStatuses.Completed
            || origin.EntityType != nameof(Person) || origin.EntityId != cause.PersonId || target is null
            || scope is null || scope.EntityType != nameof(Person) || scope.EntityId != cause.PersonId
            || scope.PersonScopes.GetValueOrDefault(cause.PersonId)?.SynchronizationTargets?.Contains(target.Target) != true
            || failed.PublicId != target.ProposalId || failed.Status != ExecutionQueueStatuses.Failed
            || Convert.ToBase64String(failed.RowVersion) != recovery.FailedProposalVersion
            || !await IsRecoverableAccountProposalAsync(failed, registration, target.Target, ct)
            || !await LogicalAccountCandidates.AutomaticLinkEnabledAsync(_db, ct))
            throw new InvalidOperationException("Cambió la autoridad de recuperación de la Cuenta. Debe revisarse una propuesta nueva.");
        if (await SynchronizationRecoveryCandidateErrorAsync(cause, recovery.AccountId, ct) is { } candidateError)
            throw new InvalidOperationException(candidateError);
    }

    private async Task<(AcceptedLogicalAccountDecision? Decision, string? Issue)> ReadSynchronizationRecoveryDecisionAsync(
        FormalLogicalAccountCause cause, SynchronizationAccountRecovery recovery, AccountCreationPlanSnapshot? approved, CancellationToken ct)
    {
        var decision = cause.Decision;
        if (decision?.Mode is not (LogicalAccountDecisionMode.Reuse or LogicalAccountDecisionMode.Automatic))
            return (decision, null);
        var failed = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleAsync(x => x.PublicId == recovery.FailedProposalId, ct);
        var expected = (approved ?? ReadAccountCreationSnapshot(failed)).ReusedAccounts
            .SingleOrDefault(x => x.AccountInternalId == recovery.AccountId);
        var account = await _db.Accounts.AsNoTracking().SingleAsync(x => x.Id == recovery.AccountId && !x.IsDeleted, ct);
        if (expected is null || decision.ReusableAccountId != account.PublicId
            || expected.AccountId != account.PublicId || expected.PersonInternalId != account.PersonId
            || expected.TechnicalPlatformId != account.TechnicalPlatformId || expected.Username != account.Username
            || expected.Domain != account.Domain || expected.IsPrivileged != account.IsPrivileged
            || expected.IsMainAccount != account.IsMainAccount || expected.Status != account.Status)
            return (decision, "La Cuenta elegida cambió de titularidad, identidad lógica o condición. Debe revisarse su vinculación.");
        // Una solicitud nueva toma la revisión vigente de la misma Cuenta. Al aplicar,
        // usa la revisión congelada en SU propuesta, nunca otra revisión más reciente.
        return (decision with { ReusableIdentityRevision = approved is null
            ? account.IdentityRevision : expected.TargetIdentityRevision }, null);
    }

    private async Task<string?> SynchronizationRecoveryCandidateErrorAsync(FormalLogicalAccountCause cause, long accountId, CancellationToken ct)
    {
        var person = await _db.Persons.AsNoTracking().SingleAsync(x => x.Id == cause.PersonId, ct);
        var connector = await _db.Connectors.AsNoTracking().Include(x => x.TechnicalConnection).SingleAsync(x => x.Id == cause.ConnectorId, ct);
        var (_, existing, issue, _) = await FindAutomaticAccountCandidateAsync(_db, person, connector, ct);
        return existing is null || existing.Id != accountId || issue is not null || !CanAutomaticallyUse(existing, cause.PersonId)
            ? issue ?? "La Cuenta candidata ya no coincide con el destino autorizado de la sincronización." : null;
    }

    private async Task<Guid[]> ReadSynchronizationAccountRecoveryAdmissionOriginsAsync(LogicalAccountResolutionSelection selection, CancellationToken ct)
    {
        var recovery = selection.Recovery!;
        var registration = await ReadLogicalAccountRegistrationAsync(selection.RegistrationId, ct);
        await RequireSynchronizationAccountRecoveryAsync(recovery, registration, ct);
        var failed = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleAsync(x => x.PublicId == recovery.FailedProposalId, ct);
        var dependencies = new HashSet<Guid> { failed.PublicId };
        foreach (var root in new[] { failed.ParentExecutionQueueItemId, registration.ParentExecutionQueueItemId })
        {
            var seen = new HashSet<long>();
            var next = root;
            while (next.HasValue)
            {
                if (!seen.Add(next.Value)) throw new InvalidOperationException("El origen de la recuperación conserva una dependencia circular.");
                var parent = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [next.Value]).AsNoTracking()
                    .SingleAsync(x => !x.IsDeleted, ct);
                dependencies.Add(parent.PublicId);
                next = parent.ParentExecutionQueueItemId;
            }
        }
        return dependencies.Order().ToArray();
    }
}
