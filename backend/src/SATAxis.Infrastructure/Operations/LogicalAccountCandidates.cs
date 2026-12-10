using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class LogicalAccountCandidates
{
    internal static Task<Account[]> ReadAsync(SataxisDbContext db, long personId, long connectorId, long connectionId, CancellationToken ct)
        => (from identity in db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            join account in db.Accounts.AsNoTracking().IgnoreQueryFilters() on identity.AccountId equals account.Id
            where !identity.IsDeleted && !account.IsDeleted && account.PersonId == personId && account.AccountType == "Named"
                && identity.ConnectorId == connectorId && identity.TechnicalConnectionId == connectionId
                && identity.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Conflict
                && (account.Status == "Active" || account.Status == "Activo" || account.Status == "Approved" || account.Status == "Aprobado" || account.Status == "")
            orderby account.Username, account.Domain, account.Id
            select account).ToArrayAsync(ct);

    internal static bool CanLinkAutomatically(Account account, long personId)
        => account.PersonId == personId && !account.IsDeleted && !account.IsPrivileged
            && account.AccountType == "Named"
            && ApplicationConnectorAccountRecipientAccessService.IsActiveEntityStatus(account.Status);

    internal static async Task<bool> AutomaticLinkEnabledAsync(SataxisDbContext db, CancellationToken ct)
    {
        var mode = await db.SystemParameters.AsNoTracking().Where(row => row.Key == LogicalAccountRecipientPolicy.ExistingLinkKey)
            .Select(row => row.Value).SingleOrDefaultAsync(ct);
        return (mode ?? LogicalAccountRecipientPolicy.DefaultExistingLink) == LogicalAccountRecipientPolicy.AutomaticLink;
    }
}
