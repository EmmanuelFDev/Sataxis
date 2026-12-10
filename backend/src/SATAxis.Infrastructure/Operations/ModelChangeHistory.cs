using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Índice de negocio sin datos privados. El consumidor aplica su ámbito antes de paginar.</summary>
internal static class ModelChangeHistory
{
    internal sealed record Row
    {
        public required Guid PublicId { get; init; }
        public long? RequestId { get; init; }
        public long? JobId { get; init; }
        public required string EntityType { get; init; }
        public long? EntityId { get; init; }
        public long? RequestedBySysUserId { get; init; }
        public required string OperationType { get; init; }
        public required string Status { get; init; }
        public string? ApprovalStatus { get; init; }
        public DateTimeOffset CreatedAt { get; init; }
        public DateTimeOffset AvailableAt { get; init; }
        public DateTimeOffset? StartedAt { get; init; }
        public DateTimeOffset? FinishedAt { get; init; }
        public DateTimeOffset? AppliedAt { get; init; }
    }

    internal static IQueryable<Row> Query(SataxisDbContext db)
    {
        var types = GovernedExecutionQueueJobTypes.All.ToArray();
        return Query(db, StandaloneJobs(db, db.ExecutionQueueItems.AsNoTracking()
            .Where(job => !job.IsDeleted && types.Contains(job.JobType))), db.ModelChangeRequests.AsNoTracking());
    }

    internal static IQueryable<ExecutionQueueItem> StandaloneJobs(SataxisDbContext db, IQueryable<ExecutionQueueItem> jobs)
        => jobs.Where(job => !db.ModelChangeRequests.IgnoreQueryFilters().Any(r => r.ExecutionQueueItemId == job.Id));

    internal static IQueryable<Row> Query(SataxisDbContext db, IQueryable<ExecutionQueueItem> standaloneJobs,
        IQueryable<ModelChangeRequest> filteredRequests)
    {
        var historical =
            from job in standaloneJobs
            select new Row
            {
                PublicId = job.PublicId, RequestId = null, JobId = job.Id, EntityType = job.EntityType,
                EntityId = job.EntityId, RequestedBySysUserId = job.RequestedBySysUserId,
                OperationType = job.OperationType, Status = job.Status, ApprovalStatus = null,
                CreatedAt = job.CreatedAt, AvailableAt = job.AvailableAt,
                StartedAt = job.StartedAt, FinishedAt = job.FinishedAt,
                AppliedAt = db.AccessChangeEntitySnapshots.Where(s => s.ExecutionQueueItemId == job.Id && !s.IsDeleted)
                    .Select(s => s.AppliedAt).FirstOrDefault()
            };
        var requests = filteredRequests.Select(r => new Row
        {
            PublicId = r.PublicId, RequestId = r.Id, JobId = r.ExecutionQueueItemId, EntityType = r.EntityType,
            EntityId = r.EntityId, RequestedBySysUserId = r.RequestedBySysUserId, OperationType = r.OperationType,
            Status = r.Status, ApprovalStatus = r.ApprovalStatus, CreatedAt = r.CreatedAt, AppliedAt = r.AppliedAt,
            AvailableAt = r.ScheduledAt ?? r.CreatedAt, StartedAt = null, FinishedAt = r.AppliedAt
        });
        return historical.Concat(requests);
    }
}
