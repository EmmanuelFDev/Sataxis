using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>Resuelve objetivos anteriores que ya no generan ítems, sólo con captura exacta y suficiente.</summary>
internal static class AccessDeviationCertificationClosure
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNameCaseInsensitive = true };

    internal static async Task<IReadOnlyList<AccessDeviationCase>> CloseAbsentTargetsAsync(SataxisDbContext db,
        IReadOnlyCollection<CertificationCampaignRun> runs, CancellationToken ct)
    {
        var closed = new List<AccessDeviationCase>();
        foreach (var run in runs)
        {
            var scope = Read<RunScope>(run.ScopeSnapshotJson);
            var sources = Read<CertificationEvidenceSourceResult[]>(run.EvidenceSourcesJson) ?? [];
            if (scope is null) continue;
            var usable = sources.Where(x => x.CapturedAt.HasValue && CertificationEvidenceSourceEvaluator.IsAvailable(x)
                && x.AbsenceAccountIds is { Count: > 0 }).ToArray();
            var accounts = usable.SelectMany(x => x.AbsenceAccountIds!).Distinct().ToArray();
            if (accounts.Length == 0) continue;
            var connectors = usable.Select(x => x.ConnectorId).Distinct().ToArray();
            var connectorIds = await db.Connectors.AsNoTracking().IgnoreQueryFilters()
                .Where(x => connectors.Contains(x.PublicId)).ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
            var items = await db.CertificationItems.AsNoTracking().Where(x => x.CertificationCampaignRunId == run.Id).ToArrayAsync(ct);
            var candidates = await db.AccessDeviations.AsNoTracking()
                .Where(x => x.AccessDeviationCaseId.HasValue && x.AccountId.HasValue && accounts.Contains(x.AccountId.Value)
                    && (x.Status == AccessDeviationStatuses.Open || x.Status == AccessDeviationStatuses.InReview
                        || x.Status == AccessDeviationStatuses.PendingRemediation))
                .Include(x => x.TrackingCase).ToArrayAsync(ct);
            var identityResolver = await AccessDeviationIdentityResolver.LoadAsync(db, candidates, items, ct);
            foreach (var deviation in candidates.DistinctBy(x => x.AccessDeviationCaseId))
            {
                if (!scope.Contains(deviation) || !deviation.ConnectorId.HasValue
                    || !connectorIds.TryGetValue(deviation.ConnectorId.Value, out var connectorId)) continue;
                var source = usable.FirstOrDefault(x => x.ConnectorId == connectorId
                    && CertificationEvidenceSourceEvaluator.ProvesAbsence(x, deviation.AccountId!.Value));
                if (source is null) continue;
                if (deviation.PersonId.HasValue && items.Any(x => x.PersonId == deviation.PersonId
                    && x.AccessKind == CertificationAccessKinds.AccountDiscovery
                    && x.AccessCode == $"DISCOVERY_{connectorId:N}"
                    && x.AccessComparisonResult == CertificationAccessComparisonResults.NotEvaluable)) continue;
                var evidenceAt = source.CapturedAt!.Value > run.StartedAt ? run.StartedAt : source.CapturedAt.Value;
                var persisted = deviation.TrackingCase!;
                var current = db.AccessDeviationCases.Local.FirstOrDefault(x => x.Id == persisted.Id);
                if (current is null) { db.Entry(persisted).State = EntityState.Unchanged; current = persisted; }
                else if (db.Entry(current).State == EntityState.Unchanged)
                { db.Entry(current).CurrentValues.SetValues(persisted); db.Entry(current).OriginalValues.SetValues(persisted); }
                if (evidenceAt <= current.LastEvidenceAt || current.Status is not
                    (AccessDeviationStatuses.Open or AccessDeviationStatuses.InReview or AccessDeviationStatuses.PendingRemediation)) continue;
                var applicable = items.Where(x => x.AccountId == deviation.AccountId).ToArray();
                var accountResolution = deviation.DeviationType == AccessDeviationTypes.OrphanAccount
                    && applicable.Any(x => x.PersonId.HasValue && x.AccessComparisonResult != CertificationAccessComparisonResults.NotEvaluable);
                var absentAccess = current.Category == "Access" && (deviation.TechnicalRoleId.HasValue || deviation.TechnicalPermissionId.HasValue)
                    && identityResolver.Resolve(deviation, ignoreCertification: true).TargetKey == current.TargetKey
                    && !applicable.Any(x => identityResolver.Resolve(x).TargetKey == current.TargetKey);
                if (!accountResolution && !absentAccess) continue;
                current.Status = AccessDeviationStatuses.Closed; current.LastEvidenceAt = evidenceAt;
                current.ResolvedAt = run.FinishedAt ?? DateTimeOffset.UtcNow;
                current.ResolutionNotes = accountResolution
                    ? "La nueva certificación acreditó la Cuenta vinculada a una Identidad."
                    : "La nueva certificación completa para esta Cuenta y Conector ya no encontró ni requirió el acceso dentro del alcance.";
                AccessDeviationTrackingPersistence.RecordStateChange(db, current, deviation.PublicId, run.PublicId);
                closed.Add(current);
            }
        }
        return closed;
    }

    private static T? Read<T>(string json)
    { try { return JsonSerializer.Deserialize<T>(json, JsonOptions); } catch (JsonException) { return default; } }

    private sealed record RunScope
    {
        public long[] PersonIds { get; init; } = [];
        public long[] AccountIds { get; init; } = [];
        public long[] BusinessApplicationIds { get; init; } = [];
        public long[] TechnicalPlatformIds { get; init; } = [];
        public long[] RoleIds { get; init; } = [];
        public long[] PermissionIds { get; init; } = [];
        public bool Contains(AccessDeviation deviation)
            => (PersonIds.Length == 0 || deviation.PersonId.HasValue && PersonIds.Contains(deviation.PersonId.Value))
                && (AccountIds.Length == 0 || deviation.AccountId.HasValue && AccountIds.Contains(deviation.AccountId.Value))
                && (BusinessApplicationIds.Length == 0 || deviation.BusinessApplicationId.HasValue && BusinessApplicationIds.Contains(deviation.BusinessApplicationId.Value))
                && (TechnicalPlatformIds.Length == 0 || deviation.TechnicalPlatformId.HasValue && TechnicalPlatformIds.Contains(deviation.TechnicalPlatformId.Value))
                && (RoleIds.Length == 0 && PermissionIds.Length == 0
                    || deviation.TechnicalRoleId.HasValue && RoleIds.Contains(deviation.TechnicalRoleId.Value)
                    || deviation.TechnicalPermissionId.HasValue && PermissionIds.Contains(deviation.TechnicalPermissionId.Value));
    }
}
