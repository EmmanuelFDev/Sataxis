using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

public static class RecipientRetentionPolicyResolver
{
    public static async Task<RecipientRetentionDefaults> ReadDefaultsAsync(SataxisDbContext db, CancellationToken ct)
    {
        var row = await db.SystemParameters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Key == AccountRecipientRetentionPolicy.ParameterKey)
            .OrderByDescending(x => x.Id).Select(x => new { x.Value, x.RowVersion }).FirstOrDefaultAsync(ct);
        var mode = row?.Value ?? AccountRecipientRetentionPolicy.Retire;
        return new(mode, mode + ":" + (row is null ? "initial" : Convert.ToBase64String(row.RowVersion)));
    }

    public static async Task<RecipientRetentionPolicyState> ReadAsync(SataxisDbContext db, long connectorId, CancellationToken ct)
    {
        var json = await db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Id == connectorId)
            .Select(x => x.OperationalConfigurationJson).SingleOrDefaultAsync(ct);
        return AccountRecipientRetentionPolicy.Resolve(json is null ? "" : AccountRecipientRetentionPolicy.ReadConnectorMode(json),
            await ReadDefaultsAsync(db, ct));
    }
}
