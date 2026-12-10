using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccountDiscoveryServiceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task IdentityGraphSamplingKeepsSqlCommandsVersionsAndFreshVerifications()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture);
        var commands = new IdentityCommandCounter();
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(commands).Options);
        var connector = await db.Connectors.Include(x => x.TechnicalConnection).SingleAsync();
        var account = new Account { PersonId = seed.Person, Username = "nova\\jperez",
            TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId };
        var others = Enumerable.Range(0, 128).Select(i => new Account { PersonId = seed.Person,
            Username = $"grafo-{i:D4}", TechnicalPlatformId = account.TechnicalPlatformId }).ToArray();
        db.Add(account);
        db.AddRange(others);
        await db.SaveChangesAsync();
        var versions = others.ToDictionary(x => x.Id, x => (Version: x.RowVersion.ToArray(), x.IdentityRevision, x.UpdatedAt));
        var service = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), null!, new TestProtector());
        Assert.Equal("1", (await service.ResolveSqlAccountForCaptureAsync(account, connector, seed.Application, default)).ExternalAccountId);
        var before = await db.AccountTechnicalConnections.AsNoTracking().SingleAsync();
        var identityRevision = account.IdentityRevision;
        var tracked = db.ChangeTracker.Entries().Count();

        commands.Enabled = true;
        for (var i = 0; i < 4; i++)
            Assert.True(await service.VerifyCapturedSqlAccountAsync(account, connector, seed.Application, 1, account.Username, default, "1"));
        var unmeasuredCommands = commands.Count;
        using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
        for (var i = 0; i < 4; i++)
            Assert.True(await service.VerifyCapturedSqlAccountAsync(account, connector, seed.Application, 1, account.Username, default, "1"));
        commands.Enabled = false;
        var measuredCommands = commands.Count - unmeasuredCommands;
        var report = session.Finish(Guid.NewGuid(), "Completada");
        _performanceOutput.WriteLine("PERFIL_GRAFO_SQL " + JsonSerializer.Serialize(new { tracked, unmeasuredCommands, measuredCommands, report }));
        Assert.True(unmeasuredCommands > 0);
        Assert.Equal(unmeasuredCommands, measuredCommands);
        Assert.Equal(16, report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion").Invocations);
        foreach (var phase in new[] { "reglas.versionaplicacion", "reglas.auditoria", "reglas.seleccionpoliticas", "ef" })
            Assert.Equal(4, report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion." + phase).Invocations);
        Assert.Equal(4, report.IdentityGraphSamples.Count);
        Assert.All(report.IdentityGraphSamples, x => { Assert.Equal(tracked, x.TrackedEntities); Assert.Equal(1, x.IdentityScopeOrdinal); });
        Assert.Equal(0, report.DroppedIdentityGraphSamples);
        Assert.Null(db.Database.CurrentTransaction);
        Assert.True(db.ChangeTracker.AutoDetectChangesEnabled);

        await using var verify = fixture.CreateContext();
        var relation = await verify.AccountTechnicalConnections.SingleAsync();
        Assert.Equal("1", relation.ExternalAccountId);
        Assert.Equal("Verified", relation.ResolutionStatus);
        Assert.Equal(before.ResolutionEvidenceJson, relation.ResolutionEvidenceJson);
        Assert.NotEqual(before.RowVersion, relation.RowVersion);
        Assert.Equal(identityRevision, (await verify.Accounts.SingleAsync(x => x.Id == account.Id)).IdentityRevision);
        foreach (var other in await verify.Accounts.Where(x => x.Id != account.Id).ToArrayAsync())
        {
            Assert.Equal(versions[other.Id].Version, other.RowVersion);
            Assert.Equal(versions[other.Id].IdentityRevision, other.IdentityRevision);
            Assert.Equal(versions[other.Id].UpdatedAt, other.UpdatedAt);
        }
    }
}
