using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private Task<List<Guid>> ReadRetryableDiscoveryConnectorIdsAsync(long runId, CancellationToken ct)
        => _db.AccountDiscoveryExecutions.AsNoTracking()
            .Where(discovery => discovery.CertificationCampaignRunId == runId
                && discovery.CertificationCampaignRun!.FinishedAt.HasValue
                && discovery.FinishedAt.HasValue && !discovery.EnumerationComplete
                && (discovery.Status == "Incomplete" || discovery.Status == "Unavailable"))
            .Select(discovery => discovery.Connector!.PublicId).Distinct().ToListAsync(ct);

    private async Task<HashSet<Guid>> ReadRetryableConnectorIdsAsync(CertificationCampaignRun run,
        CancellationToken ct)
    {
        var connectors = (Deserialize<List<CertificationEvidenceSourceResult>>(run.EvidenceSourcesJson) ?? [])
            .Where(CertificationEvidenceSourceEvaluator.RequiresRetry)
            .Select(source => source.ConnectorId).ToHashSet();
        connectors.UnionWith(await ReadRetryableDiscoveryConnectorIdsAsync(run.Id, ct));
        return connectors;
    }
}
