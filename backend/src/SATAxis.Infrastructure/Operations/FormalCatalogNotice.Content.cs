using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static partial class FormalCatalogNotice
{
    internal sealed record DestinationReference(Guid ApplicationId, string Application, Guid ConnectorId, string Connector);
    internal sealed record AccountReference(Guid Id, string Name, DestinationReference[] Destinations);

    internal static async Task<AccountReference[]> CaptureAccountsAsync(SataxisDbContext db,
        IEnumerable<(Account Account, long[] RecipientIds)> accounts, CancellationToken ct)
    {
        var rows = accounts.ToArray();
        var ids = rows.SelectMany(x => x.RecipientIds).Distinct().ToArray();
        var destinations = await (from link in db.BusinessApplicationConnectors.IgnoreQueryFilters().AsNoTracking()
                                  join application in db.BusinessApplications.IgnoreQueryFilters().AsNoTracking() on link.BusinessApplicationId equals application.Id
                                  join connector in db.Connectors.IgnoreQueryFilters().AsNoTracking() on link.ConnectorId equals connector.Id
                                  where ids.Contains(link.Id)
                                  select new { link.Id, ApplicationId = application.PublicId, Application = application.Name,
                                      ConnectorId = connector.PublicId, Connector = connector.Name }).ToArrayAsync(ct);
        return rows.Select(row => new AccountReference(row.Account.PublicId, row.Account.Username,
            destinations.Where(x => row.RecipientIds.Contains(x.Id)).Select(x => new DestinationReference(
                x.ApplicationId, x.Application, x.ConnectorId, x.Connector)).ToArray())).ToArray();
    }

    private static string AccountSummary(AccountReference[]? accounts) => accounts is not { Length: > 0 } ? ""
        : " Cuentas del alcance: " + string.Join("; ", accounts.Select(account => account.Name
            + (account.Destinations.Length == 0 ? "" : " (" + string.Join(", ", account.Destinations
                .Select(destination => destination.Application + " / " + destination.Connector).Distinct()) + ")"))) + ".";

    internal static async Task<AccountReference[]> AccountsAsync(SataxisDbContext db, NotificationOccurrence notice, CancellationToken ct)
    {
        if (notice.SourceType != CatalogModelNotice.SourceType || notice.ExecutionId is not { } id) return [];
        var taskId = await ExecutionQueueDependencyQuery.ReadCommitted(db).IgnoreQueryFilters().AsNoTracking()
            .Where(x => x.PublicId == id).Select(x => (long?)x.Id).SingleOrDefaultAsync(ct);
        var context = taskId.HasValue ? await ReadAsync(db, taskId.Value, ct) : null;
        return context is not null && context.ResourceId == notice.ResourceId ? context.Accounts ?? [] : [];
    }
}
