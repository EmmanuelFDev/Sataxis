using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    // El delegado contiene exclusivamente persistencia del resultado ya obtenido.
    // No admite volver a ejecutar ni consultar el Conector.
    internal sealed record AccessRemediationCompletion(
        string Authority,
        long AccountId,
        Func<AccessRemediationTask, CancellationToken, Task> PersistOutcome)
    {
        public Guid PersistenceId { get; } = Guid.NewGuid();
        public bool ExternalMutationPossible { get; init; } = true;
        public bool RequestedAccessRetained { get; init; }
    }

    internal static string CompletionAuthority(AccessRemediationTask task) => JsonSerializer.Serialize(new
    {
        task.PublicId, task.TaskNumber, task.PersonId, task.AccountId, task.TechnicalPlatformId,
        task.BusinessApplicationId, task.ApplicationConnectorAccountRecipientId, task.ConnectorId,
        task.AccountTechnicalConnectionId, task.TechnicalRoleId, task.TechnicalPermissionId,
        task.RemediationType, task.RecommendedAction, task.EffectiveOperationHash,
        task.EffectiveOperationSnapshotJson, task.AssignmentSourcesSnapshotJson,
        task.AccessDeviationId, task.CertificationCampaignId, task.CertificationItemId,
        task.GovernancePolicyIds, task.EffectiveGovernancePolicyName, task.RequiresJustification,
        task.Justification, task.RequiredApprovalCount, task.ApprovalCount, task.AllowRequesterSelfApproval,
        task.RequiresEvidence, task.IsAutomatic, task.IsDryRunOnly
    });

    internal static string[] ChangedCompletionAuthorityFields(string expected, AccessRemediationTask? current)
    {
        if (current is null) return ["Tarea no disponible"];
        using var before = JsonDocument.Parse(expected);
        using var after = JsonDocument.Parse(CompletionAuthority(current));
        return before.RootElement.EnumerateObject()
            .Where(field => field.Value.GetRawText() != after.RootElement.GetProperty(field.Name).GetRawText())
            .Select(field => field.Name).ToArray();
    }

    internal async Task<(AccessRemediationTask Task, AutomatedRemediationRun Run)> PersistAccessRemediationCompletionAsync(
        long taskId,
        AccessRemediationCompletion completion,
        AutomatedRemediationRequest request,
        ExecutionQueueEvidenceContext? expectedOwner,
        Func<AccessRemediationTask, AutomatedRemediationRun> createRun,
        CancellationToken cancellationToken = default)
    {
        // Todo cambio previo debe haberse guardado antes de iniciar la plataforma.
        // No descartar ediciones ajenas al reconstruir la unidad de persistencia.
        if (_db.ChangeTracker.HasChanges())
            throw new InvalidOperationException("El cierre de la operación encontró cambios internos pendientes ajenos al resultado. La evidencia externa se conserva.");

        var ownsTransaction = _db.Database.CurrentTransaction is null;
        for (var attempt = 0; ; attempt++)
        {
            _db.ChangeTracker.Clear();
            try
            {
                return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
                {
                    if (ownsTransaction) await RegistrationSqlLock.EnterAccessResultAsync(_db, ct);
                    await AccountAccessProjectionLock.AcquireInTransactionAsync(_db, completion.AccountId, ct);
                    // También se relee si la estrategia SQL repite sólo esta transacción.
                    _db.ChangeTracker.Clear();
                    var current = await _db.AccessRemediationTasks.IgnoreQueryFilters()
                        .SingleOrDefaultAsync(x => x.Id == taskId, ct);
                    if (current is not null && !current.IsDeleted && CompletionAuthority(current) == completion.Authority)
                    {
                        var committed = await _db.AutomatedRemediationRuns.AsNoTracking()
                            .SingleOrDefaultAsync(x => x.PublicId == completion.PersistenceId && x.AccessRemediationTaskId == taskId, ct);
                        if (committed is not null)
                            return (current, committed);
                    }
                    if (current is null || current.IsDeleted
                        || current.Status != AccessRemediationStatuses.Running
                        || CompletionAuthority(current) != completion.Authority)
                    {
                        var changedFields = ChangedCompletionAuthorityFields(completion.Authority, current);
                        throw new SataxisExecutionException(
                            "ACCESS_REMEDIATION_COMPLETION_STATE_CHANGED",
                            $"La tarea cambió durante la operación externa. Estado actual: {current?.Status ?? "NoDisponible"}. Campos modificados: {(changedFields.Length == 0 ? "estado o disponibilidad" : string.Join(", ", changedFields))}. Falló el cierre interno; la evidencia externa se conserva sin sobrescribir la decisión vigente.",
                            false, "Consultar la evidencia y el estado actual; no repetir automáticamente la operación externa.",
                            resultJson: JsonSerializer.Serialize(new { externalMutationStarted = completion.ExternalMutationPossible, phase = "CierreInterno", reloadedStatus = current?.Status ?? "NoDisponible", changedFields }));
                    }

                    if (expectedOwner is not null && _db.Database.IsSqlServer())
                    {
                        // El latido o un cambio de propietario no puede cruzar el commit.
                        await _db.ExecutionQueueItems.FromSqlInterpolated($"SELECT * FROM sataxis.ExecutionQueueItem WITH (UPDLOCK, HOLDLOCK) WHERE Id = {expectedOwner.InternalQueueItemId}")
                            .AsNoTracking().SingleOrDefaultAsync(ct);
                    }
                    var owner = await EnsureAccessRemediationQueueOwnershipAsync(taskId, request, ct);
                    if (expectedOwner is not null && (owner is null || owner.Attempt != expectedOwner.Attempt
                        || owner.QueueItemId != expectedOwner.QueueItemId))
                        throw new ExecutionQueueLeaseLostException(expectedOwner.InternalQueueItemId,
                            request.ExecutionQueueWorkerName, null);

                    await completion.PersistOutcome(current, ct);
                    var run = createRun(current);
                    if (!completion.RequestedAccessRetained)
                        await MarkVerifiedDeviationAsync(current, request, ct);
                    run.PublicId = completion.PersistenceId;
                    _db.AutomatedRemediationRuns.Add(run);
                    await _db.SaveChangesAsync(ct);
                    return (current, run);
                }, cancellationToken);
            }
            catch (DbUpdateConcurrencyException) when (attempt < 2)
            {
                // La transacción fue revertida. Sólo se reconstruye la persistencia
                // con filas actuales; nunca se repite el trabajo de plataforma.
            }
        }
    }

    private async Task MarkVerifiedDeviationAsync(
        AccessRemediationTask task,
        AutomatedRemediationRequest request,
        CancellationToken ct)
    {
        if (request.IsDryRun || task.IsDryRunOnly
            || task.Status != AccessRemediationStatuses.Verified
            || !task.VerifiedAt.HasValue || !task.AccessDeviationId.HasValue)
            return;

        var deviation = await _db.AccessDeviations.IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.Id == task.AccessDeviationId.Value && !x.IsDeleted, ct);
        if (deviation is null || deviation.Status is not (AccessDeviationStatuses.Open
                or AccessDeviationStatuses.InReview or AccessDeviationStatuses.PendingRemediation))
            return;

        // Se actualiza el seguimiento operativo, no la evidencia congelada de certificación.
        // La persistencia de casos conserva la precedencia de evidencia más reciente.
        deviation.Status = AccessDeviationStatuses.Remediated;
        deviation.SourceEvidenceAt = task.VerifiedAt.Value;
        deviation.ResolutionNotes = $"Remediación {task.TaskNumber} ejecutada y verificada contra la plataforma. Evidencia: {task.EvidenceReference}.";
    }

    private async Task RequireCompletionIdentityAsync(AccessRemediationTask task, ExternalAccountContext identity, CancellationToken ct)
    {
        if (!task.AccountTechnicalConnectionId.HasValue)
            throw new InvalidOperationException("El resultado no identifica la relación Cuenta-Conector que debe verificarse.");
        var connection = await _db.AccountTechnicalConnections.FromSqlInterpolated(
                $"SELECT * FROM sataxis.AccountTechnicalConnection WITH (UPDLOCK, HOLDLOCK) WHERE Id = {task.AccountTechnicalConnectionId.Value}")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        var account = await _db.Accounts.FromSqlInterpolated(
                $"SELECT * FROM sataxis.Account WITH (UPDLOCK, HOLDLOCK) WHERE Id = {task.AccountId}")
            .AsNoTracking().SingleOrDefaultAsync(ct);
        var accountMatches = account is not null && !account.IsDeleted && account.PersonId == task.PersonId;
        if (!accountMatches || connection is null || connection.IsDeleted
            || connection.AccountId != task.AccountId || connection.ConnectorId != task.ConnectorId
            || !(connection.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Verified
                || connection.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                    && identity.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                    && identity.ExternalAccountIdType == "SapClientUserName")
            || (connection.ExternalAccountId ?? "") != identity.ExternalAccountId
            || (connection.ExternalAccountIdType ?? "") != identity.ExternalAccountIdType
            || (connection.ExternalScope ?? "") != identity.ExternalAccountScope)
            throw new SataxisExecutionException("ACCESS_REMEDIATION_COMPLETION_IDENTITY_CHANGED",
                "La identidad externa o la Identidad de la Cuenta cambió durante la operación. La evidencia se conserva sin aplicarla a otra identidad.",
                false, "Revisar la identidad y la evidencia; no repetir automáticamente la operación externa.");
    }
}
