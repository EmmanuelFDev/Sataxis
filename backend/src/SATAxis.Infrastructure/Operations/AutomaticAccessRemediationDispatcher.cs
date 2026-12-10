using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed class AutomaticAccessRemediationDispatcher
{
    private const string IdentityResolutionRemediationType = "GovernedAccountResolveOrLink";

    private static readonly string[] QueueableTaskStatuses =
    [
        AccessRemediationStatuses.Approved,
        AccessRemediationStatuses.PendingExecution
    ];

    private readonly SataxisDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly IExecutionQueueService? _executionQueue;
    private readonly IWorkerDispatchModeResolver _modeResolver;

    public AutomaticAccessRemediationDispatcher(
        SataxisDbContext db,
        IAuditWriter audit,
        IExecutionQueueService? executionQueue
    )
    {
        _db = db;
        _audit = audit;
        _executionQueue = executionQueue;
        _modeResolver = new WorkerDispatchModeResolver(db);
    }

    public async Task<bool> TryQueueAsync(
        AccessRemediationTask task,
        string requestSource,
        CancellationToken cancellationToken,
        bool shouldResolveUndecided = false,
        bool isRetry = false,
        long? originExecutionQueueItemId = null
    )
    {
        var isIdentityResolution = task.RemediationType.Equals(
            IdentityResolutionRemediationType,
            StringComparison.OrdinalIgnoreCase);
        if (task.IsDeleted || !QueueableTaskStatuses.Contains(task.Status)
            || task.RequiredApprovalCount > task.ApprovalCount
            || task.RequiredApprovalCount < 0
            || (!isIdentityResolution
                && !task.TechnicalPermissionId.HasValue
                && !task.TechnicalRoleId.HasValue))
        {
            return false;
        }

        var workflow = await _db.ApprovalWorkflows.AsNoTracking().SingleOrDefaultAsync(x =>
            x.SourceType == "Access" && x.SourceId == task.PublicId && x.IsCurrent, cancellationToken);
        if (!await AccessApprovalPolicyValidity.HasContextualAuthorizationAsync(_db, task, workflow, cancellationToken)
            || (task.RequiredApprovalCount > 0 || workflow is not null)
                && await AccessApprovalPolicyValidity.CheckAsync(_db, AccessApprovalPolicyState.From(task), workflow, cancellationToken) is not null)
            return false;

        if (isIdentityResolution)
        {
            if (!task.AccountTechnicalConnectionId.HasValue)
            {
                return false;
            }
            var resolutionStatus = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Id == task.AccountTechnicalConnectionId.Value)
                .Select(x => x.ResolutionStatus)
                .FirstOrDefaultAsync(cancellationToken);
            if (!string.Equals(
                    resolutionStatus,
                    AccountTechnicalConnectionResolutionStatuses.PendingResolution,
                    StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        var decision = WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson);
        if (decision is null && isIdentityResolution)
        {
            decision = WorkerDispatchMetadata.Create(
                WorkerDispatchGroups.TechnicalAccessChange,
                WorkerDispatchModes.AutomaticAfterApproval,
                WorkerDispatchStatuses.PendingApproval,
                string.Empty,
                task.EffectiveGovernancePolicyName,
                task.ApprovalCount,
                task.RequiredApprovalCount);
        }
        if (decision is null)
        {
            if (!shouldResolveUndecided)
            {
                return false;
            }
            var mode = await _modeResolver.ResolveModeAsync(
                WorkerDispatchGroups.TechnicalAccessChange,
                cancellationToken);
            decision = WorkerDispatchMetadata.Create(
                WorkerDispatchGroups.TechnicalAccessChange,
                mode,
                mode == WorkerDispatchModes.Manual
                    ? WorkerDispatchStatuses.WaitingManual
                    : WorkerDispatchStatuses.PendingApproval,
                mode == WorkerDispatchModes.Manual
                    ? "La tarea aprobada espera que una persona seleccione Enviar al Worker."
                    : string.Empty,
                task.EffectiveGovernancePolicyName,
                    task.ApprovalCount,
                    task.RequiredApprovalCount);
            if (mode == WorkerDispatchModes.Manual)
            {
                await RecordDecisionAsync(task, decision, requestSource, cancellationToken);
                return false;
            }
        }

        if (decision.Mode.Equals(WorkerDispatchModes.Manual, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (!decision.Mode.Equals(WorkerDispatchModes.AutomaticAfterApproval, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (decision.Status.Equals(WorkerDispatchStatuses.Queued, StringComparison.OrdinalIgnoreCase)
            || (decision.Status.Equals(WorkerDispatchStatuses.Blocked, StringComparison.OrdinalIgnoreCase)
                || decision.Status.Equals(WorkerDispatchStatuses.DispatchFailed, StringComparison.OrdinalIgnoreCase)) && !isRetry)
        {
            return false;
        }
        if (isRetry && !decision.CanRetry)
        {
            return false;
        }

        var blockReason = ResolveBlockReason(task);
        if (!string.IsNullOrWhiteSpace(blockReason))
        {
            await RecordDecisionAsync(
                task,
                WorkerDispatchMetadata.Create(
                    WorkerDispatchGroups.TechnicalAccessChange,
                    WorkerDispatchModes.AutomaticAfterApproval,
                    WorkerDispatchStatuses.Blocked,
                    blockReason,
                    task.EffectiveGovernancePolicyName,
                    task.ApprovalCount,
                    task.RequiredApprovalCount),
                requestSource,
                cancellationToken);
            return false;
        }

        var activeProcessing = await AccessRemediationProcessingQuery.Active(_db, task.Id).AsNoTracking()
            .Select(item => item.JobType).ToArrayAsync(cancellationToken);
        // Una observación todavía en curso no equivale a un despacho de acceso.
        if (activeProcessing.Contains(ExecutionQueueTypes.AccessRemediationObservation)) return false;
        if (activeProcessing.Length > 0)
        {
            task.Status = AccessRemediationStatuses.PendingExecution;
            await RecordDecisionAsync(
                task,
                WorkerDispatchMetadata.Create(
                    WorkerDispatchGroups.TechnicalAccessChange,
                    WorkerDispatchModes.AutomaticAfterApproval,
                    WorkerDispatchStatuses.Queued,
                    string.Empty,
                    task.EffectiveGovernancePolicyName,
                    task.ApprovalCount,
                    task.RequiredApprovalCount),
                requestSource,
                cancellationToken);
            return false;
        }

        IReadOnlyList<EnqueueExecutionResourceRequest>? resources = task.AccountTechnicalConnectionId.HasValue
            ? [AccessRemediationQueueResources.ForConnection(task.AccountTechnicalConnectionId.Value)]
            : task.AccountId.HasValue
                ? [AccessRemediationQueueResources.ForAccount(task.AccountId.Value)]
                : null;
        ExecutionQueueItemDto queueItem;
        try
        {
            queueItem = await _executionQueue!.EnqueueAsync(new EnqueueExecutionRequest(
                ExecutionQueueTypes.AccessRemediationExecution,
                QueueName: ExecutionQueueNames.IamAccess,
                PayloadJson: JsonSerializer.Serialize(new
                {
                    accessRemediationTaskId = task.Id,
                    isDryRun = false
                }),
                Priority: "High",
                PriorityWeight: isIdentityResolution ? 40 : 30,
                RequestSource: requestSource,
                EntityType: nameof(AccessRemediationTask),
                InternalEntityId: task.Id,
                InternalParentExecutionQueueItemId: originExecutionQueueItemId,
                Resources: resources), cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException
                                          && !(_db.Database.CurrentTransaction is not null
                                               && ContainsDatabaseException(exception)))
        {
            task.ErrorMessage = "El intento de despacho automático al Worker falló antes de encolar la tarea.";
            await RecordDecisionAsync(
                task,
                WorkerDispatchMetadata.Create(
                    WorkerDispatchGroups.TechnicalAccessChange,
                    WorkerDispatchModes.AutomaticAfterApproval,
                    WorkerDispatchStatuses.DispatchFailed,
                    task.ErrorMessage,
                    task.EffectiveGovernancePolicyName,
                    task.ApprovalCount,
                    task.RequiredApprovalCount),
                requestSource,
                cancellationToken,
                failureType: exception.GetType().Name);
            return false;
        }

        task.Status = AccessRemediationStatuses.PendingExecution;
        task.ErrorMessage = string.Empty;
        task.UpdatedAt = DateTimeOffset.UtcNow;
        var queuedDecision = WorkerDispatchMetadata.Create(
            WorkerDispatchGroups.TechnicalAccessChange,
            WorkerDispatchModes.AutomaticAfterApproval,
            WorkerDispatchStatuses.Queued,
            string.Empty,
            task.EffectiveGovernancePolicyName,
            task.ApprovalCount,
            task.RequiredApprovalCount);
        task.WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(queuedDecision);
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync(
            "RemediationAutomaticallyQueued",
            nameof(AccessRemediationTask),
            task.PublicId,
            newValues: new
            {
                ExecutionQueueItemId = queueItem.Id,
                TaskStatus = task.Status,
                task.IsAutomatic,
                queuedDecision.Group,
                queuedDecision.Mode,
                DispatchStatus = queuedDecision.Status,
                queuedDecision.Policy,
                queuedDecision.ApprovalCount,
                queuedDecision.RequiredApprovalCount,
                RequestSource = requestSource
            },
            justification: task.Justification,
            cancellationToken: cancellationToken,
            module: "IAM",
            category: "Remediación",
            message: isIdentityResolution
                ? "La consulta inicial de identidad externa fue enviada automáticamente al Worker."
                : "La tarea técnica gobernada fue enviada automáticamente al Worker.");
        return true;
    }

    private static bool ContainsDatabaseException(
        Exception exception
    )
    {
        if (exception is DbException or DbUpdateException or RegistrationReservationException)
        {
            return true;
        }
        if (exception is AggregateException aggregate)
        {
            return aggregate.InnerExceptions.Any(ContainsDatabaseException);
        }
        return exception.InnerException is not null
               && ContainsDatabaseException(exception.InnerException);
    }

    private string ResolveBlockReason(
        AccessRemediationTask task
    )
    {
        if (_executionQueue is null)
        {
            return "El servicio de cola del Worker no está disponible.";
        }
        if (!task.IsAutomatic)
        {
            return "El Conector o la operación efectiva requiere ejecución manual externa y no admite despacho automático.";
        }
        if (task.IsDryRunOnly)
        {
            return "La tarea es una simulación y no puede despacharse automáticamente.";
        }
        if (task.RequiresJustification && string.IsNullOrWhiteSpace(task.Justification))
        {
            return "La política efectiva requiere una justificación antes del despacho.";
        }
        return string.Empty;
    }

    private async Task RecordDecisionAsync(
        AccessRemediationTask task,
        WorkerDispatchDecisionDto decision,
        string requestSource,
        CancellationToken cancellationToken,
        string failureType = ""
    )
    {
        var serialized = WorkerDispatchMetadata.Serialize(decision);
        if (string.Equals(task.WorkerDispatchMetadataJson, serialized, StringComparison.Ordinal))
        {
            return;
        }
        task.WorkerDispatchMetadataJson = serialized;
        task.UpdatedAt = DateTimeOffset.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync(
            "WorkerDispatchDecisionRecorded",
            nameof(AccessRemediationTask),
            task.PublicId,
            newValues: new
            {
                decision.Group,
                decision.Mode,
                decision.Status,
                decision.BlockReason,
                decision.Policy,
                decision.ApprovalCount,
                decision.RequiredApprovalCount,
                decision.DecidedAt,
                RequestSource = requestSource,
                FailureType = failureType
            },
            justification: task.Justification,
            cancellationToken: cancellationToken,
            module: "IAM",
            category: "Despacho Worker",
            severity: decision.Status is WorkerDispatchStatuses.Blocked or WorkerDispatchStatuses.DispatchFailed
                ? "Warning"
                : "Information",
            message: string.IsNullOrWhiteSpace(decision.BlockReason)
                ? "Se registró la decisión de despacho de la tarea técnica gobernada."
                : decision.BlockReason);
    }
}
