using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class DirectModelChangeSchemaSqlTests
{
    private const string Previous = "20261205051925_SchemaChange002";

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeCampaignUpgradePreservesExistingDraft()
    {
        await using var fixture = new PartialUpdateSqlFixture { InitialMigration = "20261205175036_SchemaChange004" };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($$"""
            INSERT INTO [sataxis].[CertificationCampaign]
                (PublicId, Code, Name, Description, Type, ScopeJson, Status, Schedule, RecurrenceFrequency,
                RecurrenceWeekDay, RecurrenceDayMode, RecurrenceWeekOrdinal, RecurrenceRevision,
                RecurrenceGeneratedOccurrences, RecurrenceStatus, LastExecutionStatus, LastExecutionSummaryJson, EvaluationVersion)
            VALUES ({{id}}, 'CRT-ANTES', N'Campaña anterior', N'Conservar', 'OrganizationalToTechnical',
                N'{}', 'Draft', 'Draft', '', '', '', '', 0, 0, '', '', N'{}', '1')
            """);
        var lifecycle = new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
            NullLogger<DatabaseLifecycleService>.Instance);
        await lifecycle.EnsureSchemaAsync(default);
        var original = await db.CertificationCampaigns.AsNoTracking().SingleAsync(x => x.PublicId == id);
        Assert.False(original.CreationPending);
        Assert.Equal("Conservar", original.Description);
        Assert.Equal(CertificationCampaignStatuses.Draft, original.Status);
        await lifecycle.EnsureSchemaAsync(default);
        Assert.Equal(original.RowVersion, (await db.CertificationCampaigns.AsNoTracking().SingleAsync(x => x.PublicId == id)).RowVersion);
        Assert.Equal(SchemaLifecycleBaselineTests.ExpectedMigrationIds[^1], (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeMatrixUpgradeKeepsExistingDraftVisibleAndRepeatable()
    {
        await using var fixture = new PartialUpdateSqlFixture { InitialMigration = "20261205154853_SchemaChange003" };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var group = new MatrixGroup { Code = "ANTERIOR", Name = "Grupo anterior" };
        db.Add(group);
        await db.SaveChangesAsync();
        var id = Guid.NewGuid();
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO [sataxis].[SecurityMatrix]
                (PublicId, MatrixGroupId, Code, Name, Description, MatrixType, Status, IsBaseline, Notes, CreatedAt, IsDeleted)
            VALUES ({id}, {group.Id}, N'EXISTENTE', N'Matriz anterior', N'Datos históricos', N'ByUser', N'Draft', 0,
                N'Conservar', SYSDATETIMEOFFSET(), 0)
            """);
        var lifecycle = new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
            NullLogger<DatabaseLifecycleService>.Instance);
        await lifecycle.EnsureSchemaAsync(default);
        var original = await db.SecurityMatrices.AsNoTracking().SingleAsync(x => x.PublicId == id);
        Assert.False(original.CreationPending);
        Assert.Equal(group.Id, original.MatrixGroupId);
        Assert.Equal("Conservar", original.Notes);
        Assert.Equal("Matriz anterior", original.Name);
        Assert.Equal(SecurityMatrixStatuses.Draft, original.Status);
        await lifecycle.EnsureSchemaAsync(default);
        Assert.Equal(original.RowVersion, (await db.SecurityMatrices.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Equal(SchemaLifecycleBaselineTests.ExpectedMigrationIds[^1], (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeUpgradeStopsOnOpenWorkAndKeepsHistoryAfterRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture { InitialMigration = Previous };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var old = Job(ExecutionQueueStatuses.Completed);
        var open = Job(ExecutionQueueStatuses.Paused);
        var run = Job(ExecutionQueueStatuses.Queued);
        run.EntityType = nameof(ScheduledJob);
        run.OperationType = "RunManually";
        var recovered = Job(ExecutionQueueStatuses.Failed);
        recovered.PublicId = Guid.NewGuid();
        recovered.WaitingReasonCode = OperationalRecoveryMetadata.WaitingReasonCode;
        recovered.ResultJson = OperationalRecoveryMetadata.Record("{}", new(1, recovered.PublicId, Guid.NewGuid(),
            DateTimeOffset.UtcNow, "Incidente separado del cambio", "Failed", true));
        db.AddRange(old, open, run, recovered, new ExecutionQueueItem { JobType = ExecutionQueueTypes.Notification });
        await db.SaveChangesAsync();
        var prior = new AccessChangeEntitySnapshot
        {
            ExecutionQueueItemId = old.Id, EntityType = old.EntityType, EntityId = 1,
            Status = AccessChangeSnapshotStatuses.Applied, AppliedAt = DateTimeOffset.UtcNow,
            BeforeJson = """{"name":"Anterior"}""", AfterJson = """{"name":"Actual"}"""
        };
        db.AccessChangeEntitySnapshots.Add(prior);
        await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.MigrateAsync());
        Assert.Equal(51003, error.Number);
        Assert.Contains(open.PublicId.ToString(), error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Previous, (await db.Database.GetAppliedMigrationsAsync()).Last());
        Assert.Equal(0, await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS [Value] FROM sys.tables WHERE name = N'ModelChangeRequest'").SingleAsync());
        Assert.Equal(ExecutionQueueStatuses.Paused, (await db.ExecutionQueueItems.AsNoTracking()
            .SingleAsync(job => job.Id == open.Id)).Status);

        // El fixture simula la resolución por la versión anterior antes de repetir el corte.
        open.Status = ExecutionQueueStatuses.Cancelled;
        await db.SaveChangesAsync();
        var lifecycle = new DatabaseLifecycleService(db, null!, new ConfigurationBuilder().Build(),
            NullLogger<DatabaseLifecycleService>.Instance);
        await lifecycle.EnsureSchemaAsync(CancellationToken.None);
        await lifecycle.EnsureSchemaAsync(CancellationToken.None);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
        Assert.False(db.Database.HasPendingModelChanges());
        Assert.Equal(prior.RowVersion, (await db.AccessChangeEntitySnapshots.AsNoTracking().SingleAsync()).RowVersion);
        Assert.Equal(5, await db.ExecutionQueueItems.CountAsync());
        Assert.Equal(recovered.ResultJson, await db.ExecutionQueueItems.AsNoTracking().Where(x => x.Id == recovered.Id)
            .Select(x => x.ResultJson).SingleAsync());
        var history = await ModelChangeHistory.Query(db).SingleAsync(x => x.PublicId == old.PublicId);
        Assert.Equal(old.Id, history.JobId);
        Assert.Null(history.RequestId);
        Assert.Equal(prior.AppliedAt, history.AppliedAt);
    }

    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData("20261205154853_SchemaChange003", 51004)]
    [InlineData("20261205175036_SchemaChange004", 51005)]
    [InlineData("20261205182718_SchemaChange005", 51006)]
    public async Task DirectModelChangeDowngradeKeepsLocalHistoryAndSchema(string migration, int code)
    {
        await using var fixture = new PartialUpdateSqlFixture { InitialMigration = migration };
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = new SysUser { Username = "retorno", Email = "retorno@example.invalid", DisplayName = "Solicitante", IsActive = true };
        db.Add(actor);
        await db.SaveChangesAsync();
        var request = Request(actor.Id);
        db.Add(request);
        await db.SaveChangesAsync();

        var applied = (await db.Database.GetAppliedMigrationsAsync()).ToArray();
        var error = await Assert.ThrowsAsync<SqlException>(() => db.GetService<IMigrator>().MigrateAsync(Previous));
        Assert.Equal(code, error.Number);
        Assert.Equal(applied, (await db.Database.GetAppliedMigrationsAsync()).ToArray());
        Assert.Equal(request.PublicId, (await db.ModelChangeRequests.AsNoTracking().SingleAsync()).PublicId);
        Assert.Equal(request.Snapshot.RowVersion, (await db.ModelChangeSnapshots.AsNoTracking().SingleAsync()).RowVersion);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeMixedHistoryKeepsOneOwnerAndOneSuccessfulAttempt()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var actor = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid", DisplayName = "Solicitante", IsActive = true };
        db.SysUsers.Add(actor);
        await db.SaveChangesAsync();
        var direct = Request(actor.Id);
        db.ModelChangeRequests.Add(direct);
        await db.SaveChangesAsync();
        Assert.Empty(await db.ExecutionQueueItems.ToListAsync());
        Assert.NotEmpty(direct.RowVersion);
        Assert.NotEmpty(direct.Snapshot.RowVersion);
        var scheduled = Job(ExecutionQueueStatuses.Scheduled);
        var historical = Job(ExecutionQueueStatuses.Completed);
        db.AddRange(scheduled, historical);
        await db.SaveChangesAsync();
        var later = Request(actor.Id);
        later.ExecutionQueueItemId = scheduled.Id;
        later.ScheduledAt = DateTimeOffset.UtcNow.AddHours(1);
        later.Status = ModelChangeRequestStatuses.Scheduled;
        db.Add(later);
        await db.SaveChangesAsync();
        var rows = await ModelChangeHistory.Query(db).Where(x => x.EntityType == nameof(SysGroup))
            .OrderByDescending(x => x.CreatedAt).ThenBy(x => x.PublicId).Take(10).ToListAsync();
        Assert.Equal(3, rows.Count);
        Assert.Null(rows.Single(x => x.PublicId == direct.PublicId).JobId);
        Assert.Equal(scheduled.Id, rows.Single(x => x.PublicId == later.PublicId).JobId);
        Assert.Null(rows.Single(x => x.PublicId == historical.PublicId).RequestId);
        Assert.DoesNotContain(rows, x => x.PublicId == scheduled.PublicId);

        var repeated = Request(actor.Id);
        repeated.SubmissionKey = direct.SubmissionKey;
        await RejectAsync(db, repeated, 2601, 2627);
        var duplicate = Request(actor.Id);
        duplicate.ExecutionQueueItemId = scheduled.Id;
        duplicate.ScheduledAt = later.ScheduledAt;
        duplicate.Status = ModelChangeRequestStatuses.Scheduled;
        await RejectAsync(db, duplicate, 2601, 2627);
        var invalid = Request(actor.Id);
        invalid.Status = ModelChangeRequestStatuses.Applied;
        await RejectAsync(db, invalid, 547);
        await RejectAsync(db, new ModelChangeSnapshot { ModelChangeRequestId = long.MaxValue }, 547);

        ModelChangeAttempt Attempt(int number) => new()
        {
            ModelChangeRequestId = direct.Id, Number = number, Executor = "Api",
            ActorSysUserId = actor.Id, StartedAt = DateTimeOffset.UtcNow
        };
        db.Add(Attempt(1));
        await db.SaveChangesAsync();
        await RejectAsync(db, Attempt(2), 2601, 2627);
        var first = await db.ModelChangeAttempts.SingleAsync();
        first.Result = "Applied";
        first.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        var second = Attempt(2);
        second.Result = "Applied";
        second.FinishedAt = DateTimeOffset.UtcNow;
        await RejectAsync(db, second, 2601, 2627);
        Assert.Single(await db.ModelChangeAttempts.ToListAsync());
    }

    private static async Task RejectAsync(SataxisDbContext db, object entity, params int[] expected)
    {
        db.ChangeTracker.Clear();
        db.Add(entity);
        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains(Assert.IsType<SqlException>(error.InnerException).Number, expected);
        db.ChangeTracker.Clear();
    }

    private static ExecutionQueueItem Job(string status) => new()
    {
        EntityType = nameof(SysGroup), EntityId = 1, OperationType = "UpdateAttributes",
        JobType = ExecutionQueueTypes.OperationalCatalogLifecycle, Status = status
    };

    private static ModelChangeRequest Request(long actorId) => new()
    {
        EntityType = nameof(SysGroup), EntityId = 1, OperationType = "UpdateAttributes",
        RequestedBySysUserId = actorId, RequestSource = "UI", SubmissionKey = Guid.NewGuid(),
        IntentHash = new string('a', 64), Snapshot = new ModelChangeSnapshot()
    };
}
