using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Domain.Entities;
using System.Text.Json;

namespace SATAxis.Application.Tests;

public sealed class IdentityPersistencePerformanceScopeTests
{
    [Fact]
    public async Task ScopeKeepsContextConnectorAndAsyncBoundaryAndDetachesAfterFailure()
    {
        using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        using var other = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        Assert.Null(IdentityPersistencePerformanceScope.Begin(db, Guid.NewGuid()));
        using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        using (IdentityPersistencePerformanceScope.Begin(db, first))
        {
            Assert.Null(IdentityPersistencePerformanceScope.Measure(other, "ajena"));
            db.ChangeTracker.DetectChanges();
            var original = new OperationCanceledException("Cancelación de prueba");
            var actual = await Assert.ThrowsAsync<OperationCanceledException>(async () =>
            {
                using var nested = IdentityPersistencePerformanceScope.Begin(other, second);
                await Task.Yield();
                Assert.Null(IdentityPersistencePerformanceScope.Measure(db, "exterior"));
                using var step = IdentityPersistencePerformanceScope.Measure(other, "cancelada");
                other.ChangeTracker.DetectChanges();
                throw original;
            });
            Assert.Same(original, actual);
            using var restored = IdentityPersistencePerformanceScope.Measure(db, "restaurada");
            restored!.Complete();
        }
        db.ChangeTracker.DetectChanges();
        other.ChangeTracker.DetectChanges();
        Assert.Null(IdentityPersistencePerformanceScope.Measure(db, "fuera"));
        var report = session.Finish(Guid.NewGuid(), "Completada");
        Assert.Equal(8, report.Measurements.Count);
        Assert.Equal(2, report.IdentityGraphSamples.Count);
        Assert.Equal(first, report.Measurements.Single(x => x.Phase.EndsWith("restaurada")).ConnectorId);
        Assert.Equal(1, report.Measurements.Single(x => x.Phase == "identidad.persistencia.cancelada").InterruptedInvocations);
        Assert.Equal(1, report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion.cancelada").Invocations);
        Assert.All(report.Measurements.Where(x => x.Phase.EndsWith("deteccion")), x => Assert.Equal(1, x.Invocations));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GraphReadDoesNotDetectMutateOrExposeValuesAndRestoresAutomaticDetection(bool automatic)
    {
        using var db = Context();
        var account = new Account { Id = 100, Username = "valor-reservado-inicial", TechnicalPlatformId = 1 };
        db.Attach(account);
        db.Attach(new AccountTechnicalConnection { Id = 200, AccountId = 100, TechnicalConnectionId = 1,
            ConnectorId = 1, ExternalAccountId = "valor-reservado-externo" });
        account.Username = "valor-reservado-modificado";
        var detections = 0;
        db.ChangeTracker.DetectingAllChanges += (_, _) => detections++;
        db.ChangeTracker.AutoDetectChangesEnabled = automatic;

        var graph = IdentityTrackedGraphReader.Read(db, Guid.NewGuid(), 1, 1, "prueba");

        Assert.Equal(0, detections);
        Assert.Equal(automatic, db.ChangeTracker.AutoDetectChangesEnabled);
        Assert.Equal(2, graph.TrackedEntities);
        Assert.Equal(0, graph.OmittedEntityTypes);
        Assert.All(graph.EntityTypes, type => Assert.Equal(type.Entities, type.Unchanged));
        Assert.Contains(graph.EntityTypes, x => x.EntityType == nameof(AccountTechnicalConnection) && x.ForeignKeysPerEntity >= 3);
        Assert.DoesNotContain("valor-reservado", JsonSerializer.Serialize(graph));
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        Assert.Equal(EntityState.Unchanged, db.Entry(account).State);
        Assert.Equal("valor-reservado-inicial", db.Entry(account).Property(x => x.Username).OriginalValue);
        Assert.Equal("valor-reservado-modificado", account.Username);
        db.ChangeTracker.DetectChanges();
        Assert.Equal(1, detections);
        Assert.Equal(EntityState.Modified, db.Entry(account).State);
    }

    [Fact]
    public void SamplesGraphGrowthAtBoundedIntervalsAndTimesEveryDetection()
    {
        using var db = Context();
        using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
        var connector = Guid.NewGuid();
        for (var i = 1; i <= 129; i++)
        {
            if (i == 1 || i % 64 == 0)
                db.Attach(new Account { Id = i, Username = "cuenta-" + i, TechnicalPlatformId = 1 });
            using var scope = IdentityPersistencePerformanceScope.Begin(db, connector);
            using var phase = IdentityPersistencePerformanceScope.Measure(db, "prueba");
            db.ChangeTracker.DetectChanges();
            phase!.Complete();
        }
        var report = session.Finish(Guid.NewGuid(), "Completada");
        Assert.Equal(new long[] { 1, 64, 128 }, report.IdentityGraphSamples.Select(x => x.IdentityScopeOrdinal));
        Assert.Equal(new[] { 1, 2, 3 }, report.IdentityGraphSamples.Select(x => x.TrackedEntities));
        Assert.All(report.IdentityGraphSamples, x => { Assert.Equal(1, x.DetectionOrdinal); Assert.Equal("prueba", x.Phase); });
        var total = report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion");
        var detail = report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion.prueba");
        Assert.Equal(129, total.Invocations);
        Assert.Equal(total.ElapsedMilliseconds, detail.ElapsedMilliseconds);
        Assert.Equal(0, report.DroppedIdentityGraphSamples);
    }

    [Fact]
    public void GraphLimitDoesNotStopDetectionsOrChangeCancellationAndPhaseRestoration()
    {
        using var db = Context();
        using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
        using (IdentityPersistencePerformanceScope.Begin(db, Guid.NewGuid()))
        {
            using var outer = IdentityPersistencePerformanceScope.Measure(db, "exterior");
            for (var i = 0; i < 257; i++) db.ChangeTracker.DetectChanges();
            var original = new OperationCanceledException("Cancelación de prueba");
            void Fail(object? sender, Microsoft.EntityFrameworkCore.ChangeTracking.DetectChangesEventArgs args) => throw original;
            db.ChangeTracker.DetectingAllChanges += Fail;
            using (IdentityPersistencePerformanceScope.Measure(db, "cancelada"))
                Assert.Same(original, Assert.Throws<OperationCanceledException>(() => db.ChangeTracker.DetectChanges()));
            db.ChangeTracker.DetectingAllChanges -= Fail;
            db.ChangeTracker.DetectChanges();
            outer!.Complete();
        }
        db.ChangeTracker.DetectChanges();
        var report = session.Finish(Guid.NewGuid(), "Completada");
        Assert.Equal(256, report.IdentityGraphSamples.Count);
        Assert.Equal(3, report.DroppedIdentityGraphSamples);
        Assert.Equal(259, report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion").Invocations);
        Assert.Equal(258, report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion.exterior").Invocations);
        Assert.Equal(1, report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion.cancelada").InterruptedInvocations);
        Assert.True(db.ChangeTracker.AutoDetectChangesEnabled);
    }

    private static SataxisDbContext Context() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task NestedScopesOnTheSameContextDoNotDuplicateDetectionsAndRestoreTheirPhase()
    {
        using var db = Context();
        using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        using (IdentityPersistencePerformanceScope.Begin(db, first))
        using (var outer = IdentityPersistencePerformanceScope.Measure(db, "exterior"))
        {
            db.ChangeTracker.DetectChanges();
            using (IdentityPersistencePerformanceScope.Begin(db, second))
            using (var inner = IdentityPersistencePerformanceScope.Measure(db, "interior"))
            {
                await Task.Yield();
                db.ChangeTracker.DetectChanges();
                inner!.Complete();
            }
            db.ChangeTracker.DetectChanges();
            outer!.Complete();
        }
        var report = session.Finish(Guid.NewGuid(), "Completada");
        Assert.Equal(3, report.IdentityGraphSamples.Count);
        Assert.Equal(2, report.Measurements.Single(x => x.ConnectorId == first && x.Phase == "identidad.persistencia.deteccion.exterior").Invocations);
        Assert.Equal(1, report.Measurements.Single(x => x.ConnectorId == second && x.Phase == "identidad.persistencia.deteccion.interior").Invocations);
        Assert.All(report.Measurements, x => Assert.Equal(0, x.InterruptedInvocations));
    }
}
