using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class SaveChangesDetectionTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(2000)]
    public async Task IdentityMetadataKeepsOtherAccountsUntouchedWithABoundedNumberOfScans(int additionalAccounts)
    {
        // Laboratorio del seguimiento de EF. No representa latencia ni bloqueos de SQL.
        var options = new DbContextOptionsBuilder<SataxisDbContext>()
            .UseInMemoryDatabase("deteccion-identidad-" + Guid.NewGuid().ToString("N")).Options;
        await using var db = new SataxisDbContext(options);
        try
        {
            var platform = new TechnicalPlatform { Code = "PRUEBA", Name = "Plataforma de prueba" };
            db.Add(platform);
            await db.SaveChangesAsync();
            Assert.True(platform.Id > 0);
            var connection = new TechnicalConnection { Code = "PRUEBA", Name = "Conexión de prueba", TechnicalPlatformId = platform.Id };
            var account = new Account { Username = "cuenta", TechnicalPlatformId = platform.Id };
            db.AddRange(connection, account);
            db.Accounts.AddRange(Enumerable.Range(0, additionalAccounts).Select(i => new Account
            {
                Username = $"cuenta-ajena-{i:D4}", TechnicalPlatformId = platform.Id
            }));
            await db.SaveChangesAsync();
            Assert.True(connection.Id > 0);
            Assert.True(account.Id > 0);
            var connector = new Connector { Code = "PRUEBA", Name = "Conector de prueba", TechnicalConnectionId = connection.Id };
            db.Add(connector);
            await db.SaveChangesAsync();
            Assert.True(connector.Id > 0);
            var relation = new AccountTechnicalConnection
            {
                AccountId = account.Id, TechnicalConnectionId = connection.Id, ConnectorId = connector.Id, ExternalAccountId = "1",
                ExternalAccountIdType = "SqlTableKey", ObservedAccountName = "cuenta", ResolutionStatus = "Verified"
            };
            db.Add(relation);
            await db.SaveChangesAsync();
            var start = DateTimeOffset.UtcNow;
            for (var warmup = 0; warmup < 2; warmup++)
            {
                relation.LastReconciledAt = start.AddSeconds(warmup);
                await db.SaveChangesAsync();
            }
            var accountRevision = account.IdentityRevision;
            var accountUpdatedAt = account.UpdatedAt;
            var others = await db.Accounts.AsNoTracking().Where(x => x.Id != account.Id)
                .Select(x => new { x.Id, x.IdentityRevision, x.UpdatedAt }).ToDictionaryAsync(x => x.Id);
            var tracked = db.ChangeTracker.Entries().Count();
            using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
            for (var i = 0; i < 8; i++)
            {
                using var identity = IdentityPersistencePerformanceScope.Begin(db, connector.PublicId);
                relation.LastReconciledAt = start.AddSeconds(i + 2);
                Assert.Equal(1, await db.SaveChangesAsync());
            }
            var report = session.Finish(Guid.NewGuid(), "Completada");
            output.WriteLine("PERFIL_DETECCION " + JsonSerializer.Serialize(new { additionalAccounts, tracked, report }));
            Assert.Equal(32, report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion").Invocations);
            foreach (var phase in new[] { "reglas.versionaplicacion", "reglas.auditoria", "reglas.seleccionpoliticas", "ef" })
                Assert.Equal(8, report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion." + phase).Invocations);
            Assert.Equal(4, report.IdentityGraphSamples.Count);
            Assert.All(report.IdentityGraphSamples, x => Assert.Equal(tracked, x.TrackedEntities));
            Assert.Equal(8, report.Measurements.Single(x => x.Phase == "identidad.persistencia.guardado").Invocations);
            Assert.True(db.ChangeTracker.AutoDetectChangesEnabled);
            db.ChangeTracker.Clear();
            var savedRelation = await db.AccountTechnicalConnections.SingleAsync();
            Assert.Equal(start.AddSeconds(9), savedRelation.LastReconciledAt);
            Assert.Equal("Verified", savedRelation.ResolutionStatus);
            Assert.Equal("{}", savedRelation.ResolutionEvidenceJson);
            Assert.NotNull(savedRelation.UpdatedAt);
            var savedAccount = await db.Accounts.SingleAsync(x => x.Id == account.Id);
            Assert.Equal(accountRevision, savedAccount.IdentityRevision);
            Assert.Equal(accountUpdatedAt, savedAccount.UpdatedAt);
            foreach (var other in await db.Accounts.AsNoTracking().Where(x => x.Id != account.Id).ToArrayAsync())
            {
                Assert.Equal(others[other.Id].IdentityRevision, other.IdentityRevision);
                Assert.Equal(others[other.Id].UpdatedAt, other.UpdatedAt);
            }
        }
        finally { await db.Database.EnsureDeletedAsync(); }
    }
}
