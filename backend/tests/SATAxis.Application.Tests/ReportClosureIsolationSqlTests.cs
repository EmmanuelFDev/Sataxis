using System.Data;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ReportClosureIsolationSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData("View")]
    [InlineData("Export")]
    [InlineData("CertificationPdf")]
    [InlineData("LegacyReport")]
    [InlineData("ScheduledReport")]
    public async Task ReportCompletionDoesNotWaitForAccessRegistration(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var item = await SeedAsync(db, kind);
        await using var blocker = new SqlConnection(db.Database.GetConnectionString()); await blocker.OpenAsync();
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync();
        await HoldAccessRegistrationAsync(blocker, transaction);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var queue = Queue(db);
            var result = await queue.CompleteOwnedByInternalIdAsync(item.Id, "worker-reportes",
                new(true, "{\"page\":{\"items\":[]}}") { ExpectedAttempt = 1 }, timeout.Token);
            Assert.Equal(ExecutionQueueStatuses.Completed, result?.Status);
            db.ChangeTracker.Clear();
            var stored = await db.ExecutionQueueItems.SingleAsync(row => row.Id == item.Id);
            Assert.Equal(ExecutionQueueStatuses.Completed, stored.Status);
            Assert.Equal(1, stored.Attempts);
            Assert.NotNull(stored.FinishedAt);
        }
        finally { await transaction.RollbackAsync(); }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData("OtherWorker")]
    [InlineData("OtherAttempt")]
    [InlineData("ExpiredLease")]
    public async Task ReportCompletionStillRejectsAWorkerWithoutTheCurrentLease(string fault)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var item = await SeedAsync(db, "View");
        if (fault == "ExpiredLease")
        {
            item.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-1); await db.SaveChangesAsync();
        }
        await Assert.ThrowsAsync<ExecutionQueueLeaseLostException>(() => Queue(db).CompleteOwnedByInternalIdAsync(item.Id,
            fault == "OtherWorker" ? "otro-worker" : "worker-reportes",
            new(true, "{}") { ExpectedAttempt = fault == "OtherAttempt" ? 2 : 1 }));
        db.ChangeTracker.Clear();
        Assert.Equal(ExecutionQueueStatuses.Running,
            await db.ExecutionQueueItems.Where(row => row.Id == item.Id).Select(row => row.Status).SingleAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ReportCancellationDoesNotWaitForAccessRegistration()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var item = await SeedAsync(db, "Export");
        item.Status = ExecutionQueueStatuses.Queued; item.LockedByWorkerName = ""; item.LockedUntil = null;
        await db.SaveChangesAsync();
        await using var blocker = new SqlConnection(db.Database.GetConnectionString()); await blocker.OpenAsync();
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync();
        await HoldAccessRegistrationAsync(blocker, transaction);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            Assert.Equal(ExecutionQueueStatuses.Cancelled,
                (await Queue(db).CancelByInternalIdAsync(item.Id, "Cancelación de prueba", timeout.Token))?.Status);
        }
        finally { await transaction.RollbackAsync(); }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData("AccessWithViewSource")]
    [InlineData("ScheduledConnector")]
    [InlineData("ScheduledMismatchedReference")]
    public async Task AnAccessJobOrAnUnprovenScheduleKeepsTheRecipientContinuation(string kind)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var item = await SeedAsync(db, kind);
        // El sentinel se produce dentro de la continuación real, después de tomar
        // su reserva. El resultado completo debe revertirse junto con ella.
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Queue(db).CompleteByInternalIdAsync(item.Id, new(true, "{}")));
        Assert.Equal("Se invocó la continuación de accesos.", error.Message);
        db.ChangeTracker.Clear();
        Assert.Equal(ExecutionQueueStatuses.Running,
            await db.ExecutionQueueItems.Where(row => row.Id == item.Id).Select(row => row.Status).SingleAsync());
    }

    private static ExecutionQueueService Queue(SataxisDbContext db) => new(db,
        recipientAccess: () => throw new InvalidOperationException("Se invocó la continuación de accesos."));

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task AnAccessClosureStillWaitsForTheRealRegistrationReservation()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var item = await SeedAsync(db, "AccessWithViewSource");
        await using var blocker = new SqlConnection(db.Database.GetConnectionString()); await blocker.OpenAsync();
        await using var transaction = (SqlTransaction)await blocker.BeginTransactionAsync();
        await HoldAccessRegistrationAsync(blocker, transaction);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var completion = Queue(db).CompleteByInternalIdAsync(item.Id, new(true, "{}"), timeout.Token);
        try
        {
            await using var command = blocker.CreateCommand(); command.Transaction = transaction;
            command.CommandText = "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_database_id=DB_ID() AND resource_type='APPLICATION' AND resource_description LIKE '%ModelRegi%' AND request_status='WAIT';";
            while (Convert.ToInt32(await command.ExecuteScalarAsync(timeout.Token)) == 0)
                await Task.Delay(25, timeout.Token);
            Assert.False(completion.IsCompleted);
        }
        finally { await transaction.RollbackAsync(); }
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => completion);
        Assert.Equal("Se invocó la continuación de accesos.", error.Message);
        db.ChangeTracker.Clear();
        Assert.Equal(ExecutionQueueStatuses.Running,
            await db.ExecutionQueueItems.Where(row => row.Id == item.Id).Select(row => row.Status).SingleAsync());
    }

    private static async Task HoldAccessRegistrationAsync(SqlConnection connection, SqlTransaction transaction)
    {
        await using var command = connection.CreateCommand(); command.Transaction = transaction;
        command.CommandText = "DECLARE @r int; EXEC @r=sys.sp_getapplock @Resource=N'SATAxis.ExecutionQueue.ModelRegistration', @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=0; IF @r<0 THROW 50000,N'No se obtuvo la reserva de prueba.',1;";
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<ExecutionQueueItem> SeedAsync(SataxisDbContext db, string kind)
    {
        var item = new ExecutionQueueItem
        {
            JobType = ExecutionQueueTypes.ReportGeneration, QueueName = ExecutionQueueNames.Reports,
            RequestSource = kind == "View" ? "ReportView" : kind,
            Status = ExecutionQueueStatuses.Running, Attempts = 1, MaxAttempts = 1,
            LockedByWorkerName = "worker-reportes", LockedUntil = DateTimeOffset.UtcNow.AddMinutes(10),
            StartedAt = DateTimeOffset.UtcNow, PayloadJson = "{}", ResultJson = "{}"
        };
        if (kind.StartsWith("Scheduled", StringComparison.Ordinal))
        {
            var schedule = new ScheduledJob { Code = "AUD_ACTIVITY", Name = "Reporte de prueba",
                JobType = kind == "ScheduledConnector" ? ExecutionQueueTypes.ConnectorRead : "Report" };
            db.Add(schedule); await db.SaveChangesAsync();
            item.JobType = ExecutionQueueTypes.ScheduledJob; item.EntityType = nameof(ScheduledJob); item.EntityId = schedule.Id;
            item.PayloadJson = JsonSerializer.Serialize(new { scheduledJobId = kind == "ScheduledMismatchedReference" ? schedule.Id + 1 : schedule.Id });
        }
        if (kind == "AccessWithViewSource")
        {
            item.JobType = ExecutionQueueTypes.AccessModelReconciliation; item.RequestSource = "ReportView";
        }
        db.Add(item); await db.SaveChangesAsync(); return item;
    }
}
