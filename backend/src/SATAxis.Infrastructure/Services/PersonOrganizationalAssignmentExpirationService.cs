using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed class PersonOrganizationalAssignmentExpirationService
{
    private readonly SataxisDbContext _db;

    public PersonOrganizationalAssignmentExpirationService(SataxisDbContext db)
    {
        _db = db;
    }

    public Task<int> DiscoverDueAsync(
        DateTimeOffset now,
        CancellationToken cancellationToken = default
    ) =>
        SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            const int batchSize = 100;
            var enqueued = 0;
            DateTimeOffset? lastExpirationAt = null;
            long lastAssignmentId = 0;

            while (enqueued < batchSize)
            {
                var expiredAssignments = await (
                    from assignment in _db.PersonOrganizationalAssignments.IgnoreQueryFilters().AsNoTracking()
                    join person in _db.Persons.IgnoreQueryFilters().AsNoTracking()
                        on assignment.PersonId equals person.Id
                    where !assignment.IsDeleted
                          && !person.IsDeleted && !person.CreationPending
                          // El historial demo no representa un vencimiento por ejecutar.
                          && assignment.AssignmentSource != "TestData"
                          // Cambiar principal conserva ambas asignaciones en períodos nuevos.
                          && assignment.ClosureReason != PersonOrganizationalAssignmentClosureReasons.PrimaryChange
                          && assignment.ValidTo.HasValue
                          && assignment.ValidTo <= now
                          // El movimiento ya conserva su transición y su alcance: no duplicar la baja.
                          && !_db.PersonOrganizationalMovements.Any(m => !m.CancelledAt.HasValue
                              && (m.SourceAssignmentId == assignment.Id
                                  || m.TargetAssignmentId == assignment.Id && m.ReturnAssignmentId.HasValue))
                          && (!lastExpirationAt.HasValue
                              || assignment.ValidTo > lastExpirationAt
                              || assignment.ValidTo == lastExpirationAt && assignment.Id > lastAssignmentId)
                    orderby assignment.ValidTo, assignment.Id
                    select new
                    {
                        assignment.Id,
                        assignment.PublicId,
                        assignment.PersonId,
                        assignment.ValidTo,
                        person.EmployeeNumber
                    })
                    .Take(batchSize)
                    .ToListAsync(ct);
                if (expiredAssignments.Count == 0)
                {
                    break;
                }

                var assignmentIds = expiredAssignments.Select(x => x.Id).ToArray();
                var registeredExpirations = await ExecutionQueueDependencyQuery.ReadCommitted(_db).IgnoreQueryFilters().AsNoTracking()
                    .Where(x => !x.IsDeleted
                        && x.JobType == ExecutionQueueTypes.AccessModelReconciliation
                        && x.OperationType == ExecutionOperationTypes.RemoveRelation
                        && x.EntityType == nameof(PersonOrganizationalAssignment)
                        && x.EntityId.HasValue && assignmentIds.Contains(x.EntityId.Value)
                        && (x.RequestSource == "SATAxis.FormalOrganizationExpiration"
                            || x.RequestSource == "SATAxis.FormalOrganizationLifecycle"))
                    .ToListAsync(ct);

                foreach (var assignment in expiredAssignments)
                {
                    var expirationAt = assignment.ValidTo!.Value;
                    // Una causa registrada conserva su tarea incluso si falló o fue cancelada.
                    // El scheduler no acredita éxito ni reemplaza el reintento manual.
                    if (registeredExpirations.Any(x => x.EntityId == assignment.Id
                        && MatchesExpiration(x, expirationAt)))
                    {
                        continue;
                    }

                    var task = new ExecutionQueueItem
                    {
                        QueueName = ExecutionQueueNames.IamAccess,
                        JobType = ExecutionQueueTypes.AccessModelReconciliation,
                        OperationType = ExecutionOperationTypes.RemoveRelation,
                        Status = ExecutionQueueStatuses.Queued,
                        Priority = "High",
                        PriorityWeight = 35,
                        PayloadJson = JsonSerializer.Serialize(new
                        {
                            personIds = new[] { assignment.PersonId },
                            operationType = ExecutionOperationTypes.RemoveRelation,
                            execute = true,
                            dryRun = false,
                            reason = $"Vencimiento de la asignación organizativa de la Identidad {assignment.EmployeeNumber} ({assignment.PublicId:D}).",
                            entityType = nameof(PersonOrganizationalAssignment),
                            entityId = assignment.Id,
                            expirationAt
                        }),
                        RequestSource = "SATAxis.FormalOrganizationExpiration",
                        EntityType = nameof(PersonOrganizationalAssignment),
                        EntityId = assignment.Id,
                        CorrelationId = Guid.NewGuid().ToString("N"),
                        AvailableAt = expirationAt,
                        MaxAttempts = 3,
                        ProgressMessage = $"Período organizativo vencido el {expirationAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC; pendiente de reconciliación."
                    };
                    await ExecutionQueueModelRegistration.RegisterNewAsync(
                        _db, task, new[] { assignment.PersonId }, declaredResources: null,
                        baseSnapshotJson: "{}", ct);
                    await new OrganizationalAssignmentReconciliationCheckpointService(_db)
                        .CaptureAsync(task, assignment.PersonId, assignment.Id, null, ct);
                    await TemporalAccessDestinationBinding.CaptureAsync(_db, task, ct);
                    await OrganizationalNoticeService.CaptureAsync(_db, task, "Expire", assignment.Id,
                        expirationAt, ct, automatic: true, now: now);
                    enqueued++;
                    if (enqueued == batchSize)
                    {
                        break;
                    }
                }

                var last = expiredAssignments[^1];
                lastExpirationAt = last.ValidTo;
                lastAssignmentId = last.Id;
            }

            await OrganizationalNoticeService.DiscoverDueAsync(_db, now, ct);
            if (enqueued > 0 || _db.ChangeTracker.HasChanges())
            {
                await _db.SaveChangesAsync(ct);
            }
            return enqueued;
        }, cancellationToken, IsolationLevel.Serializable);

    private static bool MatchesExpiration(ExecutionQueueItem task, DateTimeOffset expirationAt)
    {
        try
        {
            using var payload = JsonDocument.Parse(task.PayloadJson);
            // AvailableAt puede quedar después del fin efectivo si el cierre
            // se aplica tarde. La causa conserva la fecha efectiva del período.
            var dateProperty = task.RequestSource == "SATAxis.FormalOrganizationLifecycle" ? "effectiveAt" : "expirationAt";
            return payload.RootElement.TryGetProperty(dateProperty, out var value)
                && value.TryGetDateTimeOffset(out var registeredAt)
                && registeredAt == expirationAt;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
