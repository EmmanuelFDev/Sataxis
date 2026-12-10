using System.Data;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ConnectorObservationTrackingScopeSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ReleaseDoesNotExecuteSqlOrReinsertEvidenceAndPreservesPersistedRelationships()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var commands = new CommandCounter();
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(commands).Options;
        await using var db = new SataxisDbContext(options);
        var seed = await SeedAsync(db);
        var accountVersion = seed.Account.RowVersion.ToArray();
        var identityRevision = seed.Account.IdentityRevision;
        using var scope = new ConnectorObservationTrackingScope(db, seed.Run.Id, seed.ConnectorId);
        var access = new DetectedTechnicalAccess
        {
            ConnectorRunId = seed.Run.Id, AccountId = seed.Account.Id,
            TechnicalAccessCode = "PERMISO", RawJson = "{\"fuente\":\"prueba\"}"
        };
        var detected = new DetectedAccount
        {
            ConnectorRunId = seed.Run.Id, AccountId = seed.Account.Id, Username = seed.Account.Username,
            ExternalId = "externa-estable", RawJson = "{\"cuenta\":true}"
        };
        var identity = new DetectedIdentity
        {
            ConnectorRunId = seed.Run.Id, DisplayName = "Persona de prueba", ExternalId = "persona-estable",
            RawJson = "{\"persona\":true}"
        };
        db.AddRange(access, detected, identity);
        await db.SaveChangesAsync();
        Assert.Same(seed.Run, access.ConnectorRun);
        Assert.Same(seed.Account, detected.Account);
        var before = commands.Count;
        Assert.Equal(3, scope.ReleasePersisted());
        Assert.Equal(before, commands.Count);
        Assert.All(new object[] { access, detected, identity }, x => Assert.Equal(EntityState.Detached, db.Entry(x).State));
        Assert.Equal(EntityState.Unchanged, db.Entry(seed.Account).State);
        Assert.Equal(EntityState.Unchanged, db.Entry(seed.Run).State);
        Assert.Equal(0, await db.SaveChangesAsync());
        Assert.Equal(before, commands.Count);
        Assert.Empty(db.ChangeTracker.Entries<DetectedTechnicalAccess>());
        Assert.Empty(db.ChangeTracker.Entries<DetectedAccount>());
        Assert.Empty(db.ChangeTracker.Entries<DetectedIdentity>());

        await using var verify = fixture.CreateContext();
        var persisted = await verify.ConnectorRuns.AsNoTracking()
            .Include(x => x.DetectedAccounts).Include(x => x.DetectedIdentities).Include(x => x.DetectedTechnicalAccesses)
            .SingleAsync(x => x.Id == seed.Run.Id);
        Assert.Equal(access.RawJson, Assert.Single(persisted.DetectedTechnicalAccesses!).RawJson);
        Assert.Equal(detected.RawJson, Assert.Single(persisted.DetectedAccounts!).RawJson);
        Assert.Equal(identity.RawJson, Assert.Single(persisted.DetectedIdentities!).RawJson);
        var account = await verify.Accounts.AsNoTracking().SingleAsync(x => x.Id == seed.Account.Id);
        Assert.Equal(accountVersion, account.RowVersion);
        Assert.Equal(identityRevision, account.IdentityRevision);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CallerTransactionKeepsEvidenceTrackedThroughCommitOrRollback()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var seedContext = fixture.CreateContext();
        var seed = await SeedAsync(seedContext);
        foreach (var commit in new[] { false, true })
        {
            await using var db = fixture.CreateContext();
            await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
            {
                using var scope = new ConnectorObservationTrackingScope(db, seed.Run.Id, seed.ConnectorId);
                var access = new DetectedTechnicalAccess
                {
                    ConnectorRunId = seed.Run.Id, AccountId = seed.Account.Id,
                    TechnicalAccessCode = commit ? "CONFIRMADO" : "REVERTIDO"
                };
                await using (var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable))
                {
                    db.Add(access);
                    await db.SaveChangesAsync();
                    Assert.Equal(0, scope.ReleasePersisted());
                    Assert.Equal(EntityState.Unchanged, db.Entry(access).State);
                    if (commit) await transaction.CommitAsync();
                    else await transaction.RollbackAsync();
                }
                // Un commit ajeno tampoco habilita una liberación tardía asumida por el helper.
                Assert.Equal(0, scope.ReleasePersisted());
                Assert.Equal(EntityState.Unchanged, db.Entry(access).State);
                await using var verify = fixture.CreateContext();
                Assert.Equal(commit, await verify.DetectedTechnicalAccesses.AnyAsync(x => x.Id == access.Id));
            });
        }
    }

    private static async Task<(ConnectorRun Run, Account Account, Guid ConnectorId)> SeedAsync(SataxisDbContext db)
    {
        var platform = new TechnicalPlatform { Code = "RETENCION", Name = "Plataforma de prueba" };
        db.Add(platform);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection
        {
            Code = "RETENCION", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id, Type = "SqlServer"
        };
        var account = new Account { TechnicalPlatformId = platform.Id, Username = "cuenta-prueba" };
        db.AddRange(connection, account);
        await db.SaveChangesAsync();
        var connector = new Connector
        {
            Code = "RETENCION", Name = "Conector de prueba", TechnicalConnectionId = connection.Id
        };
        db.Add(connector);
        await db.SaveChangesAsync();
        var run = new ConnectorRun
        {
            RunNumber = "RETENCION-" + Guid.NewGuid().ToString("N"), ConnectorId = connector.Id,
            TechnicalConnectionId = connection.Id, TechnicalPlatformId = platform.Id,
            TechnicalConnectionType = connection.Type
        };
        db.Add(run);
        await db.SaveChangesAsync();
        return (run, account, connector.PublicId);
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        internal int Count { get; private set; }
        public override InterceptionResult<DbCommand> CommandCreating(CommandCorrelatedEventData eventData,
            InterceptionResult<DbCommand> result)
        {
            Count++;
            return result;
        }
    }
}
