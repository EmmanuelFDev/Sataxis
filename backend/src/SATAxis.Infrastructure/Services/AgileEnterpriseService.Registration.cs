using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileEnterpriseService
{
    private Task<T> ExecuteModelRegistrationAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken ct)
    {
        var initialReservation = _db.Database.CurrentTransaction is null;
        return SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token, retryBeforeBusiness: initialReservation);
            return await operation(token);
        }, ct, IsolationLevel.Serializable);
    }

    private Task ExecuteModelRegistrationAsync(Func<CancellationToken, Task> operation, CancellationToken ct)
        => ExecuteModelRegistrationAsync(async token => { await operation(token); return true; }, ct);

    private IQueryable<ExecutionQueueItem> ActiveModelTasks()
        => ActiveModelTasks(ExecutionQueueDependencyQuery.ReadCommitted(_db));

    private IQueryable<ExecutionQueueItem> ActiveModelTasks(string entityType, long entityId)
        => ActiveModelTasks(ExecutionQueueDependencyQuery.ReadCommittedForEntity(_db, entityType, entityId));

    private static IQueryable<ExecutionQueueItem> ActiveModelTasks(IQueryable<ExecutionQueueItem> source)
        => source.AsNoTracking().Where(x => !x.IsDeleted
            && (x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Queued
                || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Retry
                || x.Status == ExecutionQueueStatuses.Running));

    private Task<bool> HasPendingAssignmentChangeAsync(long assignmentId, CancellationToken ct)
        => ExecutionQueueDependencyQuery.ReadCommitted(_db).BlockingModelOperations().AsNoTracking().AnyAsync(x => !x.IsDeleted
            && x.EntityType == nameof(PersonAgileRoleAssignment) && x.EntityId == assignmentId
            && x.Status != ExecutionQueueStatuses.Completed && x.Status != ExecutionQueueStatuses.Cancelled
            && x.Status != ExecutionQueueStatuses.Rejected, ct);

    private Task CaptureRootLifecycleVersionAsync(string entityType, long entityId, long taskId, CancellationToken ct)
        => entityType switch
        {
            nameof(AgileTribe) => GovernedCommandApplicationCheckpoint.CaptureAsync<AgileTribe>(_db, taskId, entityId, ct),
            nameof(AgileSquad) => GovernedCommandApplicationCheckpoint.CaptureAsync<AgileSquad>(_db, taskId, entityId, ct),
            nameof(AgileChapter) => GovernedCommandApplicationCheckpoint.CaptureAsync<AgileChapter>(_db, taskId, entityId, ct),
            nameof(AgileGuild) => GovernedCommandApplicationCheckpoint.CaptureAsync<AgileGuild>(_db, taskId, entityId, ct),
            nameof(AgileRole) => GovernedCommandApplicationCheckpoint.CaptureAsync<AgileRole>(_db, taskId, entityId, ct),
            _ => throw new InvalidOperationException("El tipo del comando Agile no es válido.")
        };
}
