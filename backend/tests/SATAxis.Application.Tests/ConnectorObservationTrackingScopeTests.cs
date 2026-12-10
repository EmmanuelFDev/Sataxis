using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Services;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed class ConnectorObservationTrackingScopeTests(ITestOutputHelper output)
{
    private static SataxisDbContext Context() => new(new DbContextOptionsBuilder<SataxisDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);

    [Fact]
    public async Task ReleasesOnlyOwnAcceptedEvidenceAndKeepsBusinessAndPreexistingEntities()
    {
        await using var db = Context();
        var previous = new DetectedTechnicalAccess { ConnectorRunId = 1, TechnicalAccessCode = "previo" };
        db.Add(previous);
        using var scope = new ConnectorObservationTrackingScope(db, 1, Guid.NewGuid());
        var access = new DetectedTechnicalAccess { ConnectorRunId = 1, TechnicalAccessCode = "nuevo", RawJson = "{\"prueba\":true}" };
        var account = new DetectedAccount { ConnectorRunId = 1, Username = "cuenta" };
        var identity = new DetectedIdentity { ConnectorRunId = 1, DisplayName = "Persona" };
        var otherRun = new DetectedTechnicalAccess { ConnectorRunId = 2, TechnicalAccessCode = "ajeno" };
        var business = new Account { Username = "gobernada", TechnicalPlatformId = 1 };
        var audit = new AuditLog { Action = "Prueba" };
        db.AddRange(access, account, identity, otherRun, business, audit);
        Assert.Equal(0, scope.ReleasePersisted());
        await db.SaveChangesAsync();

        Assert.Equal(3, scope.ReleasePersisted());
        Assert.All(new object[] { access, account, identity }, x => Assert.Equal(EntityState.Detached, db.Entry(x).State));
        Assert.All(new object[] { previous, otherRun, business, audit }, x => Assert.Equal(EntityState.Unchanged, db.Entry(x).State));
        Assert.Equal(access.RawJson, (await db.DetectedTechnicalAccesses.AsNoTracking().SingleAsync(x => x.Id == access.Id)).RawJson);
        Assert.Equal(3, await db.DetectedTechnicalAccesses.CountAsync());
        Assert.Equal(1, await db.DetectedAccounts.CountAsync());
        Assert.Equal(1, await db.DetectedIdentities.CountAsync());
        Assert.Equal(0, scope.ReleasePersisted());
        Assert.True(db.ChangeTracker.AutoDetectChangesEnabled);
    }

    [Fact]
    public async Task PreservesUndetectedEditsDeletesAndUnsavedRows()
    {
        await using var db = Context();
        using var scope = new ConnectorObservationTrackingScope(db, 1, Guid.NewGuid());
        var edited = new DetectedTechnicalAccess { ConnectorRunId = 1 };
        var deleted = new DetectedTechnicalAccess { ConnectorRunId = 1 };
        db.AddRange(edited, deleted);
        await db.SaveChangesAsync();
        edited.RawJson = "{\"corregido\":true}";
        db.Remove(deleted);
        var pending = new DetectedAccount { ConnectorRunId = 1, Username = "pendiente" };
        db.Add(pending);
        Assert.Equal(0, scope.ReleasePersisted());
        Assert.Equal(EntityState.Modified, db.Entry(edited).State);
        Assert.Equal(EntityState.Deleted, db.Entry(deleted).State);
        Assert.Equal(EntityState.Added, db.Entry(pending).State);
        await db.SaveChangesAsync();
        Assert.Equal(3, scope.ReleasePersisted());
        Assert.Equal(edited.RawJson, (await db.DetectedTechnicalAccesses.AsNoTracking().SingleAsync(x => x.Id == edited.Id)).RawJson);
        Assert.True((await db.DetectedTechnicalAccesses.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == deleted.Id)).IsDeleted);
    }

    [Fact]
    public async Task SaveWithoutAcceptanceAndDisabledDetectionStayTracked()
    {
        await using var db = Context();
        using var scope = new ConnectorObservationTrackingScope(db, 1, Guid.NewGuid());
        var access = new DetectedTechnicalAccess { ConnectorRunId = 1 };
        db.Add(access);
        await db.SaveChangesAsync(false);
        Assert.Equal(0, scope.ReleasePersisted());
        Assert.Equal(EntityState.Added, db.Entry(access).State);
        db.ChangeTracker.AcceptAllChanges();
        Assert.Equal(0, scope.ReleasePersisted());
        access.RawJson = "{\"edicion\":1}";
        await db.SaveChangesAsync();
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        Assert.Equal(0, scope.ReleasePersisted());
        Assert.False(db.ChangeTracker.AutoDetectChangesEnabled);
        db.ChangeTracker.AutoDetectChangesEnabled = true;
        Assert.Equal(1, scope.ReleasePersisted());
    }

    [Fact]
    public async Task FailedAndCancelledSavesKeepPendingEvidenceAndDisposalRemovesCallbacks()
    {
        await using var db = Context();
        var scope = new ConnectorObservationTrackingScope(db, 1, Guid.NewGuid());
        var access = new DetectedTechnicalAccess { ConnectorRunId = 1 };
        db.Add(access);
        var original = new InvalidOperationException("Fallo de prueba antes del guardado");
        void Fail(object? sender, SavingChangesEventArgs args) => throw original;
        db.SavingChanges += Fail;
        Assert.Same(original, await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync()));
        db.SavingChanges -= Fail;
        Assert.Equal(0, scope.ReleasePersisted());
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.SaveChangesAsync(cancelled.Token));
        Assert.Equal(0, scope.ReleasePersisted());
        Assert.Equal(EntityState.Added, db.Entry(access).State);
        scope.Dispose();
        await db.SaveChangesAsync();
        Assert.Equal(0, scope.ReleasePersisted());
        Assert.Equal(EntityState.Unchanged, db.Entry(access).State);
        Assert.Equal(1, await db.DetectedTechnicalAccesses.CountAsync());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BoundsCapturedGraphWithoutChangingIdentitySavesOrEvidence(bool release)
    {
        await using var db = Context();
        var account = new Account { Id = 1, Username = "cuenta", TechnicalPlatformId = 1 };
        var relation = new AccountTechnicalConnection { Id = 1, AccountId = 1, TechnicalConnectionId = 1,
            ConnectorId = 1, ExternalAccountId = "estable", ResolutionStatus = "Verified" };
        db.AddRange(account, relation);
        await db.SaveChangesAsync();
        var revision = account.IdentityRevision;
        var connector = Guid.NewGuid();
        using var session = new CertificationPerformanceSession(Guid.NewGuid(), null);
        using var scope = release ? new ConnectorObservationTrackingScope(db, 1, connector) : null;
        db.AddRange(Enumerable.Range(0, 2000).Select(i => new DetectedTechnicalAccess
        { ConnectorRunId = 1, AccountId = 1, TechnicalAccessCode = "permiso-" + i }));
        await db.SaveChangesAsync();
        Assert.Equal(release ? 2000 : 0, scope?.ReleasePersisted() ?? 0);
        var tracked = db.ChangeTracker.Entries().Count();
        var started = DateTimeOffset.UtcNow;
        for (var i = 0; i < 8; i++)
        {
            using var identityScope = IdentityPersistencePerformanceScope.Begin(db, connector);
            relation.LastReconciledAt = started.AddSeconds(i);
            Assert.Equal(1, await db.SaveChangesAsync());
        }
        var report = session.Finish(Guid.NewGuid(), "Completada");
        output.WriteLine("PERFIL_RETENCION " + JsonSerializer.Serialize(new { release, tracked, report }));
        Assert.Equal(release ? 2 : 2002, tracked);
        Assert.Equal(32, report.Measurements.Single(x => x.Phase == "identidad.persistencia.deteccion").Invocations);
        Assert.All(report.IdentityGraphSamples, x => Assert.Equal(tracked, x.TrackedEntities));
        Assert.Equal(revision, account.IdentityRevision);
        Assert.Equal(2000, await db.DetectedTechnicalAccesses.CountAsync());
        Assert.Equal("estable", (await db.AccountTechnicalConnections.AsNoTracking().SingleAsync()).ExternalAccountId);
    }
}
