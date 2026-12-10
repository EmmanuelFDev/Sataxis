using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using System.Text.Json;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>Serializa el seguimiento compartido sin repetir lecturas ni comandos del Conector.</summary>
internal static class AccessDeviationTrackingPersistence
{
    internal static bool HasChanges(SataxisDbContext db)
    {
        // SaveChanges ya detectó los cambios al aplicar la auditoría. Esta consulta no vuelve a recorrer el grafo.
        var automaticDetection = db.ChangeTracker.AutoDetectChangesEnabled;
        try
        {
            db.ChangeTracker.AutoDetectChangesEnabled = false;
            return db.ChangeTracker.Entries<AccessDeviation>().Any(x => x.State is EntityState.Added or EntityState.Modified)
                || AccessDeviationRemediationTracking.ChangedTasks(db).Any()
                || db.ChangeTracker.Entries<CertificationItem>().Any(x => x.State == EntityState.Added && AccessDeviationIdentityResolver.CanClose(x.Entity))
                || db.ChangeTracker.Entries<CertificationCampaignRun>().Any(x => x.State == EntityState.Modified
                    && x.Property(r => r.Status).IsModified && x.Entity.Status == CertificationCampaignRunStatuses.PendingVerification);
        }
        finally
        {
            db.ChangeTracker.AutoDetectChangesEnabled = automaticDetection;
        }
    }

