using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonAccessExclusionService
{
    private sealed record Decision(string Origin, Guid? AssignmentId, Guid? Task, int Revokes, int Grants,
        int Retained, bool Scheduled, Guid[]? Rules, string[]? Added, string[]? Removed);
    private sealed record Evidence(Decision? Context);
    private static readonly JsonSerializerOptions EvidenceOptions = new() { PropertyNameCaseInsensitive = true };

    private static Task<Guid?> AssignmentPublicIdAsync(SataxisDbContext db, ExclusionContext context, CancellationToken ct)
    {
        if (context.Assignment is not long id) return Task.FromResult<Guid?>(null);
        return context.Key.Position.HasValue
            ? db.PersonOrganizationalAssignments.IgnoreQueryFilters().Where(a => a.Id == id)
                .Select(a => (Guid?)a.PublicId).SingleOrDefaultAsync(ct)
            : db.PersonAgileRoleAssignments.IgnoreQueryFilters().Where(a => a.Id == id)
                .Select(a => (Guid?)a.PublicId).SingleOrDefaultAsync(ct);
    }

    private sealed record ExclusionTaskContext(Guid? ExclusionAssignmentId);

    private async Task<IReadOnlyList<AccessExclusionOperation>> ActiveOperationsAsync(Guid personId, CancellationToken ct)
    {
        var person = await PersonAsync(personId, ct);
        var tasks = await ExecutionQueueDependencyQuery.ReadCommittedForEntities(db, nameof(Person), [person])
            .AsNoTracking().Where(item => !item.IsDeleted && item.JobType == ExecutionQueueTypes.AccessModelReconciliation
                && item.RequestSource == PersonDefinitionContinuation.Source
                && item.PayloadJson.Contains("\"exclusionAssignmentId\":\"")).ToArrayAsync(ct);
        var snapshots = await GovernedOperationSummaryQuery.ForTasksAsync(db, tasks.Select(x => x.Id).ToArray(),
            includeTrackedChanges: false, ct, loadedTasks: tasks, summaryOnly: true);
        var active = new List<AccessExclusionOperation>();
        foreach (var snapshot in snapshots)
        {
            var summary = snapshot.Summary;
            if (summary.AdministrativeClosure is not null) continue;
            if (summary.Status is not (ExecutionQueueStatuses.Queued or ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Retry)
                && summary.ChildSummary.Active == 0 && summary.ChildSummary.VerificationPending == 0) continue;
            var context = JsonSerializer.Deserialize<ExclusionTaskContext>(snapshot.Task.PayloadJson, EvidenceOptions);
            if (context?.ExclusionAssignmentId is Guid assignmentId)
                active.Add(new(assignmentId, summary with { ActionLabel = "Reconciliar exclusiones",
                    CompactSummary = "Cambio de exclusiones de acceso", CanManageFromContext = false }));
        }
        return active.OrderByDescending(a => a.Operation.RequestedAt).ToArray();
    }

    private static async Task RecordAsync(SataxisDbContext db, IAuditWriter writer, ExclusionContext context,
        Review review, AccessExclusionSelection selection, Guid? task, Guid? assignment, CancellationToken ct)
    {
        var person = await db.Persons.IgnoreQueryFilters().Where(p => p.Id == context.Key.Person)
            .Select(p => p.PublicId).SingleAsync(ct);
        var preview = review.Preview;
        var desired = selection.Targets.ToHashSet();
        var changes = preview.Options.Where(x => x.Selected != desired.Contains(new(x.Kind, x.Id))).ToArray();
        string[] Names(bool removed) => changes.Where(x => x.Selected == removed)
            .Select(x => $"{x.Name} · {x.Code}").ToArray();
        var affected = review.Existing.Concat(review.Desired).Concat(db.PersonAccessExclusions.Local
            .Where(r => ExclusionKey.Of(r) == context.Key && !r.IsDeleted &&
                (context.Key.Position.HasValue ? r.PendingPositionAssignmentId : r.PendingAgileAssignmentId) == context.Assignment))
            .Where(r => r.Id > 0).Select(r => r.PublicId).Distinct().ToArray();
        await writer.WriteChangeAsync("Update", nameof(PersonAccessExclusion), person,
            preview.Options.Where(x => x.Selected).Select(x => new AccessExclusionTarget(x.Kind, x.Id)).ToArray(),
            selection.Targets.ToArray(), new Decision(context.Key.Origin, assignment, task, preview.Revokes,
                preview.Grants, preview.Retained, context.Scheduled, affected, Names(false), Names(true)),
            justification: selection.Reason.Trim(), message: "Se actualizaron las exclusiones de acceso de la Identidad.",
            cancellationToken: ct);
    }

    public async Task<IReadOnlyList<AccessExclusionEvent>> HistoryAsync(Guid personId, Guid? assignmentId,
        Guid? ruleId, CancellationToken ct)
    {
        if (assignmentId.HasValue == ruleId.HasValue)
            throw new ArgumentException("Indique una asignación o una exclusión para consultar el historial.");
        var person = await PersonAsync(personId, ct);
        var rows = await db.AuditLogs.AsNoTracking().Where(a => !a.IsDeleted && a.TargetEntityPublicId == personId
                && a.TargetEntityType == nameof(PersonAccessExclusion) && a.Result == "Success")
            .OrderByDescending(a => a.Timestamp).ThenByDescending(a => a.Id)
            .Select(a => new { a.Timestamp, a.Username, a.Justification, a.NewValuesJson }).ToListAsync(ct);
        var cancelled = await db.PersonAccessExclusions.IgnoreQueryFilters().AsNoTracking()
            .Where(r => r.PersonId == person && r.IsDeleted && r.RemovalReason == Services.AccessExclusionRules.CancelReason)
            .Select(r => r.PublicId).ToListAsync(ct);
        var result = new List<AccessExclusionEvent>();
        foreach (var row in rows)
        {
            ct.ThrowIfCancellationRequested();
            Decision? entry;
            try { entry = JsonSerializer.Deserialize<Evidence>(row.NewValuesJson, EvidenceOptions)?.Context; }
            catch (JsonException) { continue; }
            if (entry is null || (assignmentId.HasValue ? entry.AssignmentId != assignmentId
                : entry.Rules?.Contains(ruleId!.Value) != true)) continue;
            result.Add(new(row.Timestamp, row.Username, row.Justification, entry.Scheduled,
                entry.Added ?? [], entry.Removed ?? [], entry.Revokes, entry.Grants, entry.Retained, entry.Task,
                entry.Scheduled && entry.Rules?.Any(cancelled.Contains) == true));
        }
        return result;
    }
}
