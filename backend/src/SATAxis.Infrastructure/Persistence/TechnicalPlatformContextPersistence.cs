using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Persistence;

/// <summary>Valida contexto actual al registrar vínculos y trabajo; la historia cerrada no se reescribe.</summary>
internal static class TechnicalPlatformContextPersistence
{
    internal static bool HasRelevantChanges(SataxisDbContext db) => db.ChangeTracker.Entries().Any(Relevant);

    private static bool Relevant(EntityEntry entry)
    {
        if (entry.State is not (EntityState.Added or EntityState.Modified)) return false;
        return entry.Entity switch
        {
            AccountTechnicalConnection link => !link.IsDeleted && (entry.State == EntityState.Added
                || Changed(entry, nameof(link.AccountId), nameof(link.ConnectorId), nameof(link.TechnicalConnectionId), nameof(link.IsDeleted))),
            TechnicalConnection => entry.State == EntityState.Modified && Changed(entry, nameof(TechnicalConnection.TechnicalPlatformId)),
            Account => entry.State == EntityState.Modified && Changed(entry, nameof(Account.TechnicalPlatformId)),
            ConnectorRun run => entry.State == EntityState.Added && run.Status == ConnectorRunStatuses.Running,
            AccessRemediationTask task => entry.State == EntityState.Added && !task.IsDeleted && task.ConnectorId.HasValue
                && task.Status is not (AccessRemediationStatuses.Verified or AccessRemediationStatuses.Closed
                    or AccessRemediationStatuses.Cancelled or AccessRemediationStatuses.Rejected),
            _ => false
        };
    }

    private static bool Changed(EntityEntry entry, params string[] names) => names.Any(name =>
        !Equals(entry.Property(name).OriginalValue, entry.Property(name).CurrentValue));

