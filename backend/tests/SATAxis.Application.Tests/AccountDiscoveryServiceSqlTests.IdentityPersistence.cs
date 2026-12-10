using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Domain.Common;
using SATAxis.Application.Common;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IdentityPersistenceMeasuresTrackedGraphWithoutChangingOtherAccounts()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long accountId;
        await using (var setup = fixture.CreateContext())
        {
            var platformId = await setup.TechnicalPlatforms.Select(x => x.Id).SingleAsync();
            var account = new Account { PersonId = seed.Person, Username = "nova\\jperez", TechnicalPlatformId = platformId };
            setup.Add(account);
            setup.Accounts.AddRange(Enumerable.Range(0, 500).Select(i => new Account
            {
                PersonId = seed.Person, Username = $"perfil-{i:D4}", TechnicalPlatformId = platformId
            }));
            await setup.SaveChangesAsync();
            accountId = account.Id;
        }

        foreach (var size in new[] { 0, 500 })
        {
            var commands = new IdentityCommandCounter();
            await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
                .AddInterceptors(commands).Options);
            var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
            var account = await db.Accounts.SingleAsync(x => x.Id == accountId);
            var others = await db.Accounts.Where(x => x.Id != accountId).OrderBy(x => x.Id).Take(size).ToArrayAsync();
            var versions = others.ToDictionary(x => x.Id, x => (Version: x.RowVersion.ToArray(), x.IdentityRevision));
            var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
            Assert.Equal("1", (await service.ResolveSqlAccountForCaptureAsync(account, connector, seed.Application, default)).ExternalAccountId);
            var relationBefore = await db.AccountTechnicalConnections.AsNoTracking().SingleAsync();
            var identityBefore = (await db.Accounts.AsNoTracking().SingleAsync(x => x.Id == accountId)).IdentityRevision;
            var tracked = db.ChangeTracker.Entries().Count(); // Fuera de la ventana medida.
            using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
            commands.Enabled = true;
            for (var i = 0; i < 8; i++)
                Assert.True(await service.VerifyCapturedSqlAccountAsync(account, connector, seed.Application,
                    1, account.Username, default, "1"));
            commands.Enabled = false;
            var report = session.Finish(Guid.NewGuid(), "Completada");
            _performanceOutput.WriteLine("PERFIL_IDENTIDAD " + JsonSerializer.Serialize(new { AdditionalAccounts = size,
                Tracked = tracked, commands.Count, commands.ElapsedMilliseconds, Report = report }));
            foreach (var phase in new[] { "colisiones", "evidencia", "guardado", "ef", "reglas.versionaplicacion",
                         "reglas.versionmodelo", "reglas.revisionorigen", "reglas.revisionidentidad", "reglas.auditoria", "reglas.seleccionpoliticas" })
            {
                var metric = Assert.Single(report.Measurements.Where(x => x.Phase == "identidad.persistencia." + phase));
                Assert.Equal(8, metric.Invocations);
                Assert.Equal(0, metric.InterruptedInvocations);
                Assert.Equal(connector.PublicId, metric.ConnectorId);
            }
            Assert.InRange(report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion").Invocations, 8, 56);
            Assert.Null(db.Database.CurrentTransaction);
            Assert.True(db.ChangeTracker.AutoDetectChangesEnabled);
            await using var verify = fixture.CreateContext();
            var relation = await verify.AccountTechnicalConnections.SingleAsync();
            Assert.Equal("1", relation.ExternalAccountId);
            Assert.Equal("Verified", relation.ResolutionStatus);
            Assert.Equal(relationBefore.ResolutionEvidenceJson, relation.ResolutionEvidenceJson);
            Assert.NotEqual(relationBefore.RowVersion, relation.RowVersion);
            Assert.Equal(identityBefore, (await verify.Accounts.SingleAsync(x => x.Id == accountId)).IdentityRevision);
            var ids = versions.Keys.ToArray();
            foreach (var other in await verify.Accounts.Where(x => ids.Contains(x.Id)).ToArrayAsync())
            {
                Assert.Equal(versions[other.Id].Version, other.RowVersion);
                Assert.Equal(versions[other.Id].IdentityRevision, other.IdentityRevision);
            }
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PolicySelectionPreservesValidationRollbackAndDeviationTracking()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        long accountId, originalPlatform, otherPlatform;
        byte[] version;
        await using (var setup = fixture.CreateContext())
        {
            var connector = await setup.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
            originalPlatform = connector.TechnicalConnection.TechnicalPlatformId;
            var other = new TechnicalPlatform { Code = "OTRA", Name = "Otra plataforma de prueba" };
            var account = new Account { Username = "nova\\jperez", TechnicalPlatformId = originalPlatform };
            setup.AddRange(other, account);
            await setup.SaveChangesAsync();
            var service = new AccessImpactService(setup, PartialUpdateSqlFixture.Audit(setup), null!, new TestProtector());
            Assert.Equal("1", (await service.ResolveSqlAccountForCaptureAsync(account, connector, seed.Application, default)).ExternalAccountId);
            accountId = account.Id;
            otherPlatform = other.Id;
            version = account.RowVersion.ToArray();
        }
        foreach (var automatic in new[] { true, false })
        {
            await using (var invalidPolicy = fixture.CreateContext())
            {
                invalidPolicy.SystemParameters.Add(new() { Key = PersonFunctionPolicyParameters.AllowMultiple,
                    Value = "valor inválido", ValueType = "Boolean", Group = "Pruebas" });
                invalidPolicy.ChangeTracker.AutoDetectChangesEnabled = automatic;
                var error = await Assert.ThrowsAsync<InvalidOperationException>(() => invalidPolicy.SaveChangesAsync());
                Assert.Contains("valor booleano válido", error.Message);
                Assert.Equal(automatic, invalidPolicy.ChangeTracker.AutoDetectChangesEnabled);
                Assert.Null(invalidPolicy.Database.CurrentTransaction);
            }
            await using (var invalidPlatform = fixture.CreateContext())
            {
                var account = await invalidPlatform.Accounts.SingleAsync(x => x.Id == accountId);
                invalidPlatform.ChangeTracker.AutoDetectChangesEnabled = automatic;
                account.TechnicalPlatformId = otherPlatform;
                if (!automatic) invalidPlatform.Entry(account).Property(x => x.TechnicalPlatformId).IsModified = true;
                await Assert.ThrowsAsync<ResourceVersionConflictException>(() => invalidPlatform.SaveChangesAsync());
                Assert.Equal(automatic, invalidPlatform.ChangeTracker.AutoDetectChangesEnabled);
                Assert.Null(invalidPlatform.Database.CurrentTransaction);
            }
        }
        await using (var save = fixture.CreateContext())
        {
            save.AccessDeviations.Add(new() { DeviationNumber = "PRUEBA-PERSISTENCIA", AccountId = accountId,
                DeviationType = AccessDeviationTypes.OrphanAccount, Description = "Cuenta sin titular de prueba",
                SourceDetectedAt = DateTimeOffset.UtcNow, SourceEvidenceAt = DateTimeOffset.UtcNow });
            await save.SaveChangesAsync();
        }
        await using var verify = fixture.CreateContext();
        Assert.False(await verify.SystemParameters.AnyAsync(x => x.Key == PersonFunctionPolicyParameters.AllowMultiple));
        var saved = await verify.Accounts.SingleAsync(x => x.Id == accountId);
        Assert.Equal(originalPlatform, saved.TechnicalPlatformId);
        Assert.Equal(version, saved.RowVersion);
        var deviation = await verify.AccessDeviations.SingleAsync();
        Assert.Equal((await verify.AccessDeviationCases.SingleAsync()).Id, deviation.AccessDeviationCaseId);
        Assert.Single(await verify.AccessDeviationDetections.ToArrayAsync());
    }

    // Sólo en el laboratorio: cuenta comandos EF completados, sin guardar SQL ni parámetros.
    private sealed class IdentityCommandCounter : DbCommandInterceptor
    {
        internal bool Enabled { get; set; }
        internal int Count { get; private set; }
        internal double ElapsedMilliseconds { get; private set; }
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (Enabled) { Count++; ElapsedMilliseconds += eventData.Duration.TotalMilliseconds; }
            return ValueTask.FromResult(result);
        }
    }
}
