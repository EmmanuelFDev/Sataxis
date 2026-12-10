using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Application.Tests;

public sealed class SaveChangesDetectionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SharedDetectionKeepsLoadedParentVersionsSourceRevisionsAndIdentityAudit()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var platform = new TechnicalPlatform { Code = "PRUEBA", Name = "Plataforma de prueba" };
        var first = new BusinessApplication { Code = "PRIMERA", Name = "Primera" };
        var second = new BusinessApplication { Code = "SEGUNDA", Name = "Segunda" };
        var process = new BusinessProcess { Code = "PROCESO", Name = "Proceso" };
        db.AddRange(platform, first, second, process);
        await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "PRUEBA", Name = "Conexión de prueba",
            Type = "SqlServer", TechnicalPlatformId = platform.Id };
        var account = new Account { Username = "cuenta", TechnicalPlatformId = platform.Id };
        db.AddRange(connection, account);
        await db.SaveChangesAsync();
        var connector = new Connector { Code = "PRUEBA", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
        var parameter = new TechnicalConnectionParameter { TechnicalConnectionId = connection.Id, Key = "sqlDatabase", Value = "Primera" };
        var applicationLink = new BusinessApplicationBusinessProcess { BusinessApplicationId = first.Id, BusinessProcessId = process.Id };
        db.AddRange(connector, parameter, applicationLink);
        await db.SaveChangesAsync();
        var identity = new AccountTechnicalConnection { AccountId = account.Id, TechnicalConnectionId = connection.Id,
            ConnectorId = connector.Id, ExternalAccountId = "1", ExternalAccountIdType = "SqlTableKey",
            ObservedAccountName = "cuenta", ResolutionStatus = "Verified" };
        db.Add(identity);
        await db.SaveChangesAsync();
        var connectionRevision = connection.AccountSourceRevision;
        var connectorRevision = connector.AccountSourceRevision;
        var identityRevision = account.IdentityRevision;
        var firstVersion = first.RowVersion.ToArray();
        var secondVersion = second.RowVersion.ToArray();
        var connectionVersion = connection.RowVersion.ToArray();
        var accountVersion = account.RowVersion.ToArray();
        db.ChangeTracker.Clear();

        foreach (var automatic in new[] { true, false })
        {
            // La consulta del padre ocurre dentro de la preparación de versiones.
            // Cancelarla no debe dejar la detección deshabilitada ni guardar el vínculo.
            await using var cancelled = fixture.CreateContext();
            var pendingLink = await cancelled.BusinessApplicationBusinessProcesses.SingleAsync();
            pendingLink.BusinessApplicationId = second.Id;
            cancelled.ChangeTracker.DetectChanges();
            cancelled.ChangeTracker.AutoDetectChangesEnabled = automatic;
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.SaveChangesAsync(cancellation.Token));
            Assert.Equal(automatic, cancelled.ChangeTracker.AutoDetectChangesEnabled);
            Assert.Null(cancelled.Database.CurrentTransaction);
            Assert.Equal(first.Id, (await db.BusinessApplicationBusinessProcesses.AsNoTracking().SingleAsync()).BusinessApplicationId);
        }

        // Sólo están seguidos los tres vínculos. Las reglas deben cargar y versionar
        // ambos padres de Aplicación, la Conexión, el Conector y la Cuenta.
        (await db.BusinessApplicationBusinessProcesses.SingleAsync()).BusinessApplicationId = second.Id;
        (await db.TechnicalConnectionParameters.SingleAsync()).Value = "Segunda";
        (await db.AccountTechnicalConnections.SingleAsync()).ExternalAccountId = "2";
        var before = DateTimeOffset.UtcNow;
        using var performance = new SATAxis.Infrastructure.Diagnostics.CertificationPerformanceSession(Guid.NewGuid(), null);
        using var identityPerformance = SATAxis.Infrastructure.Diagnostics.IdentityPersistencePerformanceScope.Begin(db, connector.PublicId);
        await db.SaveChangesAsync(false);
        Assert.True(db.ChangeTracker.AutoDetectChangesEnabled);
        Assert.Equal(EntityState.Modified, db.Entry(await db.Accounts.SingleAsync()).State);
        db.ChangeTracker.AcceptAllChanges();
        db.ChangeTracker.Clear();
        var savedFirst = await db.BusinessApplications.SingleAsync(x => x.Id == first.Id);
        var savedSecond = await db.BusinessApplications.SingleAsync(x => x.Id == second.Id);
        var savedConnection = await db.TechnicalConnections.SingleAsync();
        var savedConnector = await db.Connectors.SingleAsync();
        var savedAccount = await db.Accounts.SingleAsync();
        Assert.NotEqual(firstVersion, savedFirst.RowVersion);
        Assert.NotEqual(secondVersion, savedSecond.RowVersion);
        Assert.NotEqual(connectionVersion, savedConnection.RowVersion);
        Assert.NotEqual(accountVersion, savedAccount.RowVersion);
        Assert.NotEqual(connectionRevision, savedConnection.AccountSourceRevision);
        Assert.NotEqual(connectorRevision, savedConnector.AccountSourceRevision);
        Assert.NotEqual(identityRevision, savedAccount.IdentityRevision);
        Assert.True(savedAccount.UpdatedAt >= before);
        Assert.True(savedFirst.UpdatedAt >= before);
        Assert.True(savedSecond.UpdatedAt >= before);
        Assert.True(savedConnection.UpdatedAt >= before);
        Assert.True(savedConnector.UpdatedAt >= before);

        // El refresco del padre no puede descartar una edición propia de negocio.
        var currentIdentity = await db.AccountTechnicalConnections.SingleAsync();
        currentIdentity.ExternalAccountId = "3";
        savedAccount.Username = "cuenta-editada";
        db.SaveChanges();
        db.ChangeTracker.Clear();
        Assert.Equal("cuenta-editada", (await db.Accounts.SingleAsync()).Username);
        Assert.Equal("3", (await db.AccountTechnicalConnections.SingleAsync()).ExternalAccountId);

        // La baja lógica y sus campos derivados todavía pasan por auditoría y EF.
        var retired = await db.Accounts.SingleAsync();
        var beforeDelete = DateTimeOffset.UtcNow;
        retired.IsDeleted = true;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var deleted = await db.Accounts.IgnoreQueryFilters().SingleAsync();
        Assert.True(deleted.IsDeleted);
        Assert.False(deleted.IsMainAccount);
        Assert.True(deleted.DeletedAt >= beforeDelete);
        var report = performance.Finish(Guid.NewGuid(), "Completada");
        Assert.Contains(report.IdentityGraphSamples, x => x.TrackedEntities == 3);
        Assert.Contains(report.IdentityGraphSamples, x => x.TrackedEntities > 3);
        Assert.All(report.Measurements, x => Assert.Equal(0, x.InterruptedInvocations));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IdentityOnlyConcurrencyRetryKeepsTheOtherWritersBusinessEdit()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using (var seed = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "PRUEBA", Name = "Plataforma de prueba" };
            seed.Add(platform);
            await seed.SaveChangesAsync();
            seed.Add(new Account { Username = "cuenta", TechnicalPlatformId = platform.Id });
            await seed.SaveChangesAsync();
        }
        var interceptor = new ConcurrentIdentityWriter(fixture);
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(interceptor).Options);
        var account = await db.Accounts.SingleAsync();
        var originalRevision = account.IdentityRevision;
        account.IdentityRevision = Guid.NewGuid();

        await db.SaveChangesAsync();

        Assert.Equal(2, interceptor.Attempts);
        Assert.True(db.ChangeTracker.AutoDetectChangesEnabled);
        Assert.Null(db.Database.CurrentTransaction);
        await using var verify = fixture.CreateContext();
        var saved = await verify.Accounts.SingleAsync();
        Assert.Equal("Nota concurrente", saved.Notes);
        Assert.Equal("cuenta", saved.Username);
        Assert.NotEqual(originalRevision, saved.IdentityRevision);
        Assert.NotNull(saved.UpdatedAt);
    }

    // Sólo fuerza la carrera de RowVersion; las dos escrituras usan SQL real.
    private sealed class ConcurrentIdentityWriter(PartialUpdateSqlFixture fixture) : SaveChangesInterceptor
    {
        internal int Attempts { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Assert.True(eventData.Context!.ChangeTracker.AutoDetectChangesEnabled);
            if (++Attempts == 1)
            {
                await using var other = fixture.CreateContext();
                (await other.Accounts.SingleAsync(cancellationToken)).Notes = "Nota concurrente";
                await other.SaveChangesAsync(cancellationToken);
            }
            return result;
        }
    }
}