    internal static async Task ValidateChangesAsync(SataxisDbContext db, CancellationToken token)
    {
        var entries = db.ChangeTracker.Entries().Where(Relevant).ToArray();
        if (entries.Length == 0) return;
        var changedConnections = entries.Where(x => x.Entity is TechnicalConnection)
            .Select(x => (TechnicalConnection)x.Entity).ToDictionary(x => x.Id);
        var changedAccounts = entries.Where(x => x.Entity is Account).Select(x => (Account)x.Entity).ToDictionary(x => x.Id);
        var newLinks = entries.Where(x => x.Entity is AccountTechnicalConnection).Select(x => (AccountTechnicalConnection)x.Entity).ToArray();
        var runs = entries.Where(x => x.Entity is ConnectorRun).Select(x => (ConnectorRun)x.Entity).ToArray();
        var tasks = entries.Where(x => x.Entity is AccessRemediationTask).Select(x => (AccessRemediationTask)x.Entity).ToArray();
        var taskConnectorIds = tasks.Select(x => x.ConnectorId!.Value).Distinct().ToArray();
        var taskConnections = await db.Connectors.IgnoreQueryFilters().AsNoTracking()
            .Where(x => taskConnectorIds.Contains(x.Id)).Select(x => new { x.Id, x.TechnicalConnectionId }).ToDictionaryAsync(x => x.Id, token);

        var changedConnectionIds = changedConnections.Keys.ToArray();
        var accountIds = changedAccounts.Keys.Concat(newLinks.Select(x => x.AccountId)).ToHashSet();
        var affectedAccounts = await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && changedConnectionIds.Contains(x.TechnicalConnectionId)
                && !x.Account!.IsDeleted && !x.Connector!.IsDeleted).Select(x => x.AccountId).ToArrayAsync(token);
        accountIds.UnionWith(affectedAccounts);
        var persistedLinks = await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountId) && !x.Account!.IsDeleted && !x.Connector!.IsDeleted)
            .Select(x => new { x.Id, x.AccountId, x.TechnicalConnectionId }).ToArrayAsync(token);
        var trackedLinks = db.ChangeTracker.Entries<AccountTechnicalConnection>()
            .Where(x => x.State != EntityState.Added && (Relevant(x) || x.State == EntityState.Deleted
                || (x.State == EntityState.Modified && x.Entity.IsDeleted))).ToDictionary(x => x.Entity.Id);
        var links = persistedLinks.Where(x => !trackedLinks.ContainsKey(x.Id))
            .Select(x => (x.AccountId, x.TechnicalConnectionId))
            .Concat(newLinks.Select(x => (x.AccountId, x.TechnicalConnectionId))).ToArray();

        var connectionIds = links.Select(x => x.TechnicalConnectionId).Concat(runs.Select(x => x.TechnicalConnectionId))
            .Concat(taskConnections.Values.Select(x => x.TechnicalConnectionId)).Concat(changedConnectionIds)
            .Where(x => x > 0).Distinct().ToArray();
        // HOLDLOCK mantiene las lecturas hasta el commit incluso si el llamador usa READ COMMITTED.
        // El cambio administrativo y el registro concurrente obtienen así un orden único.
        var connectionQuery = db.Database.IsSqlServer()
            ? db.TechnicalConnections.FromSqlRaw("SELECT * FROM [sataxis].[TechnicalConnection] WITH (HOLDLOCK)")
            : db.TechnicalConnections.AsQueryable();
        var platforms = await connectionQuery.IgnoreQueryFilters().AsNoTracking().Where(x => connectionIds.Contains(x.Id))
            .Select(x => new { x.Id, x.TechnicalPlatformId }).ToDictionaryAsync(x => x.Id, x => x.TechnicalPlatformId, token);
        foreach (var connection in changedConnections.Values) platforms[connection.Id] = connection.TechnicalPlatformId;
        var accountQuery = db.Database.IsSqlServer()
            ? db.Accounts.FromSqlRaw("SELECT * FROM [sataxis].[Account] WITH (HOLDLOCK)") : db.Accounts.AsQueryable();
        var accountPlatforms = await accountQuery.IgnoreQueryFilters().AsNoTracking().Where(x => accountIds.Contains(x.Id))
            .Select(x => new { x.Id, x.TechnicalPlatformId }).ToDictionaryAsync(x => x.Id, x => x.TechnicalPlatformId, token);
        foreach (var account in changedAccounts.Values) accountPlatforms[account.Id] = account.TechnicalPlatformId;
        foreach (var account in db.ChangeTracker.Entries<Account>().Where(x => x.State == EntityState.Added))
            accountPlatforms[account.Entity.Id] = account.Entity.TechnicalPlatformId;
        foreach (var connection in db.ChangeTracker.Entries<TechnicalConnection>().Where(x => x.State == EntityState.Added))
            platforms[connection.Entity.Id] = connection.Entity.TechnicalPlatformId;

        foreach (var link in links)
            if (accountPlatforms.TryGetValue(link.AccountId, out var accountPlatform)
                && platforms.TryGetValue(link.TechnicalConnectionId, out var connectionPlatform)
                && accountPlatform != connectionPlatform)
                throw new ResourceVersionConflictException("La Plataforma de la Cuenta o de la Conexión cambió. Todos los Conectores de una Cuenta deben pertenecer a la misma Plataforma. Recargue los datos.");
        foreach (var run in runs)
            if (platforms.TryGetValue(run.TechnicalConnectionId, out var platform) && platform != run.TechnicalPlatformId)
                throw new ResourceVersionConflictException("La Plataforma de la Conexión cambió antes de iniciar la captura. Vuelva a iniciar la operación con el contexto actual.");
        foreach (var task in tasks)
            if (task.TechnicalPlatformId.HasValue && taskConnections.TryGetValue(task.ConnectorId!.Value, out var connection)
                && platforms.TryGetValue(connection.TechnicalConnectionId, out var platform) && platform != task.TechnicalPlatformId)
                throw new ResourceVersionConflictException("La Plataforma del destino cambió antes de registrar la tarea. Vuelva a calcular la operación con el contexto actual.");
    }
}
