using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AgileExpirationService
{
    /// <summary>Actualiza sólo el calendario de la fuente aplicada, dentro de su transacción.</summary>
    internal async Task RefreshSourceScheduleAsync(string sourceType, long sourceId, CancellationToken ct,
        long? authorizingTaskId = null)
    {
        var now = DateTimeOffset.UtcNow;
        var candidates = await LoadCandidatesAsync(ct);
        var end = candidates.Expirations.SingleOrDefault(x => x.SourceType == sourceType && x.SourceId == sourceId);
        var start = candidates.Activations.SingleOrDefault(x => x.SourceType == sourceType && x.SourceId == sourceId);
        if (start is not null && sourceType == nameof(PersonAgileRoleAssignment) && authorizingTaskId is long approvalId)
        {
            var approval = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [approvalId]).AsNoTracking().SingleOrDefaultAsync(ct);
            if (approval is not null && AgileAssignmentAccountChoices.Read(approval) is { } choices
                && choices.EffectiveStart is { } boundary && boundary > now
                && choices.Decisions.Count > 0
                && await ReadAccountPreparationStartAsync(sourceId, approvalId, ct) == boundary)
                start = start with { ActivationAt = boundary };
        }
        if (start is not null && (await ReadIndependentStartsAsync([start], ct)).Count == 0) start = null;
        var expiryPrefix = $"AgileExpiration:{sourceType}:";
        var startPrefix = $"AgileActivation:{sourceType}:";
        var currentEnd = end is null ? null : $"{expiryPrefix}{end.ExpirationAt.UtcDateTime.Ticks}";
        var currentStart = start is null ? null : $"{startPrefix}{start.ActivationAt.UtcDateTime.Ticks}";
        var obsolete = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.EntityId == sourceId && x.Attempts == 0
                && (x.RequestSource == "SATAxis.AgileExpiration" && x.EntityType.StartsWith(expiryPrefix) && x.EntityType != currentEnd
                    || x.RequestSource == "SATAxis.AgileValidity" && x.EntityType.StartsWith(startPrefix) && x.EntityType != currentStart)
                && (x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Queued
                    || x.Status == ExecutionQueueStatuses.Paused || x.Status == ExecutionQueueStatuses.Retry)).ToArrayAsync(ct);
        var replaced = obsolete.ToList();
        if (sourceType == nameof(PersonAgileRoleAssignment))
        {
            var assignment = await _db.PersonAgileRoleAssignments.AsNoTracking().SingleOrDefaultAsync(row => row.Id == sourceId, ct);
            var period = assignment is not null && IsActiveAssignmentStatus(assignment.Status)
                ? (await AgileEnterpriseService.ReadAssignmentValidityAsync(_db, assignment, ct)).EffectiveValidity : null;
            var effectiveStart = period is { HasOverlap: true } ? period.Value.ValidFrom : null;
            var integralStarts = await ExecutionQueueDependencyQuery.ReadCommittedForEntity(_db, sourceType, sourceId).AsTracking()
                .Where(row => !row.IsDeleted && row.RequestSource == PersonDefinitionContinuation.Source
                    && row.Status == ExecutionQueueStatuses.Scheduled && row.AvailableAt != effectiveStart).ToArrayAsync(ct);
            replaced.AddRange(integralStarts.Where(row => PersonIntegralAccountRoutes.ReadGroupId(row).HasValue));
        }
        if (replaced.Count > 0)
            await AssignmentPlanTaskCancellation.CancelAsync(_db, replaced, now, ct,
                "Programación sustituida por el cambio de vigencia aprobado y aplicado.");
        if (start is not null && start.ActivationAt > now)
            await RegisterAuthorizedStartAsync(start, now, ct, authorizingTaskId);
        if (end is not null)
        {
            var policy = ResolvePolicy(await LoadPoliciesAsync(ct), sourceType, sourceId);
            if (end.ExpirationAt <= now.AddDays(policy.NoticeDays))
                await EnsureTaskAsync(end, policy, now, ct,
                    await ReadAppliedEndAuthorizationAsync(sourceType, sourceId, end.ExpirationAt, authorizingTaskId, ct));
        }
        await _db.SaveChangesAsync(ct);
    }

    private static long? ReadAccountActivationApprovalId(Dictionary<string, object?> definition)
        => definition.GetValueOrDefault("accountApprovalId") is JsonElement { ValueKind: JsonValueKind.Number } approval
            && approval.TryGetInt64(out var id) && id > 0 ? id : null;

    private async Task<DateTimeOffset?> ReadAccountPreparationStartAsync(long assignmentId, long approvalId, CancellationToken ct)
    {
        var approval = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [approvalId]).AsNoTracking()
            .SingleOrDefaultAsync(item => item.EntityId == assignmentId, ct);
        var assignment = approval is null ? null : await AgileAssignmentAccountChoices.ReadAppliedAssignmentAsync(_db, approval, ct);
        if (assignment is null || !IsActiveAssignmentStatus(assignment.Status)) return null;
        var (_, period) = await AgileEnterpriseService.ReadAssignmentValidityAsync(_db, assignment, ct);
        return period is { HasOverlap: true } ? period.Value.ValidFrom : null;
    }

    private async Task<IReadOnlyList<AcceptedLogicalAccountDecision>?> ReadActivationAccountDecisionsAsync(
        ActivationCandidate candidate, CancellationToken ct)
    {
        if (candidate.SourceType != nameof(PersonAgileRoleAssignment)) return null;
        var taskId = await _db.PersonAgileRoleAssignments.AsNoTracking().Where(row => row.Id == candidate.SourceId)
            .Select(row => row.ExecutionQueueItemId).SingleOrDefaultAsync(ct);
        if (!taskId.HasValue) return null;
        var origin = await ExecutionQueueDependencyQuery.ReadCommittedForIds(_db, [taskId.Value]).AsNoTracking()
            .SingleOrDefaultAsync(row => !row.IsDeleted
                && (row.Status == ExecutionQueueStatuses.Running || row.Status == ExecutionQueueStatuses.Completed)
                && row.EntityId == candidate.SourceId, ct);
        if (origin is null || AgileAssignmentAccountChoices.Read(origin) is not { } choices
            || choices.EffectiveStart != candidate.ActivationAt
            || await AgileAssignmentAccountChoices.ReadAppliedAssignmentAsync(_db, origin, ct) is null)
            return null;
        return choices.Decisions;
    }

    private async Task<Guid?> ReadAppliedEndAuthorizationAsync(string sourceType, long sourceId, DateTimeOffset end,
        long? authorizingTaskId, CancellationToken ct)
        => (await ReadAppliedScheduleAuthorizationAsync(sourceType, sourceId, end, false, authorizingTaskId, ct))?.PublicId;

    private async Task<ExecutionQueueItem?> ReadAppliedScheduleAuthorizationAsync(string sourceType, long sourceId,
        DateTimeOffset boundary, bool start, long? authorizingTaskId, CancellationToken ct)
    {
        if (!authorizingTaskId.HasValue) return null;
        var root = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleOrDefaultAsync(x => !x.IsDeleted && x.Id == authorizingTaskId && x.EntityType == sourceType && x.EntityId == sourceId, ct);
        if (root is null || root.CreatedAt >= boundary
            || root.Status is not (ExecutionQueueStatuses.Running or ExecutionQueueStatuses.Completed)) return null;
        var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleOrDefaultAsync(x => !x.IsDeleted
            && x.ExecutionQueueItemId == root.Id && x.EntityType == sourceType && x.EntityId == sourceId
            && x.AppliedAt != null && x.RevertedAt == null, ct);
        if (snapshot is null) return null;
        DateTimeOffset? before;
        DateTimeOffset? after;
        if (start)
        {
            TemporalValidityAuthorization.TryStart(snapshot.BeforeJson, out before);
            if (!TemporalValidityAuthorization.TryStart(snapshot.AfterJson, out after)) return null;
        }
        else
        {
            TemporalValidityAuthorization.TryEnd(snapshot.BeforeJson, out before);
            if (!TemporalValidityAuthorization.TryEnd(snapshot.AfterJson, out after)) return null;
        }
        var accountsAuthorizeStart = start && after <= boundary
            && AgileAssignmentAccountChoices.Read(root)?.EffectiveStart == boundary
            && await ReadAccountPreparationStartAsync(sourceId, root.Id, ct) == boundary;
        if (!accountsAuthorizeStart && (after != boundary || before == after && !BecomesActive(snapshot.BeforeJson, snapshot.AfterJson)))
            return null;
        return await ModelChangeApprovalGate.IsSatisfiedAsync(_db, root, ct) ? root : null;
    }

    private static bool BecomesActive(string beforeJson, string afterJson)
        => !SnapshotIsActive(beforeJson) && SnapshotIsActive(afterJson);

    private static bool SnapshotIsActive(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
        foreach (var property in document.RootElement.EnumerateObject())
            if (property.Name.Equals("Status", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.String)
                return IsActiveModelStatus(property.Value.GetString());
        return false;
    }

    private static Guid? ReadScheduleAuthorization(string? json)
    {
        if (json is null) return null;
        using var document = JsonDocument.Parse(json);
        if (!document.RootElement.TryGetProperty("authorizingTaskPublicId", out var value) || value.ValueKind == JsonValueKind.Null) return null;
        if (value.ValueKind == JsonValueKind.String && value.TryGetGuid(out var id)) return id;
        throw new InvalidOperationException("El comprobante de vencimiento no conserva una autorización válida.");
    }
}