    internal static async Task ApplyAsync(SataxisDbContext db, CancellationToken ct)
    {
        var changed = db.ChangeTracker.Entries<AccessDeviation>()
            .Where(x => (x.State is EntityState.Added or EntityState.Modified) && !x.Entity.IsDeleted).ToArray();
        var remediationTasks = AccessDeviationRemediationTracking.ChangedTasks(db).ToArray();
        var completeItems = db.ChangeTracker.Entries<CertificationItem>()
            .Where(x => x.State == EntityState.Added && AccessDeviationIdentityResolver.CanClose(x.Entity))
            .Select(x => x.Entity).ToArray();
        var completedRuns = db.ChangeTracker.Entries<CertificationCampaignRun>()
            .Where(x => x.State == EntityState.Modified && x.Property(r => r.Status).IsModified
                && x.Entity.Status == CertificationCampaignRunStatuses.PendingVerification).Select(x => x.Entity).ToArray();
        if (changed.Length == 0 && remediationTasks.Length == 0 && completeItems.Length == 0 && completedRuns.Length == 0) return;
        if (db.Database.IsSqlServer())
        {
            await using var command = db.Database.GetDbConnection().CreateCommand();
            command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandTimeout = db.Database.GetCommandTimeout() ?? 30;
            command.CommandText = "DECLARE @result int; EXEC @result = sys.sp_getapplock @Resource=N'SATAxis:AccessDeviationTracking', @LockMode=N'Exclusive', @LockOwner=N'Transaction', @LockTimeout=60000; IF @result < 0 THROW 51000, N'No se pudo bloquear el seguimiento de desvíos.', 1;";
            await command.ExecuteNonQueryAsync(ct);
        }

        if (changed.Length == 0 && completeItems.Length == 0 && completedRuns.Length == 0)
        {
            await AccessDeviationRemediationTracking.ApplyAsync(db, remediationTasks, ct);
            return;
        }

        var resolver = await AccessDeviationIdentityResolver.LoadAsync(db, changed.Select(x => x.Entity).ToArray(), completeItems, ct);
        var identities = changed.ToDictionary(x => x.Entity, x => resolver.Resolve(x.Entity));
        var closing = completeItems.Select(resolver.Resolve).ToArray();
        var keys = identities.Values.Select(x => x.Key).Distinct().ToArray();
        var targets = closing.Select(x => x.TargetKey).Distinct().ToArray();
        var freshCases = await db.AccessDeviationCases.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && (keys.Contains(x.IdentityKey) || targets.Contains(x.TargetKey))).ToListAsync(ct);
        var cases = freshCases.Select(fresh =>
        {
            var tracked = db.AccessDeviationCases.Local.FirstOrDefault(x => x.Id == fresh.Id);
            if (tracked is null) { db.Entry(fresh).State = EntityState.Unchanged; return fresh; }
            if (db.Entry(tracked).State == EntityState.Unchanged)
            { db.Entry(tracked).CurrentValues.SetValues(fresh); db.Entry(tracked).OriginalValues.SetValues(fresh); }
            return tracked;
        }).ToList();
        cases.AddRange(db.AccessDeviationCases.Local.Where(x => db.Entry(x).State == EntityState.Added
            && keys.Contains(x.IdentityKey) && !cases.Contains(x)));
        var byKey = cases.ToDictionary(x => x.IdentityKey);
        var caseIds = cases.Select(x => x.Id).ToArray();
        var exceptions = await (from exception in db.AccessPolicyExceptions.AsNoTracking().IgnoreQueryFilters()
            from deviation in db.AccessDeviations.AsNoTracking().IgnoreQueryFilters()
            where deviation.AccessDeviationCaseId.HasValue && caseIds.Contains(deviation.AccessDeviationCaseId.Value)
                && (exception.AccessDeviationId == deviation.Id || exception.CertificationItemId.HasValue
                    && exception.CertificationItemId == deviation.CertificationItemId)
            select new { CaseId = deviation.AccessDeviationCaseId!.Value, exception.IsDeleted, exception.Status, exception.ExpiresAt }).ToArrayAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var expiredCases = exceptions.GroupBy(x => x.CaseId).Where(group =>
            group.Any(x => x.IsDeleted || x.Status == "Revoked" || x.ExpiresAt <= now)
            && !group.Any(x => !x.IsDeleted && x.Status == "Active" && x.ExpiresAt > now))
            .Select(x => x.Key).ToHashSet();
        var freshSiblings = await db.AccessDeviations.AsNoTracking().Where(x => x.AccessDeviationCaseId.HasValue && caseIds.Contains(x.AccessDeviationCaseId.Value)).ToListAsync(ct);
        var siblings = freshSiblings.Select(fresh =>
        {
            var tracked = db.AccessDeviations.Local.FirstOrDefault(x => x.Id == fresh.Id);
            if (tracked is null) { db.Entry(fresh).State = EntityState.Unchanged; return fresh; }
            if (db.Entry(tracked).State == EntityState.Unchanged)
            { db.Entry(tracked).CurrentValues.SetValues(fresh); db.Entry(tracked).OriginalValues.SetValues(fresh); }
            return tracked;
        }).ToList();
        var origins = identities.Select(pair => Origin(pair.Key, pair.Value)).ToArray();
        var existingOrigins = (await db.AccessDeviationDetections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => origins.Contains(x.OriginKey)).Select(x => x.OriginKey).ToArrayAsync(ct)).ToHashSet();
        existingOrigins.UnionWith(db.AccessDeviationDetections.Local.Select(x => x.OriginKey));
        foreach (var entry in changed)
        {
            var deviation = entry.Entity;
            var identity = identities[deviation];
            var detected = entry.State == EntityState.Added
                || (deviation.Status is not (AccessDeviationStatuses.Closed or AccessDeviationStatuses.Remediated)
                    && (entry.Property(x => x.AccessReconciliationRunId).IsModified
                        || entry.Property(x => x.CertificationItemId).IsModified
                        || entry.Property(x => x.SourceDetectedAt).IsModified));
            if (!byKey.TryGetValue(identity.Key, out var current))
            {
                current = new AccessDeviationCase
                {
                    IdentityKey = identity.Key, TargetKey = identity.TargetKey,
                    CompanyId = identity.CompanyId, CaseNumber = deviation.DeviationNumber,
                    Category = identity.Category, ComparisonResult = identity.Comparison,
                    Status = deviation.Status, Severity = deviation.Severity,
                    AssignedSysUserId = deviation.AssignedSysUserId, DueDate = deviation.DueDate,
                    FirstDetectedAt = identity.DetectedAt, LastDetectedAt = identity.DetectedAt,
                    LastEvidenceAt = identity.EvidenceAt, ResolutionNotes = deviation.ResolutionNotes
                };
                db.AccessDeviationCases.Add(current); cases.Add(current); byKey.Add(identity.Key, current);
            }
            deviation.TrackingCase = current;
            deviation.ConnectorId ??= identity.ConnectorId is > 0 ? identity.ConnectorId : null;
            if (detected && existingOrigins.Add(Origin(deviation, identity)))
            {
                if (current.Status == AccessDeviationStatuses.AcceptedRisk && deviation.Status == AccessDeviationStatuses.Open
                    && expiredCases.Contains(current.Id))
                {
                    current.Status = AccessDeviationStatuses.Open;
                    current.ResolutionNotes = "La excepción vinculada dejó de estar vigente. El desvío requiere revisión.";
                }
                db.AccessDeviationDetections.Add(new AccessDeviationDetection
                {
                    Case = current, Deviation = deviation, OriginKey = Origin(deviation, identity),
                    CertificationCampaignRunId = identity.CertificationRunId,
                    AccessReconciliationRunId = deviation.AccessReconciliationRunId,
                    DetectedAt = identity.DetectedAt, EvidenceAt = identity.EvidenceAt,
                    ComparisonResult = identity.Comparison, Description = deviation.Description, Severity = deviation.Severity
                });
                current.DetectionCount++;
                if (identity.DetectedAt < current.FirstDetectedAt) current.FirstDetectedAt = identity.DetectedAt;
                if (identity.DetectedAt > current.LastDetectedAt) current.LastDetectedAt = identity.DetectedAt;
                if (identity.EvidenceAt > current.LastEvidenceAt)
                {
                    current.LastEvidenceAt = identity.EvidenceAt;
                    current.Severity = deviation.Severity;
                    if (current.Status is AccessDeviationStatuses.Closed or AccessDeviationStatuses.Remediated)
                    { current.Status = AccessDeviationStatuses.Open; current.ResolvedAt = null; current.ResolutionNotes = string.Empty; }
                }
            }
            else if (!detected)
            {
                // Una actualización operativa tardía no acredita recurrencia.
                if (current.Status is AccessDeviationStatuses.Closed or AccessDeviationStatuses.Remediated
                    && deviation.Status is AccessDeviationStatuses.Open or AccessDeviationStatuses.InReview or AccessDeviationStatuses.PendingRemediation)
                    continue;
                var priorStatus = current.Status;
                current.Status = deviation.Status;
                current.AssignedSysUserId = deviation.AssignedSysUserId;
                current.DueDate = deviation.DueDate;
                current.ResolutionNotes = deviation.ResolutionNotes;
                if (deviation.Status is AccessDeviationStatuses.Remediated or AccessDeviationStatuses.Closed)
                {
                    var evidenceAt = entry.Property(x => x.SourceEvidenceAt).IsModified
                        ? deviation.SourceEvidenceAt ?? DateTimeOffset.UtcNow : DateTimeOffset.UtcNow;
                    if (evidenceAt >= current.LastEvidenceAt)
                    { current.ResolvedAt = DateTimeOffset.UtcNow; current.LastEvidenceAt = evidenceAt; }
                    else current.Status = priorStatus;
                }
            }
        }
        foreach (var identity in closing)
            foreach (var current in cases.Where(x => x.TargetKey == identity.TargetKey && identity.EvidenceAt > x.LastEvidenceAt
                && AccessDeviationIdentityResolver.ResolvesCondition(x.ComparisonResult, identity.Comparison)
                && x.Status is AccessDeviationStatuses.Open or AccessDeviationStatuses.InReview or AccessDeviationStatuses.PendingRemediation))
            {
                current.Status = AccessDeviationStatuses.Closed;
                current.ResolvedAt = identity.DetectedAt; current.LastEvidenceAt = identity.EvidenceAt;
                current.ResolutionNotes = "Una nueva evaluación con evidencia suficiente acreditó la resolución del desvío.";
            }
        var additionallyClosed = (await AccessDeviationCertificationClosure.CloseAbsentTargetsAsync(db, completedRuns, ct))
            .Concat(await UncataloguedAccountDeviationClosure.CloseAsync(db, completedRuns, ct)).ToArray();
        foreach (var current in additionallyClosed.Where(x => !cases.Contains(x))) cases.Add(current);
        var additionalIds = additionallyClosed.Select(x => x.Id).Except(caseIds).ToArray();
        if (additionalIds.Length > 0)
            siblings.AddRange(await db.AccessDeviations.Where(x => x.AccessDeviationCaseId.HasValue
                && additionalIds.Contains(x.AccessDeviationCaseId.Value)).ToListAsync(ct));
        foreach (var current in cases)
        {
            var origin = changed.LastOrDefault(x => x.Entity.TrackingCase == current)?.Entity;
            var identity = origin is null ? null : identities[origin];
            var runId = identity?.CertificationRunId ?? closing.Where(x => x.TargetKey == current.TargetKey
                && x.EvidenceAt == current.LastEvidenceAt).Select(x => x.CertificationRunId).FirstOrDefault();
            RecordStateChange(db, current, origin?.PublicId, resolver.PublicRunId(runId));
        }
        // El estado es operativo; la comparación y evidencia histórica del Ítem no se reescriben.
        foreach (var deviation in siblings.Concat(changed.Select(x => x.Entity)).Distinct())
        {
            var current = deviation.TrackingCase;
            if (current is null && deviation.AccessDeviationCaseId.HasValue)
                current = cases.FirstOrDefault(x => x.Id == deviation.AccessDeviationCaseId.Value);
            if (current is null) continue;
            deviation.Status = current.Status; deviation.AssignedSysUserId = current.AssignedSysUserId;
            deviation.DueDate = current.DueDate; deviation.ResolutionNotes = current.ResolutionNotes;
        }
        if (remediationTasks.Length > 0)
            await AccessDeviationRemediationTracking.ApplyAsync(db, remediationTasks, ct);
    }

    internal static void RecordStateChange(SataxisDbContext db, AccessDeviationCase current, Guid? source, Guid? runId)
    {
        var entry = db.Entry(current);
        var added = entry.State == EntityState.Added;
        var priorStatus = added ? "" : entry.OriginalValues.GetValue<string>(nameof(AccessDeviationCase.Status));
        if (!added && priorStatus == current.Status
            && entry.OriginalValues.GetValue<string>(nameof(AccessDeviationCase.ResolutionNotes)) == current.ResolutionNotes
            && entry.OriginalValues.GetValue<long?>(nameof(AccessDeviationCase.AssignedSysUserId)) == current.AssignedSysUserId
            && entry.OriginalValues.GetValue<DateTimeOffset?>(nameof(AccessDeviationCase.DueDate)) == current.DueDate) return;
        var history = JsonSerializer.Deserialize<List<AccessDeviationStateChange>>(current.StateHistoryJson) ?? [];
        DateTimeOffset? evidenceAt = current.LastEvidenceAt == DateTimeOffset.MinValue ? null : current.LastEvidenceAt;
        if (history.LastOrDefault() is { } last && last.Status == current.Status && last.Notes == current.ResolutionNotes
            && last.ResolvedAt == current.ResolvedAt && last.EvidenceAt == evidenceAt) return;
        history.Add(new(added ? current.FirstDetectedAt : DateTimeOffset.UtcNow, priorStatus, current.Status, current.ResolutionNotes,
            evidenceAt, current.ResolvedAt, source, runId));
        current.StateHistoryJson = JsonSerializer.Serialize(history);
    }

    private static string Origin(AccessDeviation deviation, AccessDeviationIdentity identity)
        => AccessDeviationIdentityResolver.Hash(identity.Key + "|" +
            (deviation.CertificationItemId.HasValue ? "cert:" + deviation.CertificationItemId
                : deviation.AccessReconciliationRunId.HasValue ? "rec:" + deviation.AccessReconciliationRunId
                : "record:" + deviation.PublicId + ":" + deviation.SourceDetectedAt?.UtcTicks));
}
