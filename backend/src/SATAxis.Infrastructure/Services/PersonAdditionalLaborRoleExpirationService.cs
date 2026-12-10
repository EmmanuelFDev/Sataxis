using System.Text.Json;
using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed class PersonAdditionalLaborRoleExpirationService
{
    private readonly SataxisDbContext _db;

    public PersonAdditionalLaborRoleExpirationService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task<int> DiscoverDueAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default
    )
    {
        return await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            const int batchSize = 100;
            DateTimeOffset? lastExpirationAt = null;
            long lastAssignmentId = 0;
            var enqueued = 0;
            while (enqueued < batchSize)
            {
                var expiredAssignments = await (
                        from assignment in _db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().AsNoTracking()
                        join person in _db.Persons.IgnoreQueryFilters().AsNoTracking()
                            on assignment.PersonId equals person.Id
                        join laborRole in _db.LaborRoles.IgnoreQueryFilters().AsNoTracking()
                            on assignment.LaborRoleId equals laborRole.Id
                        where !assignment.IsDeleted
                              && !person.IsDeleted && !person.CreationPending
                              && !laborRole.IsDeleted
                              && assignment.ValidTo.HasValue
                              && assignment.ValidTo <= now
                              && (!lastExpirationAt.HasValue || assignment.ValidTo > lastExpirationAt
                                  || assignment.ValidTo == lastExpirationAt && assignment.Id > lastAssignmentId)
                        orderby assignment.ValidTo, assignment.Id
                        select assignment)
                    .Take(batchSize)
                    .ToListAsync(ct);
                if (expiredAssignments.Count == 0) break;
                var assignmentIds = expiredAssignments.Select(x => x.Id).ToArray();
                var registered = await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AsNoTracking()
                    .Where(x => !x.IsDeleted && x.JobType == ExecutionQueueTypes.LaborRoleRemoval
                        && x.EntityType == nameof(PersonAdditionalLaborRoleAssignment)
                        && x.EntityId.HasValue && assignmentIds.Contains(x.EntityId.Value)).ToArrayAsync(ct);

                foreach (var assignment in expiredAssignments)
                {
                    if (registered.Any(x => x.EntityId == assignment.Id && (x.Status is ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Scheduled
                            or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Retry or ExecutionQueueStatuses.Paused
                            || MatchesExpiration(x, assignment.ValidTo!.Value))))
                    {
                        continue;
                    }

                    var snapshot = JsonSerializer.Serialize(AdditionalLaborRoleRemovalRegistration.Snapshot(assignment));
                    var payload = JsonSerializer.Serialize(new
                    {
                        entityType = nameof(PersonAdditionalLaborRoleAssignment), entityId = assignment.Id,
                        operationVariant = AdditionalLaborRoleRemovalRegistration.ExpirationVariant,
                        baseRowVersion = Convert.ToBase64String(assignment.RowVersion), beforeJson = snapshot, afterJson = snapshot,
                        personId = assignment.PersonId,
                        assignmentId = assignment.Id,
                        operationType = ExecutionOperationTypes.RemoveRelation,
                        execute = true,
                        dryRun = false,
                        reason = $"Vencimiento automático de la asignación de Rol Laboral adicional #{assignment.Id}.",
                        force = false
                    });
                    var task = new ExecutionQueueItem
                    {
                        QueueName = ExecutionQueueNames.IamAccess,
                        JobType = ExecutionQueueTypes.LaborRoleRemoval,
                        OperationType = ExecutionOperationTypes.RemoveRelation,
                        Status = ExecutionQueueStatuses.Queued,
                        Priority = "High",
                        PriorityWeight = 35,
                        PayloadJson = payload,
                        RequestSource = AdditionalLaborRoleRemovalRegistration.ExpirationSource,
                        EntityType = nameof(PersonAdditionalLaborRoleAssignment),
                        EntityId = assignment.Id,
                        CorrelationId = Guid.NewGuid().ToString("N"),
                        AvailableAt = now,
                        MaxAttempts = 3,
                        ProgressMessage = $"Asignación vencida el {assignment.ValidTo!.Value.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC; pendiente de revocación técnica."
                    };
                    task = await ExecutionQueueModelRegistration.RegisterNewAsync(
                        _db,
                        task,
                        new[] { assignment.PersonId },
                        declaredResources: null,
                        baseSnapshotJson: snapshot,
                        cancellationToken);
                    task.RequestedBySysUserId = await AccessRemediationRequesterResolver.ForOriginAsync(_db, task.Id, ct);
                    await new AdditionalLaborRoleReconciliationCheckpointService(_db).CaptureAsync(task, ct);
                    await TemporalAccessDestinationBinding.CaptureAsync(_db, task, cancellationToken);
                    _db.AccessChangeEntitySnapshots.Add(new AccessChangeEntitySnapshot
                    {
                        ExecutionQueueItemId = task.Id, EntityType = nameof(PersonAdditionalLaborRoleAssignment),
                        EntityId = assignment.Id, BeforeJson = snapshot, AfterJson = snapshot
                    });
                    enqueued++;
                    if (enqueued == batchSize) break;
                }
                var last = expiredAssignments[^1];
                lastExpirationAt = last.ValidTo;
                lastAssignmentId = last.Id;
            }

            if (enqueued > 0)
            {
                await _db.SaveChangesAsync(cancellationToken);
            }
            return enqueued;
        }, cancellationToken, IsolationLevel.Serializable);
    }

    private static bool MatchesExpiration(ExecutionQueueItem task, DateTimeOffset due)
    {
        if (task.RequestSource != AdditionalLaborRoleRemovalRegistration.ExpirationSource) return false;
        try
        {
            using var payload = JsonDocument.Parse(task.PayloadJson);
            if (payload.RootElement.ValueKind != JsonValueKind.Object || !payload.RootElement.TryGetProperty("operationVariant", out var variant)
                || variant.ValueKind != JsonValueKind.String || variant.GetString() != AdditionalLaborRoleRemovalRegistration.ExpirationVariant
                || !payload.RootElement.TryGetProperty("beforeJson", out var value) || value.ValueKind != JsonValueKind.String)
                throw new InvalidOperationException("La tarea de vencimiento no conserva su causa original; revise ese comprobante antes de continuar.");
            using var snapshot = JsonDocument.Parse(value.GetString()!);
            if (snapshot.RootElement.ValueKind != JsonValueKind.Object || !snapshot.RootElement.TryGetProperty("ValidTo", out var end)
                || end.ValueKind != JsonValueKind.String || !end.TryGetDateTimeOffset(out var expiration))
                throw new InvalidOperationException("La tarea de vencimiento no conserva una fecha válida; revise ese comprobante antes de continuar.");
            return expiration == due;
        }
        catch (JsonException error)
        {
            throw new InvalidOperationException("La tarea de vencimiento no conserva una definición válida; no se generó otra tarea para reemplazarla.", error);
        }
    }
}
