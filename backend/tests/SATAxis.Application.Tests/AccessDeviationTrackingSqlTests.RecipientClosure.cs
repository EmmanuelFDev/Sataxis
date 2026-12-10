using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccessDeviationTrackingSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveSqlServer")]
    [InlineData(AccessDeviationTypes.MissingRecipientAccount)]
    [InlineData(AccessDeviationTypes.AmbiguousRecipientAccount)]
    public async Task SelectingTheLogicalAccountClosesTheOriginalRecipientCaseWithoutAnotherDetection(string deviationType)
    {
        const string prefix = "SATAxisRecipientCaseTest_";
        var name = prefix + Guid.NewGuid().ToString("N");
        var connection = new SqlConnectionStringBuilder
        {
            DataSource = Environment.GetEnvironmentVariable("SATAXIS_LIVE_SQL_SERVER") ?? "localhost",
            InitialCatalog = name, IntegratedSecurity = true, Encrypt = false, ConnectTimeout = 10
        }.ConnectionString;
        var options = new DbContextOptionsBuilder<SataxisDbContext>().UseSqlServer(connection,
            sql => sql.CommandTimeout(120).MigrationsHistoryTable("__EFMigrationsHistory", SataxisDbContext.DefaultSchema)).Options;
        try
        {
            await using var db = new SataxisDbContext(options);
            await db.Database.MigrateAsync();
            var platform = new TechnicalPlatform { Code = "TEST", Name = "Plataforma de prueba" };
            db.Add(platform); await db.SaveChangesAsync();
            var person = new Person { FirstName = "Identidad", LastName = "Temporal", EmployeeNumber = "QA-RECEPTOR" };
            db.Add(person); await db.SaveChangesAsync();
            var account = new Account { TechnicalPlatformId = platform.Id, PersonId = person.Id, Username = "cuenta.logica", Status = "Active" };
            db.Add(account); await db.SaveChangesAsync();
            var deviation = new AccessDeviation
            {
                DeviationNumber = "CTA-REC-PRUEBA", PersonId = person.Id, DeviationType = deviationType,
                Description = "Falta resolver el receptor lógico", SourceDetectedAt = DateTimeOffset.UtcNow.AddMinutes(-1)
            };
            db.Add(deviation); await db.SaveChangesAsync();
            var original = await db.AccessDeviationCases.SingleAsync();
            var originalId = original.Id;
            var originalDetection = await db.AccessDeviationDetections.SingleAsync();
            deviation.AccountId = account.Id;
            deviation.Status = AccessDeviationStatuses.Closed;
            deviation.ResolutionNotes = "Cuenta seleccionada; la existencia física continúa sin verificar.";
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();

            var closed = await db.AccessDeviationCases.SingleAsync();
            Assert.Equal(originalId, closed.Id);
            Assert.Equal(AccessDeviationStatuses.Closed, closed.Status);
            Assert.NotNull(closed.ResolvedAt);
            Assert.Equal(originalDetection.Id, (await db.AccessDeviationDetections.SingleAsync()).Id);
            Assert.Equal(originalId, (await db.AccessDeviations.SingleAsync()).AccessDeviationCaseId);
            var queries = new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db));
            Assert.Equal(0, (await queries.GetPageAsync(new())).Total);
            var history = Assert.Single((await queries.GetPageAsync(new() { View = "history" })).Items);
            Assert.Equal(AccessDeviationStatuses.Closed, history.Status);
            Assert.Equal(closed.PublicId, history.CaseId);
            Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
            Assert.Empty(await db.AccountTechnicalConnections.ToArrayAsync());
            // Repetir la confirmación no crea otro caso ni una ejecución física.
            var repeated = await db.AccessDeviations.SingleAsync();
            repeated.ResolutionNotes += " Confirmación repetida.";
            await db.SaveChangesAsync();
            Assert.Single(await db.AccessDeviationCases.ToArrayAsync());
            Assert.Single(await db.AccessDeviationDetections.ToArrayAsync());
        }
        finally
        {
            if (!name.StartsWith(prefix, StringComparison.Ordinal) || !Guid.TryParseExact(name[prefix.Length..], "N", out _))
                throw new InvalidOperationException("La limpieza sólo admite la base temporal de esta prueba.");
            await using var cleanup = new SataxisDbContext(options);
            await cleanup.Database.EnsureDeletedAsync();
        }
    }
}
