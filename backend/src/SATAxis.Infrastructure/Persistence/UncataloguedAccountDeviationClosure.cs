using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>Cierra el caso por ausencia física acreditada, sin borrar su detección histórica.</summary>
internal static class UncataloguedAccountDeviationClosure
{
    internal static async Task<IReadOnlyList<AccessDeviationCase>> CloseAsync(SataxisDbContext db,
        IReadOnlyCollection<CertificationCampaignRun> runs, CancellationToken ct)
    {
        var closed = new List<AccessDeviationCase>();
        foreach (var run in runs)
        {
            var executions = await db.AccountDiscoveryExecutions.AsNoTracking()
                .Where(x => x.CertificationCampaignRunId == run.Id && x.EnumerationComplete && x.FinishedAt.HasValue
                    && x.Error == "" && !x.InheritedExecutionId.HasValue).ToArrayAsync(ct);
            if (executions.Length == 0) continue;
            var connectorIds = executions.Select(x => x.ConnectorId).ToArray();
            var candidates = await db.AccessDeviations.AsNoTracking().Include(x => x.TrackingCase)
                .Where(x => x.AccountId == null && x.CertificationItemId.HasValue && x.AccessDeviationCaseId.HasValue
                    && x.ConnectorId.HasValue && connectorIds.Contains(x.ConnectorId.Value)
                    && x.TrackingCase!.Category == "Account" && x.TrackingCase.ComparisonResult == "Excess"
                    && (x.TrackingCase.Status == AccessDeviationStatuses.Open || x.TrackingCase.Status == AccessDeviationStatuses.InReview
                        || x.TrackingCase.Status == AccessDeviationStatuses.PendingRemediation)).ToArrayAsync(ct);
            if (candidates.Length == 0) continue;
            var itemIds = candidates.Select(x => x.CertificationItemId!.Value).ToArray();
            var items = await db.CertificationItems.AsNoTracking().Where(x => itemIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
            var personIds = candidates.Select(x => x.PersonId).OfType<long>().ToArray();
            var people = await db.Persons.AsNoTracking().Where(x => personIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
            var executionIds = executions.Select(x => x.Id).ToArray();
            var absent = await db.AccountDiscoveryObservations.AsNoTracking().Where(x => executionIds.Contains(x.AccountDiscoveryExecutionId)
                && x.Status == AccountDiscoveryEvidenceStatuses.HistoricalAccountAbsent).ToArrayAsync(ct);
            if (absent.Length == 0) continue;
            foreach (var deviation in candidates)
            {
                if (closed.Any(x => x.Id == deviation.AccessDeviationCaseId) || !deviation.PersonId.HasValue
                    || !people.TryGetValue(deviation.PersonId.Value, out var personId)
                    || !items.TryGetValue(deviation.CertificationItemId!.Value, out var item)
                    || item.AccessKind != CertificationAccessKinds.PlatformAccount || item.AccountId.HasValue) continue;
                var sources = Read<CertificationObservedSource[]>(item.ObservedAccessSourcesJson) ?? [];
                if (sources.Length != 1 || sources[0].SourceType != "PlatformAccount"
                    || sources[0].ConnectorId != deviation.ConnectorId) continue;
                const string prefix = "account-discovery-observation:";
                var reference = sources[0].RawReference;
                if (!reference.StartsWith(prefix, StringComparison.Ordinal)
                    || !Guid.TryParse(reference[prefix.Length..], out var observationId)) continue;
                var original = await db.AccountDiscoveryObservations.AsNoTracking().Include(x => x.AccountDiscoveryExecution)
                    .SingleOrDefaultAsync(x => x.PublicId == observationId, ct);
                if (original is not { Status: "Uncatalogued", AccountId: null } || original.PersonId != deviation.PersonId
                    || original.ExternalAccountId != sources[0].ExternalReference
                    || original.AccountDiscoveryExecution!.CertificationCampaignRunId != item.CertificationCampaignRunId) continue;
                var prior = original.AccountDiscoveryExecution;
                var execution = executions.SingleOrDefault(x => x.ConnectorId == prior.ConnectorId
                    && x.ExternalScope.Length > 0 && x.ExternalScope == prior.ExternalScope
                    && x.ExternalAccountIdType.Length > 0 && x.ExternalAccountIdType == prior.ExternalAccountIdType);
                if (execution is null || !absent.Any(x => x.AccountDiscoveryExecutionId == execution.Id
                    && x.ExternalAccountId == original.ExternalAccountId)
                    || !(Read<Guid[]>(execution.ApplicationIdsJson) ?? []).ToHashSet().SetEquals(Read<Guid[]>(prior.ApplicationIdsJson) ?? [])
                    || !(Read<AccountDiscoveryCoverage[]>(execution.PersonCoverageJson) ?? []).Any(x => x.PersonId == personId
                        && x.Status is "Complete" or "MissingExternalAccount")) continue;
                var persisted = deviation.TrackingCase!;
                var current = db.AccessDeviationCases.Local.FirstOrDefault(x => x.Id == persisted.Id);
                if (current is null) { db.Attach(persisted); current = persisted; }
                else if (db.Entry(current).State == EntityState.Unchanged)
                { db.Entry(current).CurrentValues.SetValues(persisted); db.Entry(current).OriginalValues.SetValues(persisted); }
                var evidenceAt = execution.StartedAt < run.StartedAt ? execution.StartedAt : run.StartedAt;
                if (current.CompanyId != run.CompanyIdSnapshot || evidenceAt <= current.LastEvidenceAt
                    || current.Status is not (AccessDeviationStatuses.Open or AccessDeviationStatuses.InReview or AccessDeviationStatuses.PendingRemediation)) continue;
                current.Status = AccessDeviationStatuses.Closed; current.LastEvidenceAt = evidenceAt;
                current.ResolvedAt = run.FinishedAt ?? DateTimeOffset.UtcNow;
                current.ResolutionNotes = "La nueva enumeración completa del mismo Conector y ámbito confirmó la ausencia del identificador externo de la Cuenta no catalogada.";
                AccessDeviationTrackingPersistence.RecordStateChange(db, current, deviation.PublicId, run.PublicId);
                closed.Add(current);
            }
        }
        return closed;
    }

    private static T? Read<T>(string json)
    { try { return JsonSerializer.Deserialize<T>(json); } catch (JsonException) { return default; } }
}
