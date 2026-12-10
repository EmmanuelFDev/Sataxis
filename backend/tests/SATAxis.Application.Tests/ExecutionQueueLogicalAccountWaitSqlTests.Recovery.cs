using System.Diagnostics;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class ExecutionQueueLogicalAccountWaitSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RecoveryScriptPreservesEvidenceRejectsDriftAndKeepsBothFailedAndFalseCompletedJobsPaused()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        db.Add(new SystemParameter { Key = "ExecutionQueuePaused", Value = "true" });
        var person = new Person { EmployeeNumber = "recuperacion", FirstName = "Persona", LastName = "Recuperación" };
        db.Add(person); await db.SaveChangesAsync();
        var dependency = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation,
            EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Completed,
            PayloadJson = "{\"operationVariant\":\"AccountCreationPlan\"}" };
        var parent = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelPersonReconciliation,
            EntityType = nameof(Person), EntityId = person.Id, Status = ExecutionQueueStatuses.Completed };
        db.AddRange(dependency, parent); await db.SaveChangesAsync();
        var jobs = new List<ExecutionQueueItem>();
        foreach (var status in new[] { ExecutionQueueStatuses.Failed, ExecutionQueueStatuses.Completed })
        {
            var incident = new AccessDeviation { DeviationNumber = status, PersonId = person.Id };
            db.Add(incident); await db.SaveChangesAsync();
            var job = new ExecutionQueueItem { JobType = ExecutionQueueTypes.ResolveLogicalAccountRequirement,
                EntityType = nameof(AccessDeviation), EntityId = incident.Id, OperationVersion = 1,
                RequestSource = "SATAxis.LogicalAccountAutomation", Status = status, ParentExecutionQueueItemId = parent.Id,
                Attempts = 59023, MaxAttempts = 59024, QueueName = ExecutionQueueNames.IamAccess,
                FinishedAt = DateTimeOffset.UtcNow, ProgressMessage = "Resultado anterior" };
            job.ResultJson = LegacyWaitCheckpoint(job, dependency.PublicId);
            db.Add(job); await db.SaveChangesAsync();
            db.Add(new ExecutionQueueItemLog { ExecutionQueueItemId = job.Id, Message = "Evidencia anterior que debe conservarse", DetailsJson = "{\"original\":true}" });
            await db.SaveChangesAsync(); jobs.Add(job);
        }
        var originalResults = jobs.ToDictionary(x => x.Id, x => x.ResultJson);
        var directory = Path.Combine(RecoveryRepositoryRoot(), "artifacts", "test-results", "worker-wait-recovery", Guid.NewGuid().ToString("N"));
        var first = Path.Combine(directory, "primera");
        await PrepareRecoveryAsync(db.Database.GetConnectionString()!, jobs, first);
        Assert.Equal(2, await db.ExecutionQueueItemLogs.CountAsync());
        Assert.Equal(originalResults[jobs[0].Id], (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == jobs[0].Id)).ResultJson);
        await db.SystemParameters.Where(x => x.Key == "ExecutionQueuePaused").ExecuteUpdateAsync(set => set.SetProperty(x => x.Value, "false"));
        await Assert.ThrowsAsync<SqlException>(() => ExecuteRecoverySqlAsync(db.Database.GetConnectionString()!, first, "recover.sql"));
        await db.SystemParameters.Where(x => x.Key == "ExecutionQueuePaused").ExecuteUpdateAsync(set => set.SetProperty(x => x.Value, "true"));
        await db.ExecutionQueueItems.Where(x => x.Id == jobs[1].Id).ExecuteUpdateAsync(set => set.SetProperty(x => x.ProgressMessage, "Cambió después de la fotografía"));
        await Assert.ThrowsAsync<SqlException>(() => ExecuteRecoverySqlAsync(db.Database.GetConnectionString()!, first, "recover.sql"));
        Assert.Equal(2, await db.ExecutionQueueItemLogs.CountAsync());
        var final = Path.Combine(directory, "vigente");
        await PrepareRecoveryAsync(db.Database.GetConnectionString()!, jobs, final);
        await ExecuteRecoverySqlAsync(db.Database.GetConnectionString()!, final, "validate.sql");
        Assert.Equal(2, await db.ExecutionQueueItemLogs.CountAsync());
        await ExecuteRecoverySqlAsync(db.Database.GetConnectionString()!, final, "recover.sql");
        db.ChangeTracker.Clear();
        foreach (var old in jobs)
        {
            var saved = await db.ExecutionQueueItems.SingleAsync(x => x.Id == old.Id);
            Assert.Equal(ExecutionQueueStatuses.Paused, saved.Status); Assert.True(saved.PauseRequested);
            Assert.Equal(59023, saved.Attempts); Assert.Equal(59023, saved.MaxAttempts);
            Assert.Null(saved.FinishedAt); Assert.Null(saved.LockedUntil); Assert.Empty(saved.LockedByWorkerName);
            Assert.False(ExecutionQueueCompletionCheckpoint.Contains(saved.ResultJson));
            var logs = await db.ExecutionQueueItemLogs.Where(x => x.ExecutionQueueItemId == saved.Id).OrderBy(x => x.Id).ToArrayAsync();
            Assert.Equal(2, logs.Length); Assert.Equal("{\"original\":true}", logs[0].DetailsJson);
            using var evidence = JsonDocument.Parse(logs[1].DetailsJson);
            Assert.Equal(originalResults[old.Id], evidence.RootElement.GetProperty("logicalAccountWaitRecoveryEvidence").GetProperty("ResultJson").GetRawText());
            Assert.DoesNotContain("logicalAccountWaitRecoveryEvidence", ExecutionQueuePublicSerialization.SanitizeJson(logs[1].DetailsJson));
        }
        await Assert.ThrowsAsync<SqlException>(() => ExecuteRecoverySqlAsync(db.Database.GetConnectionString()!, final, "recover.sql"));
        Assert.Equal(4, await db.ExecutionQueueItemLogs.CountAsync());
        Assert.All(await db.AccessDeviations.ToArrayAsync(), incident => Assert.Equal(AccessDeviationStatuses.Open, incident.Status));
        Assert.False(await db.Accounts.AnyAsync());
        var queue = new ExecutionQueueService(db);
        Assert.Null(await queue.ClaimNextAsync("sin-reanudar", TimeSpan.FromMinutes(10)));
        // Sólo en la base temporal: reanudar un trabajo autoriza un único intento nuevo.
        var resumed = (await queue.ResumeByInternalIdAsync(jobs[0].Id, "Validar la recuperación en la base temporal"))!;
        Assert.Equal(59024, resumed.MaxAttempts);
        Assert.Null(await queue.ClaimNextAsync("pausa-global-vigente", TimeSpan.FromMinutes(10)));
        await db.SystemParameters.Where(x => x.Key == "ExecutionQueuePaused").ExecuteUpdateAsync(set => set.SetProperty(x => x.Value, "false"));
        var claimed = (await queue.ClaimNextAsync("recuperador", TimeSpan.FromMinutes(10)))!;
        Assert.Equal(jobs[0].Id, claimed.Id); Assert.Equal(59024, claimed.Attempts);
        var handler = new RevalidatedHandler();
        var dispatcher = new ExecutionQueueJobDispatcher([handler], new ExecutionFailureClassifier(), NullLogger<ExecutionQueueJobDispatcher>.Instance);
        var outcome = await dispatcher.ProcessAsync(claimed, new AllowRuntime(), default);
        Assert.True(outcome.Success); Assert.Equal(1, handler.Calls);
        Assert.Equal(ExecutionQueueStatuses.Completed, (await queue.CompleteOwnedByInternalIdAsync(claimed.Id, "recuperador",
            outcome with { ExpectedAttempt = claimed.Attempts }))!.Status);
        Assert.Equal(ExecutionQueueStatuses.Paused, (await db.ExecutionQueueItems.AsNoTracking().SingleAsync(x => x.Id == jobs[1].Id)).Status);
    }

    private static async Task PrepareRecoveryAsync(string connectionString, List<ExecutionQueueItem> jobs, string output)
    {
        var connection = new SqlConnectionStringBuilder(connectionString);
        var start = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File",
            Path.Combine(RecoveryRepositoryRoot(), "scripts", "utilities", "development", "New-SATAxisLogicalAccountWaitRecovery.ps1"),
            "-Server", connection.DataSource, "-Database", connection.InitialCatalog, "-JobIds", string.Join(',', jobs.Select(x => x.PublicId)), "-OutputDirectory", output })
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var stdout = process.StandardOutput.ReadToEndAsync(); var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        await process.WaitForExitAsync(timeout.Token);
        Assert.True(process.ExitCode == 0, await stdout + await stderr);
    }

    private static async Task ExecuteRecoverySqlAsync(string connectionString, string directory, string name)
    {
        await using var connection = new SqlConnection(connectionString); await connection.OpenAsync();
        await using var command = connection.CreateCommand(); command.CommandTimeout = 30;
        command.CommandText = await File.ReadAllTextAsync(Path.Combine(directory, name));
        await command.ExecuteNonQueryAsync();
    }

    private static string RecoveryRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "installer", "internal"))) directory = directory.Parent;
        return directory?.FullName ?? throw new DirectoryNotFoundException("No se encontró el repositorio de las pruebas.");
    }

    private sealed class RevalidatedHandler : IExecutionQueueJobHandler
    {
        public bool IsFallback => false;
        public int Calls { get; private set; }
        public bool CanHandle(string jobType) => jobType == ExecutionQueueTypes.ResolveLogicalAccountRequirement;
        public Task<object> HandleAsync(ExecutionQueueJobContext context, CancellationToken ct)
        { Calls++; return Task.FromResult<object>(new LogicalAccountAutomationResult("NoLongerRequired", "Reevaluación terminada")); }
    }
}
