using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccessDeviationTrackingSqlTests
{
    [LiveSqlServerFact]
    [Trait("Category", "LiveSqlServer")]
    public async Task ConcurrentDetectionsShareOneCaseAndOlderEvidenceCannotOverwriteVerifiedResolution()
    {
        const string prefix = "SATAxisDeviationTrackingTest_";
        var name = prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = Environment.GetEnvironmentVariable("SATAXIS_LIVE_SQL_SERVER") ?? "localhost",
            InitialCatalog = name, IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10, MultipleActiveResultSets = false
        }.ConnectionString;
        DbContextOptions<SataxisDbContext> Options() => new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(connection, sql => sql.CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema))
            .Options;
        try
        {
            long accountId;
            await using (var seed = new SataxisDbContext(Options()))
            {
                await seed.Database.MigrateAsync();
                Assert.False(seed.Database.HasPendingModelChanges());
                var platform = new TechnicalPlatform { Code = "TEST", Name = "Plataforma de prueba" };
                seed.Add(platform); await seed.SaveChangesAsync();
                var account = new Account { TechnicalPlatformId = platform.Id, Username = "cuenta.prueba", Status = "Active" };
                seed.Add(account); await seed.SaveChangesAsync(); accountId = account.Id;
            }
            var start = DateTimeOffset.UtcNow.AddDays(-3);
            AccessDeviation Detection(string number, DateTimeOffset date) => new()
            {
                DeviationNumber = number, AccountId = accountId, DeviationType = AccessDeviationTypes.OrphanAccount,
                Description = "Cuenta huérfana comprobada", SourceDetectedAt = date, SourceEvidenceAt = date
            };
            await using var first = new SataxisDbContext(Options());
            await using var second = new SataxisDbContext(Options());
            await using (var transaction = await first.Database.BeginTransactionAsync())
            {
                first.Add(Detection("DET-1", start)); await first.SaveChangesAsync();
                await second.Database.OpenConnectionAsync();
                var competingSession = ((SqlConnection)second.Database.GetDbConnection()).ServerProcessId;
                second.Add(Detection("DET-2", start.AddDays(1)));
                var competing = second.SaveChangesAsync();
                await WaitForApplicationLockAsync(connection, competingSession);
                Assert.False(competing.IsCompleted);
                var reviewed = first.AccessDeviations.Local.Single();
                reviewed.Status = AccessDeviationStatuses.InReview; reviewed.DueDate = start.AddDays(10);
                reviewed.ResolutionNotes = "Revisión asignada durante la detección concurrente";
                await first.SaveChangesAsync();
                await transaction.CommitAsync(); await competing;
            }
            await using var verify = new SataxisDbContext(Options());
            Assert.Equal(1, await verify.AccessDeviationCases.CountAsync());
            Assert.Equal(2, await verify.AccessDeviationDetections.CountAsync());
            var reviewedCase = await verify.AccessDeviationCases.SingleAsync();
            Assert.Equal(AccessDeviationStatuses.InReview, reviewedCase.Status);
            Assert.Equal(start.AddDays(10), reviewedCase.DueDate);
            Assert.Equal("Revisión asignada durante la detección concurrente", reviewedCase.ResolutionNotes);
            var queries = new AccessDeviationQueryService(verify, new AccessCatalogPublicBoundaryService(verify));
            Assert.Equal(1, (await queries.GetPageAsync(new() { Search = "cuenta.prueba" })).Total);
            Assert.Equal(2, (await queries.GetPageAsync(new() { View = "history", Search = "cuenta.prueba" })).Total);
            Assert.Single((await queries.GetPageAsync(new() { View = "history", Unique = true })).Items);
            // Contexto largo ya había leído el caso antes de la corrección de otro proceso.
            _ = await first.AccessDeviationCases.SingleAsync();
            await using (var correction = new SataxisDbContext(Options()))
            {
                var deviation = await correction.AccessDeviations.SingleAsync(x => x.DeviationNumber == "DET-2");
                deviation.Status = AccessDeviationStatuses.Remediated;
                deviation.ResolutionNotes = "Postcondición verificada";
                await correction.SaveChangesAsync();
            }
            first.Add(Detection("DET-3", start.AddDays(2))); await first.SaveChangesAsync();
            verify.ChangeTracker.Clear();
            var corrected = await verify.AccessDeviationCases.SingleAsync();
            Assert.Equal(AccessDeviationStatuses.Remediated, corrected.Status);
            Assert.NotNull(corrected.ResolvedAt); Assert.Equal(3, corrected.DetectionCount);
            Assert.Equal(0, (await queries.GetPageAsync(new())).Total);
            Assert.Equal(3, (await queries.GetPageAsync(new() { View = "history" })).Total);
            // Una notificación de encolado posterior no puede deshacer una corrección verificada.
            await using (var lateTask = new SataxisDbContext(Options()))
            {
                var deviation = await lateTask.AccessDeviations.SingleAsync(x => x.DeviationNumber == "DET-1");
                deviation.Status = AccessDeviationStatuses.PendingRemediation;
                await lateTask.SaveChangesAsync();
            }
            verify.ChangeTracker.Clear();
            Assert.Equal(AccessDeviationStatuses.Remediated, (await verify.AccessDeviationCases.SingleAsync()).Status);
            Assert.Equal(0, (await queries.GetPageAsync(new())).Total);
            // Una lectura posterior que confirme recurrencia puede reabrir el mismo caso.
            first.Add(Detection("DET-4", corrected.LastEvidenceAt.AddSeconds(1))); await first.SaveChangesAsync();
            verify.ChangeTracker.Clear();
            Assert.Equal(AccessDeviationStatuses.Open, (await verify.AccessDeviationCases.SingleAsync()).Status);
            Assert.Equal(1, (await queries.GetPageAsync(new())).Total);
            Assert.Equal(4, (await queries.GetPageAsync(new() { View = "history" })).Total);
            Assert.Equal(4, (await queries.GetPageAsync(new() { View = "history", Sort = "personAccount", Direction = "asc" })).Total);
        }
        finally
        {
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(name[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            await using var cleanup = new SataxisDbContext(Options()); await cleanup.Database.EnsureDeletedAsync();
        }
    }

    private static async Task WaitForApplicationLockAsync(string connectionString, int sessionId)
    {
        // Se comprueba el bloqueo real de la sesión de prueba, también para comandos ADO.NET directos.
        await using var observer = new SqlConnection(connectionString);
        await observer.OpenAsync();
        await using var command = observer.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_database_id = DB_ID() AND resource_type = N'APPLICATION' AND request_session_id = @session AND request_status = N'WAIT';";
        command.Parameters.AddWithValue("@session", sessionId);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while ((int)(await command.ExecuteScalarAsync(timeout.Token))! == 0)
        {
            await Task.Delay(25, timeout.Token);
        }
    }
}
