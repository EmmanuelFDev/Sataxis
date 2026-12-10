using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Certification;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private sealed record IncidentItemScope(PersonRunHeader Run, long? PersonId);

    private async Task<IncidentItemScope?> FindIncidentItemScopeAsync(Guid runId, Guid rootItemId, CancellationToken ct)
    {
        var header = await FindReadRunHeaderAsync(runId, ct);
        if (header is null) return null;
        var item = await _db.CertificationItems.AsNoTracking()
            .Where(row => row.CertificationCampaignRunId == header.Id && row.PublicId == rootItemId)
            .Select(row => new { row.PersonId }).SingleOrDefaultAsync(ct);
        return item is null ? null : new(header, item.PersonId);
    }

    public Task<CertificationIncidentDeviationPage?> GetRunIncidentDeviationsAsync(Guid runId, Guid rootItemId,
        string incidentId, int page=1, int pageSize=20, CancellationToken cancellationToken=default)
        => SataxisEfTransaction.ExecuteReadOnlyAsync<CertificationIncidentDeviationPage?>(_db, async ct =>
        {
            var scope = await FindIncidentItemScopeAsync(runId, rootItemId, ct);
            if (scope is null) return null;
            var sources = await ReadOverviewEvidenceSourcesAsync(scope.Run.Id, ct);
            var index = await PrepareIncidentReadIndexAsync(scope.Run.Id, sources, ct, true, scope.PersonId);
            try
            {
                object? found;
                await using (var count = PersonQueryCommand($"SELECT RelatedDeviationCount FROM {index.Headers} WHERE IncidentId=@incident;",
                    ("@incident", incidentId))) found = await count.ExecuteScalarAsync(ct);
                if (found is not int total) return null;
                var size = Math.Clamp(pageSize, 1, 100);
                var current = Math.Clamp(page, 1, Math.Max(1, (int)Math.Ceiling(total/(double)size)));
                var items = new List<Guid>(size);
                using var budget = ReportReadBudget.Begin();
                await using (var command = PersonQueryCommand($"""
                    SELECT DeviationId FROM {index.Deviations} WHERE IncidentId=@incident ORDER BY DeviationId
                    OFFSET @offset ROWS FETCH NEXT @size ROWS ONLY;
                    """, ("@incident", incidentId), ("@offset", (long)(current-1)*size), ("@size", size)))
                await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct))
                    while (await reader.ReadAsync(ct)) items.Add(reader.GetGuid(0));
                return new(runId, incidentId, current, size, total, items);
            }
            finally { await DropIncidentReadIndexAsync(index); }
        }, cancellationToken,
            _db.Database.CurrentTransaction?.GetDbTransaction().IsolationLevel ?? IsolationLevel.Snapshot);
}
