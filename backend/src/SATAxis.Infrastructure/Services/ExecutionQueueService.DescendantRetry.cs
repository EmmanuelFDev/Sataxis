using SATAxis.Application.Auth;
using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    public async Task<ExecutionQueueRetryPlanDto?> GetDescendantRetryPlanAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var root = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .SingleOrDefaultAsync(x => x.PublicId == id && !x.IsDeleted, cancellationToken);
        if (root is null) return null;
        if (!root.EntitySequence.HasValue && root.JobType != ExecutionQueueTypes.AccessModelPersonReconciliation)
            throw new InvalidOperationException("La selección requiere una operación de modelo o de reconciliación por Persona.");
        var tree = await ExecutionQueueDescendantQuery.LoadAsync(_db, [root.Id], cancellationToken, includeDetachedRetries: true);
        var failedIds = tree[root.Id].Where(x => x.Status == ExecutionQueueStatuses.Failed).Select(x => x.Id).ToArray();
        var targets = new List<ExecutionQueueRetryTargetDto>();
        var reasons = new HashSet<string>();
        foreach (var batch in failedIds.Chunk(MaximumBulkActionItems))
        {
            var rows = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                .Where(x => batch.Contains(x.Id) && !x.IsDeleted).OrderBy(x => x.Id).ToListAsync(cancellationToken);
            var operational = await ToOperationalDtosAsync(rows, cancellationToken);
            for (var index = 0; index < rows.Count; index++)
            {
                var item = rows[index];
                var capability = operational[index].ActionCapabilities?.CanRetry;
                if (item.Status == ExecutionQueueStatuses.Failed && item.AvailableAt <= DateTimeOffset.UtcNow
                    && operational[index].ExternalOutcomeRecovery is null && capability?.Allowed == true)
                    targets.Add(new(item.PublicId, Convert.ToBase64String(item.RowVersion)));
                else if (operational[index].ExternalOutcomeRecovery is not null)
                    reasons.Add("Hay intentos con reserva externa ya resuelta. Se conserva el fallo histórico; cualquier ajuste requiere una operación gobernada nueva.");
                else reasons.Add(item.AvailableAt > DateTimeOffset.UtcNow
                    ? "Hay operaciones con disponibilidad futura; no se adelantan desde esta acción."
                    : capability?.BlockReason ?? "No tiene permiso para reintentar estas operaciones.");
            }
        }
        return new(root.PublicId, Convert.ToBase64String(root.RowVersion), failedIds.Length, targets, reasons.ToArray());
    }

    public async Task<ExecutionQueueRetryResultDto?> RetryDescendantsAsync(Guid id,
        RetryExecutionQueueDescendantsRequest request, CancellationToken cancellationToken = default)
    {
        var generalReasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, cancellationToken);
        var reason = OperationReasonRules.NormalizeAndValidate(request.Reason, generalReasonMode) ?? string.Empty;
        if (request.Targets is null || request.Targets.Count == 0
            || request.Targets.Any(x => x.Id == Guid.Empty || string.IsNullOrWhiteSpace(x.RowVersion))
            || request.Targets.Select(x => x.Id).Distinct().Count() != request.Targets.Count)
            throw new InvalidOperationException("Indique una selección válida de operaciones.");
        if (_db.Database.CurrentTransaction is not null || _db.ChangeTracker.HasChanges())
            throw new InvalidOperationException("El reintento contextual requiere un contexto sin otra operación de negocio pendiente.");
        if (!(await GovernedOperationPermissions.LoadAsync(_db, _currentSysUser, cancellationToken)).WorkerKeys.Contains(WorkerPermissions.Retry))
            throw new UnauthorizedAccessException("No tiene permiso para reintentar operaciones.");
        var plan = await GetDescendantRetryPlanAsync(id, cancellationToken);
        if (plan is null) return null;
        if (plan.RootRowVersion != request.RootRowVersion)
            throw new ResourceVersionConflictException("La operación cambió. Actualice el resumen antes de confirmar el reintento.");
        var admissible = plan.Targets.ToDictionary(x => x.Id, x => x.RowVersion);
        if (request.Targets.Any(x => !admissible.TryGetValue(x.Id, out var version) || version != x.RowVersion))
            throw new ResourceVersionConflictException("Cambió la selección o contiene operaciones ajenas o no reintentables. Actualice el resumen.");
        var rootId = await _db.ExecutionQueueItems.AsNoTracking().Where(x => x.PublicId == id).Select(x => x.Id).SingleAsync(cancellationToken);
        var selectedIds = request.Targets.Select(x => x.Id).ToArray();
        var internalIds = await _db.ExecutionQueueItems.AsNoTracking().Where(x => selectedIds.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.PublicId, x => x.Id, cancellationToken);
        var accepted = 0;
        var messages = new List<string>();
        // Cada reencolado confirma sólo su control y auditoría. No mantener una
        // transacción sobre toda la población mientras otros trabajos renuevan reserva.
        foreach (var target in request.Targets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                _db.ChangeTracker.Clear();
                await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
                {
                    await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
                    if (!(await GovernedOperationPermissions.LoadAsync(_db, _currentSysUser, ct)).WorkerKeys.Contains(WorkerPermissions.Retry))
                        throw new UnauthorizedAccessException("La autorización para reintentar dejó de estar vigente.");
                    var currentReasonMode = await OperationReasonPolicyResolver.ResolveGeneralAsync(_db, ct);
                    OperationReasonRules.NormalizeAndValidate(reason, currentReasonMode);
                    var currentRoot = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [rootId]).AsNoTracking()
                        .IgnoreQueryFilters().SingleAsync(x => !x.IsDeleted, ct);
                    if (Convert.ToBase64String(currentRoot.RowVersion) != request.RootRowVersion)
                        throw new ResourceVersionConflictException("La operación principal cambió durante el reintento. Revise las operaciones restantes.");
                    var item = await _db.ExecutionQueueItems.IgnoreQueryFilters().SingleAsync(x => x.Id == internalIds[target.Id] && !x.IsDeleted, ct);
                    if (Convert.ToBase64String(item.RowVersion) != target.RowVersion || item.Status != ExecutionQueueStatuses.Failed)
                        throw new ResourceVersionConflictException("Una operación seleccionada cambió durante el reintento. Revise las restantes.");
                    var ancestorId = item.ParentExecutionQueueItemId;
                    if (!ancestorId.HasValue && item.EntityType == nameof(AccessRemediationTask) && item.EntityId.HasValue)
                    {
                        var origins = await _db.AccessRemediationTaskOrigins.AsNoTracking().IgnoreQueryFilters()
                            .Where(origin => !origin.IsDeleted && origin.AccessRemediationTaskId == item.EntityId.Value)
                            .Select(origin => origin.ExecutionQueueItemId).Distinct().ToArrayAsync(ct);
                        if (origins.Length == 1) ancestorId = origins[0];
                    }
                    var visited = new HashSet<long> { item.Id };
                    while (ancestorId.HasValue && ancestorId != rootId && visited.Add(ancestorId.Value))
                        ancestorId = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [ancestorId.Value]).AsNoTracking()
                            .IgnoreQueryFilters().Where(x => !x.IsDeleted).Select(x => x.ParentExecutionQueueItemId).SingleOrDefaultAsync(ct);
                    if (ancestorId != rootId)
                        throw new ResourceVersionConflictException("La operación seleccionada dejó de pertenecer a este cambio. Actualice el resumen.");
                    // La revalidación canónica conserva aprobaciones, efecto externo,
                    // tarea vigente, autoridad y exclusión de ejecuciones incompatibles.
                    await RetryByInternalIdAsync(item.Id, ct);
                    await AddLogAsync(item.Id, "Information", "Reintento manual desde la entidad.", reason, ct);
                    if (_audit is not null)
                        await _audit.WriteCapturedOperationReasonAsync("EntityOperationDescendantRetried", nameof(ExecutionQueueItem), item.PublicId,
                            newValues: new { RootId = id }, justification: reason,
                            required: currentReasonMode == OperationReasonMode.Required, cancellationToken: ct,
                            message: "Se reintentó una operación derivada desde su entidad, conservando el alcance seleccionado.");
                    await _db.SaveChangesAsync(ct);
                }, cancellationToken, IsolationLevel.Serializable, retryOperation: false);
                accepted++;
            }
            catch (Exception exception) when (exception is ResourceVersionConflictException or InvalidOperationException
                                              or DbUpdateConcurrencyException or UnauthorizedAccessException)
            {
                // Los controles ya confirmados siguen siendo válidos. No ampliar la
                // selección ni ocultar un cambio concurrente como éxito del conjunto.
                messages.Add(exception is DbUpdateConcurrencyException
                    ? "Cambió una operación seleccionada. Actualice el resumen para revisar las restantes."
                    : exception.Message);
                break;
            }
        }
        return new(accepted, request.Targets.Count - accepted, messages);
    }
}
