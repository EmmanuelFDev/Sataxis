using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Operations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessRemediationTaskService
{
    public async Task<AccessDeviationRemediationContext?> GetDeviationContextAsync(Guid deviationId, CancellationToken ct = default)
    {
        var deviation = await _db.AccessDeviations.AsNoTracking().SingleOrDefaultAsync(d => d.PublicId == deviationId && !d.IsDeleted, ct);
        if (deviation is null) return null;
        var result = await AccessDeviationRemediationQuery.ReadAsync(_db, deviation, deviation.CertificationItemId, ct);
        var row = result.Task is null ? null : (await ProjectOperationalRowsAsync([result.Task], includeQueueCapabilities: true, ct)).Single();
        var related = _db.AccessDeviations.IgnoreQueryFilters().Where(x => !x.IsDeleted
            && (x.Id == deviation.Id || deviation.AccessDeviationCaseId.HasValue && x.AccessDeviationCaseId == deviation.AccessDeviationCaseId)).Select(x => x.Id);
        var proposalId = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityType == nameof(AccessDeviation) && x.EntityId.HasValue && related.Contains(x.EntityId.Value)
                && x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                && (x.Status == "Paused" || x.Status == "Queued" || x.Status == "Scheduled" || x.Status == "Running" || x.Status == "Retry" || x.Status == "Failed"))
            .OrderByDescending(x => x.Id).Select(x => (Guid?)x.PublicId).FirstOrDefaultAsync(ct);
        proposalId ??= await ManualBusinessActionService.OpenDecisions(_db, deviation)
            .Select(x => (Guid?)x.PublicId).SingleOrDefaultAsync(ct);
        var proposal = proposalId.HasValue && _changeTasks is not null ? await _changeTasks.GetByIdAsync(proposalId.Value, ct) : null;
        var summaries = await GovernedOperationSummaryQuery.LatestByEntityAsync(_db, nameof(AccessDeviation),
            new Dictionary<long, Guid> { [deviation.Id] = deviation.PublicId }, ct);
        var recipientProposals = await AccessDeviationRelatedOperationSummaryQuery.LoadAsync(_db,
            new Dictionary<long, Guid> { [deviation.Id] = deviation.PublicId }, ct);
        var relatedOperations = recipientProposals.GetValueOrDefault(deviation.Id) ?? [];
        var operations = RelatedOperationSummaryQuery.Combine(summaries.GetValueOrDefault(deviation.Id) ?? [], relatedOperations);
        return new(row, !result.BlocksDecision && !proposalId.HasValue && !relatedOperations.Any(operation => operation.BlocksEntityOperations),
            proposal, operations);
    }
}
