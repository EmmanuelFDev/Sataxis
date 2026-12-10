using System.ComponentModel.DataAnnotations;
using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    public async Task<CertificationRemediationBatchPreview?> PreviewRemediationBatchAsync(Guid runId, CancellationToken cancellationToken = default)
    {
        var run = await ReadRemediationRunAsync(runId, cancellationToken);
        return run is null ? null : (await ReadRemediationBatchAsync(run, cancellationToken)).Preview;
    }

    public async Task<UseCaseResponse> RequestRemediateRunAsync(Guid runId, CertificationRemediationBatchRequest request,
        IExecutionQueueService queue, CancellationToken cancellationToken = default)
    {
        try
        {
            return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                var run = await ReadRemediationRunAsync(runId, ct);
                if (run is null) return UseCaseResponse.NotFound("No se encontró la ejecución de campaña.");
                var batch = await ReadRemediationBatchAsync(run, ct);
                if (request.Version is not null && request.Version != batch.Preview.Version)
                    return UseCaseResponse.Conflict("Las tareas o su gobierno cambiaron. Vuelva a revisar el lote antes de confirmarlo.");
                if (batch.Preview.TaskCount == 0 && (request.Version is not null || batch.Preview.Version.Length == 0))
                    return UseCaseResponse.Conflict("La ejecución no tiene tareas disponibles para remediar en lote.");

                var reason = OperationReasonRules.NormalizeAndValidate(request.OperationReason,
                    Enum.Parse<OperationReasonMode>(batch.Preview.Mode));
                foreach (var task in batch.WaitingForReason)
                {
                    var registered = await _remediation.SupplyOperationReasonAsync(task.PublicId,
                        new SupplyOperationReasonRequest { RowVersion = task.RowVersion, OperationReason = reason }, ct);
                    if (registered is null)
                        throw new InvalidOperationException("Una tarea del lote dejó de estar disponible. Vuelva a revisar el lote.");
                }

                var taskIds = batch.Tasks.Select(task => task.PublicId).ToArray();
                var item = await queue.EnqueueAsync(new EnqueueExecutionRequest(
                    JobType: CertificationCampaignQueueJobTypes.RemediateRun, QueueName: ExecutionQueueNames.PlatformRemediation,
                    PayloadJson: JsonSerializer.Serialize(new { runId, taskIds, operationReason = reason }),
                    Priority: "High", PriorityWeight: 30, RequestSource: "CertificationRemediationConsole",
                    EntityType: nameof(CertificationCampaignRun), InternalEntityId: run.Id, MaxAttempts: 3), ct);
                await _audit.WriteCapturedOperationReasonAsync("RequestCertificationRunRemediation",
                    nameof(CertificationCampaignRun), runId,
                    newValues: new { queueItemId = item.PublicId, taskIds, reasonsRegistered = batch.WaitingForReason.Length },
                    justification: reason ?? string.Empty, required: batch.Preview.Mode == nameof(OperationReasonMode.Required),
                    cancellationToken: ct);
                return UseCaseResponse.Accepted(new
                {
                    message = batch.WaitingForReason.Length switch
                    {
                        0 => "El lote de remediación fue enviado al Worker.",
                        1 => "Se registró el Motivo en una tarea y se inició su aprobación. El lote fue enviado al Worker.",
                        _ => $"Se registró el Motivo en {batch.WaitingForReason.Length} tareas y se iniciaron sus aprobaciones. El lote fue enviado al Worker."
                    },
                    queueItem = item
                });
            }, cancellationToken, IsolationLevel.Serializable);
        }
        catch (ValidationException error) { return UseCaseResponse.BadRequest(error.Message); }
        catch (ResourceVersionConflictException error) { return UseCaseResponse.Conflict(error.Message); }
    }

    private Task<CertificationCampaignRun?> ReadRemediationRunAsync(Guid runId, CancellationToken ct)
        => _db.CertificationCampaignRuns.AsNoTracking().SingleOrDefaultAsync(run => run.PublicId == runId, ct);

    private IQueryable<AccessRemediationTask> RemediationTasksForRun(CertificationCampaignRun run)
        => _db.AccessRemediationTasks.Where(task => !task.IsDeleted && task.CertificationCampaignId == run.CertificationCampaignId
            && task.CertificationItemId.HasValue && _db.CertificationItems.Any(item => item.Id == task.CertificationItemId.Value
                && item.CertificationCampaignRunId == run.Id));

    private async Task<RemediationBatch> ReadRemediationBatchAsync(CertificationCampaignRun run, CancellationToken ct)
    {
        var mode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
        var open = await CanRemediateRunAsync(run, ct);
        var running = open && await ExecutionQueueDependencyQuery.ReadCommitted(_db).AnyAsync(x =>
            x.EntityType == nameof(CertificationCampaignRun) && x.EntityId == run.Id
            && x.JobType == CertificationCampaignQueueJobTypes.RemediateRun
            && (x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Running
                || x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Retry
                || x.Status == ExecutionQueueStatuses.Scheduled), ct);
        if (!open || running)
            return new(new(0, 0, mode.ToString(), false, string.Empty), [], []);

        var candidates = await RemediationTasksForRun(run).AsNoTracking()
            .Where(x => x.Status == AccessRemediationStatuses.Created || x.Status == AccessRemediationStatuses.Approved
                || x.Status == AccessRemediationStatuses.PendingExecution).OrderBy(x => x.Id).ToArrayAsync(ct);
        var active = await AccessRemediationProcessingQuery.Active(_db, candidates.Select(x => x.Id).ToArray())
            .Select(x => x.EntityId!.Value).Distinct().ToArrayAsync(ct);
        var available = candidates.Where(task => !active.Contains(task.Id)).ToArray();
        var waiting = available.Where(AccessRemediationReasonPending.IsPending).ToArray();
        var automaticDefault = await HasAutomaticDispatchDefaultAsync(ct);
        var tasks = waiting.Concat(available.Where(task => CanDispatchFromBatch(task, automaticDefault))).ToArray();
        var effectiveMode = waiting.Length > 0 ? OperationReasonMode.Required : mode;
        var material = string.Join('|', tasks.Select(task => $"{task.PublicId:D}:{Convert.ToBase64String(task.RowVersion)}"));
        var version = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{effectiveMode}|{material}")));
        return new(new(tasks.Length, waiting.Length, effectiveMode.ToString(), waiting.Length > 0, version), tasks, waiting);
    }

    private async Task<bool> CanRemediateRunAsync(CertificationCampaignRun run, CancellationToken ct)
        => (run.Status is CertificationCampaignRunStatuses.PendingVerification or CertificationCampaignRunStatuses.Verified)
            && await _db.CertificationCampaigns.AsNoTracking().AnyAsync(x => x.Id == run.CertificationCampaignId && !x.IsDeleted, ct);

    private async Task<bool> HasAutomaticDispatchDefaultAsync(CancellationToken ct)
        => await new WorkerDispatchModeResolver(_db).ResolveModeAsync(WorkerDispatchGroups.TechnicalAccessChange, ct)
            == WorkerDispatchModes.AutomaticAfterApproval;

    private static bool CanDispatchFromBatch(AccessRemediationTask task, bool automaticDefault)
    {
        var dispatch = WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson);
        return (task.Status is AccessRemediationStatuses.Approved or AccessRemediationStatuses.PendingExecution)
            && task.IsAutomatic && !task.IsDryRunOnly && task.ApprovalCount >= task.RequiredApprovalCount
            && (!task.RequiresJustification || !string.IsNullOrWhiteSpace(task.Justification))
            && (task.TechnicalRoleId.HasValue || task.TechnicalPermissionId.HasValue)
            && (dispatch is null ? automaticDefault : dispatch.Mode == WorkerDispatchModes.AutomaticAfterApproval
                && dispatch.Status is not (WorkerDispatchStatuses.Queued or WorkerDispatchStatuses.Blocked or WorkerDispatchStatuses.DispatchFailed));
    }

    private sealed record RemediationBatch(CertificationRemediationBatchPreview Preview,
        AccessRemediationTask[] Tasks, AccessRemediationTask[] WaitingForReason);
}
