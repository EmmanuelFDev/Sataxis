using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal sealed class CertificationWorkbenchCampaignQueueService
{
    private const string ExecutionQueuePausedKey = "ExecutionQueuePaused";
    private const string AgendaCancellationSource = "CampaignSchedule";

    internal static void RecordAgendaCancellation(ExecutionQueueItem task)
    {
        if (task.StartedAt.HasValue || task.Attempts > 0) return;
        var result = JsonNode.Parse(string.IsNullOrWhiteSpace(task.ResultJson) ? "{}" : task.ResultJson) as JsonObject
            ?? throw new InvalidOperationException("El resultado del trabajo de agenda no contiene un objeto válido.");
        result["cancellationSource"] = AgendaCancellationSource;
        task.ResultJson = result.ToJsonString();
    }

    internal static bool IsUnstartedAgendaCancellation(ExecutionQueueItem task)
    {
        if (task.Status != ExecutionQueueStatuses.Cancelled || task.StartedAt.HasValue || task.Attempts != 0
            || task.EntityType != nameof(CertificationCampaign)
            || !(CertificationCampaignQueueJobTypes.IsEvaluation(task.JobType) || task.JobType == ExecutionQueueTypes.CertificationCampaign)) return false;
        using var result = JsonDocument.Parse(string.IsNullOrWhiteSpace(task.ResultJson) ? "{}" : task.ResultJson);
        return result.RootElement.TryGetProperty("cancellationSource", out var source)
            && source.ValueKind == JsonValueKind.String && source.GetString() == AgendaCancellationSource;
    }

    private readonly IApplicationDataSession _db;
    private readonly IExecutionQueueService _queue;
    private readonly long? _applyingTaskId;
    private IQueryable<ExecutionQueueItem> Queue => _db is SATAxis.Infrastructure.Persistence.EfApplicationDataSession ef
        ? SATAxis.Infrastructure.Persistence.ExecutionQueueDependencyQuery.ReadCommitted(ef.Context) : _db.QueryAll<ExecutionQueueItem>();

    internal CertificationWorkbenchCampaignQueueService(
        IApplicationDataSession db,
        IExecutionQueueService queue,
        long? applyingTaskId = null
    )
    {
        _db = db;
        _queue = queue;
        _applyingTaskId = applyingTaskId;
    }

    internal async Task<bool> IsPausedAsync(
        CancellationToken cancellationToken
    )
    {
        var raw = await _db.QueryAll<SystemParameter>()
            .Where(x => !x.IsDeleted
                && x.Key == ExecutionQueuePausedKey)
            .Select(x => x.Value)
            .FirstOrDefaultAsync(cancellationToken);
        return raw != null
            && (
                raw.Equals(
                    "true",
                    StringComparison.OrdinalIgnoreCase
                )
                || raw == "1"
            );
    }

    internal Task<ExecutionQueueItemDto> EnqueueAsync(
        CertificationCampaign campaign,
        ScopeResult scope,
        DateTimeOffset availableAt,
        string requestSource,
        CancellationToken cancellationToken,
        bool manualAdditional = false
    )
    {
        return _queue.EnqueueAsync(
            CertificationWorkbenchQueueRequestFactory.Create(
                campaign,
                scope,
                availableAt,
                requestSource,
                manualAdditional
            ),
            cancellationToken
        );
    }

    internal async Task<UseCaseResponse?> ValidateCampaignMutationAsync(
        long campaignId,
        CancellationToken cancellationToken, bool checkLocalAtRegistration = false
    )
    {
        // Sólo la edición gobernada compara cada propuesta local con el delta dentro de la misma transacción.
        var local = checkLocalAtRegistration ? null : await _db.Query<ModelChangeRequest>().Where(x => x.EntityType == nameof(CertificationCampaign)
            && x.EntityId == campaignId && x.Status != ModelChangeRequestStatuses.Applied
            && x.Status != ModelChangeRequestStatuses.Withdrawn && x.Status != ModelChangeRequestStatuses.Rejected)
            .Select(x => new { x.PublicId, x.OperationType }).FirstOrDefaultAsync(cancellationToken);
        if (local is not null) return new UseCaseResponse(UseCaseHttpStatus.Conflict, new
        {
            code = local.OperationType == ExecutionOperationTypes.Delete ? "entity-delete-pending" : "entity-change-pending",
            entity = nameof(CertificationCampaign), taskId = local.PublicId,
            deletionTaskId = local.OperationType == ExecutionOperationTypes.Delete ? (Guid?)local.PublicId : null,
            message = "La Campaña tiene una propuesta pendiente y no puede modificarse ni programarse."
        });
        var proposal = await Queue.Where(x => !x.IsDeleted && x.EntityType == nameof(CertificationCampaign)
            && x.EntityId == campaignId && x.Id != _applyingTaskId && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
            && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Queued
                || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Retry
                || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed))
            .OrderByDescending(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (proposal is not null) return new UseCaseResponse(UseCaseHttpStatus.Conflict, new
        {
            code = proposal.OperationType == ExecutionOperationTypes.Delete ? "entity-delete-pending" : "entity-change-pending",
            entity = nameof(CertificationCampaign), taskId = proposal.PublicId,
            deletionTaskId = proposal.OperationType == ExecutionOperationTypes.Delete ? (Guid?)proposal.PublicId : null,
            message = "La Campaña tiene una propuesta pendiente y no puede modificarse ni programarse."
        });
        var publicId = await _db.QueryAll<CertificationCampaign>()
            .Where(campaign => campaign.Id == campaignId)
            .Select(campaign => (Guid?)campaign.PublicId)
            .FirstOrDefaultAsync(cancellationToken);
        if (!publicId.HasValue)
        {
            return null;
        }
        var operations = await GovernedOperationSummaryQuery.LatestByEntityAsync(
            _db,
            ModelActionExecutionPolicies.CertificationCampaignEntityType,
            new Dictionary<long, Guid> { [campaignId] = publicId.Value },
            cancellationToken);
        var activeDeletion = (operations.GetValueOrDefault(campaignId) ?? [])
            .FirstOrDefault(operation => operation.OperationType == ExecutionOperationTypes.Delete
                && (operation.BlocksEntityOperations));
        return activeDeletion is not null
            ? new UseCaseResponse(
                UseCaseHttpStatus.Conflict,
                new
                {
                    code = "entity-delete-pending",
                    entity = ModelActionExecutionPolicies.CertificationCampaignEntityType,
                    deletionTaskId = activeDeletion.TaskId,
                    message = "La campaña tiene una eliminación pendiente y no puede modificarse ni programarse."
                }
            )
            : null;
    }

    internal Task<List<ExecutionQueueItem>> LoadPendingExecutionJobsAsync(
        long campaignId,
        CancellationToken cancellationToken
    )
    {
        return Queue
            .Where(x => x.EntityType == nameof(CertificationCampaign)
                && x.EntityId == campaignId
                && x.JobType == CertificationCampaignQueueJobTypes.Execute
                && (
                    x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Retry
                ))
            .OrderByDescending(x => x.CreatedAt)
            .ToListAsync(cancellationToken);
    }

    internal Task<bool> HasRunningExecutionJobAsync(
        long campaignId,
        CancellationToken cancellationToken
    )
    {
        return Queue.AnyAsync(
            x => x.EntityType == nameof(CertificationCampaign)
                && x.EntityId == campaignId
                && x.JobType == CertificationCampaignQueueJobTypes.Execute
                && x.Status == ExecutionQueueStatuses.Running,
            cancellationToken
        );
    }

    internal Task<bool> HasRunningRecurringJobAsync(
        long campaignId,
        CancellationToken cancellationToken
    )
    {
        return Queue.AnyAsync(
            x => !x.IsDeleted
                && x.EntityType == nameof(CertificationCampaign)
                && x.EntityId == campaignId
                && x.JobType == CertificationCampaignQueueJobTypes.Execute
                && x.Status == ExecutionQueueStatuses.Running
                && x.PayloadJson.Contains("\"scheduledOccurrenceAt\""),
            cancellationToken
        );
    }

    internal async Task<int> CancelPendingRecurringJobsAsync(
        long campaignId,
        string reason,
        CancellationToken cancellationToken
    )
    {
        var jobs = await Queue
            .Where(x => !x.IsDeleted
                && x.EntityType == nameof(CertificationCampaign)
                && x.EntityId == campaignId
                && x.JobType == CertificationCampaignQueueJobTypes.Execute
                && x.PayloadJson.Contains("\"scheduledOccurrenceAt\"")
                && (
                    x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Scheduled
                    || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Paused
                ))
            .ToListAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow;
        foreach (var job in jobs)
        {
            job.Status = ExecutionQueueStatuses.Cancelled;
            job.CancelRequested = true;
            job.CancelRequestedAt = now;
            job.CancelReason = reason;
            job.FinishedAt = now;
            job.ProgressMessage = "Ocurrencia recurrente cancelada antes de ser tomada por el Worker.";
            job.UpdatedAt = now;
            RecordAgendaCancellation(job);
            _db.Update(job);
        }

        return jobs.Count;
    }
}
