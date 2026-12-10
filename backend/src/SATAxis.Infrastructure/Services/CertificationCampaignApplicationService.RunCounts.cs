using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SqlServerSerialQuery = SATAxis.Infrastructure.Querying.SqlServerSerialQuery;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task<CertificationCampaignRunSummary> ProjectRunSummaryAsync(
        CertificationCampaignRun run,
        Guid campaignId,
        string campaignName,
        string campaignCode,
        CancellationToken cancellationToken)
    {
        var findingResults = new[] { CertificationAccessComparisonResults.Missing,
            CertificationAccessComparisonResults.Excess, CertificationAccessComparisonResults.Forbidden,
            CertificationAccessComparisonResults.Orphan, CertificationAccessComparisonResults.Unmapped };
        var countQuery = _db.CertificationItems.AsNoTracking()
            .Where(item => item.CertificationCampaignRunId == run.Id)
            .GroupBy(item => item.CertificationCampaignRunId)
            .Select(group => new RunAccessCounts
            {
                AccessCount = group.Count(item => item.AccessKind == CertificationAccessKinds.TechnicalRole
                    || item.AccessKind == CertificationAccessKinds.TechnicalPermission),
                CompliantAccessCount = group.Count(item =>
                    (item.AccessKind == CertificationAccessKinds.TechnicalRole
                     || item.AccessKind == CertificationAccessKinds.TechnicalPermission)
                    && item.AccessComparisonResult == CertificationAccessComparisonResults.Compliant),
                DeviationCount = group.Count(item => findingResults.Contains(item.AccessComparisonResult))
            });
        var counts = (await SqlServerSerialQuery.ListAsync(_db, countQuery, cancellationToken)).SingleOrDefault();

        var incidents = await ReadRunIncidentCountsAsync([run.Id], cancellationToken);
        return CertificationRunSummaryProjector.Project(run, campaignId, campaignName,
            counts?.AccessCount ?? 0, incidents.GetValueOrDefault(run.Id), counts?.CompliantAccessCount ?? 0, campaignCode) with
            {
                DeviationCount = counts?.DeviationCount ?? 0,
                RetryableDiscoverySourceCount = (await ReadRetryableDiscoveryConnectorIdsAsync(run.Id, cancellationToken)).Count
            };
    }

    private sealed class RunAccessCounts
    {
        public int AccessCount { get; set; }
        public int CompliantAccessCount { get; set; }
        public int DeviationCount { get; set; }
    }

    private async Task<Dictionary<long, int>> ReadRunIncidentCountsAsync(long[] runIds, CancellationToken ct)
    {
        if (runIds.Length == 0) return [];
        if (_db.Database.IsSqlServer()) return await ReadRunIncidentCountsSqlAsync(runIds, ct);
        // Sólo la página solicitada y resultados que pueden representar una causa.
        // Se preserva el contexto de descubrimiento para no duplicar sus permisos.
        var items = await _db.CertificationItems.AsNoTracking()
            .Where(item => runIds.Contains(item.CertificationCampaignRunId)
                && item.AccessComparisonResult != CertificationAccessComparisonResults.Compliant
                && item.AccessComparisonResult != CertificationAccessComparisonResults.NotApplicable)
            .Select(item => new CertificationItem
            {
                CertificationCampaignRunId = item.CertificationCampaignRunId,
                PersonId = item.PersonId, AccountId = item.AccountId,
                TechnicalPlatformId = item.TechnicalPlatformId, BusinessApplicationId = item.BusinessApplicationId,
                AccessKind = item.AccessKind, AccessCode = item.AccessCode,
                CanonicalAccessKey = item.CanonicalAccessKey,
                AccessComparisonResult = item.AccessComparisonResult,
                IsExpectedAccess = item.IsExpectedAccess,
                AccessEvaluationEvidenceJson = item.AccessEvaluationEvidenceJson
            }).ToArrayAsync(ct);
        return items.GroupBy(item => item.CertificationCampaignRunId).ToDictionary(group => group.Key,
            group => group.GroupBy(item => item.PersonId).Sum(person =>
                CertificationPersonIncidentProjector.Project(person.Select(CertificationEvaluationProjector.Project).ToArray()).Count));
    }
}
