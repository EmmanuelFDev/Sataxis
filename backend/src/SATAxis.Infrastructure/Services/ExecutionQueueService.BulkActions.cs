using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private const int MaximumBulkActionItems = 200;

    public async Task<ExecutionQueueBulkActionResultDto> ExecuteBulkActionAsync(
        ExecutionQueueBulkActionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var ids = ValidateBulkIds(request.Ids);
        var action = Normalize(request.Action).ToLowerInvariant();
        if (action is not ("pause" or "resume" or "retry" or "cancel"))
            throw new InvalidOperationException("La acción masiva solicitada no es válida para la cola del Worker.");

        var result = await SataxisEfTransaction.ExecuteAsync(
            _db,
            async ct =>
            {
                var selectedItems = await _db.ExecutionQueueItems.IgnoreQueryFilters()
                    .Where(item => !item.IsDeleted && ids.Contains(item.PublicId))
                    .ToListAsync(ct);
                if (selectedItems.Count != ids.Length)
                    throw new InvalidOperationException(
                        "Uno o más trabajos seleccionados no existen o fueron eliminados. No se aplicó ninguna acción.");

                var itemsByPublicId = selectedItems.ToDictionary(item => item.PublicId);
                foreach (var id in ids)
                    ValidateBulkActionCandidate(itemsByPublicId[id], action);

                var generalReasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
                var comment = OperationReasonRules.NormalizeAndValidate(request.Comment, generalReasonMode) ?? string.Empty;
                var affected = new List<ExecutionQueueItemDto>(ids.Length);
                foreach (var id in ids)
                {
                    var item = itemsByPublicId[id];
                    try
                    {
                        var result = action switch
                        {
                            "pause" => await PauseByInternalIdAsync(item.Id, comment, ct),
                            "resume" => await ResumeByInternalIdAsync(item.Id, comment, ct),
                            "retry" => await RetryByInternalIdAsync(item.Id, ct),
                            "cancel" => await CancelByInternalIdAsync(item.Id, comment, ct),
                            _ => null
                        };
                        if (result is null) throw new InvalidOperationException("El trabajo dejó de estar disponible.");
                        if (action == "retry")
                            await AddLogAsync(item.Id, "Information", "Se solicitó un reintento manual del trabajo.", comment, ct);
                        if (_audit is not null)
                            await _audit.WriteCapturedOperationReasonAsync(action switch
                                {
                                    "retry" => "ExecutionQueueManualRetried",
                                    "pause" => "ExecutionQueueManualPaused",
                                    "resume" => "ExecutionQueueManualResumed",
                                    _ => "ExecutionQueueManualCancelled"
                                }, nameof(ExecutionQueueItem), item.PublicId, justification: comment,
                                required: generalReasonMode == OperationReasonMode.Required, cancellationToken: ct,
                                module: "Worker", category: "Control", message: "Se solicitó una acción manual sobre el trabajo.");
                        affected.Add(result);
                    }
                    catch (InvalidOperationException exception)
                    {
                        throw new InvalidOperationException(
                            $"El trabajo {item.PublicId} no admite la acción solicitada: {exception.Message}", exception);
                    }
                }

                return new ExecutionQueueBulkActionResultDto(affected.Count, affected);
            },
            cancellationToken,
            IsolationLevel.Serializable);
        var updated = await _db.ExecutionQueueItems.AsNoTracking().Where(x => ids.Contains(x.PublicId)).ToListAsync(cancellationToken);
        return result with { Items = await ToOperationalDtosAsync(updated, cancellationToken) };
    }

    internal static Guid[] ValidateBulkIds(IReadOnlyList<Guid>? requestedIds)
    {
        var ids = requestedIds?.ToArray() ?? Array.Empty<Guid>();
        if (ids.Length == 0)
            throw new InvalidOperationException("Debe seleccionar al menos un trabajo.");
        if (ids.Any(id => id == Guid.Empty))
            throw new InvalidOperationException("Todos los trabajos deben tener un identificador público válido.");
        if (ids.Distinct().Count() != ids.Length)
            throw new InvalidOperationException("La selección contiene trabajos repetidos.");
        if (ids.Length > MaximumBulkActionItems)
            throw new InvalidOperationException($"Sólo se pueden operar hasta {MaximumBulkActionItems} trabajos por lote.");
        return ids;
    }

    private static void ValidateBulkActionCandidate(ExecutionQueueItem item, string action)
    {
        var allowed = action switch
        {
            "pause" => item.Status is (ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Scheduled
                or ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Retry) && !item.PauseRequested && !item.CancelRequested,
            "resume" => item.PauseRequested && item.Status is (ExecutionQueueStatuses.Paused or ExecutionQueueStatuses.Queued
                    or ExecutionQueueStatuses.Scheduled or ExecutionQueueStatuses.Retry) && !item.CancelRequested
                && !AccessRemediationExecutionPolicy.IsExternalPrerequisite(item.WaitingReasonCode),
            "retry" => item.Status == ExecutionQueueStatuses.Failed
                || item.Status == ExecutionQueueStatuses.Paused
                    && AccessRemediationExecutionPolicy.IsExternalPrerequisite(item.WaitingReasonCode),
            "cancel" => item.Status is ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled
                or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Paused
                or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Failed,
            _ => false
        };
        if (!allowed || item.CancelRequested)
            throw new InvalidOperationException(
                $"El trabajo {item.PublicId} no admite la acción '{action}' en estado {item.Status}. No se aplicó ninguna acción.");
    }

}
