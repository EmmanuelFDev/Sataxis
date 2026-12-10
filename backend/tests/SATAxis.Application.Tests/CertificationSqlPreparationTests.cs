using System.Data;
using System.Reflection;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Domain.Entities;
using SATAxis.Application.Connectors;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class CertificationSqlPreparationTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task SourceDetailsLargerThanTheWindowAreValidatedByFlowWithoutChangingAvailabilityRules()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var campaign = new CertificationCampaign { Code = "SOURCE-CAMPAIGN", Name = "Fuentes" };
        db.Add(campaign); await db.SaveChangesAsync();
        var connector = Guid.NewGuid();
        var proof = new CertificationExternalAccountAbsence(42, 31, "cuenta", "identidad", "SID", "dominio", DateTimeOffset.UtcNow, new string('x', 1024));
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "SOURCE-RUN", Status = "Completed",
            EvidenceSourcesJson = JsonSerializer.Serialize(new[] { new { ConnectorId = connector, ConnectorName = "  Fuente completa  ", ConnectorType = "SqlServer",
                Status = "Completed", RunId = Guid.NewGuid(), RecordsRead = 0, ErrorCount = 0, WarningCount = 1, AbsenceEvidenceComplete = false,
                EvidenceAvailable = false, ConfirmedAbsentAccounts = Enumerable.Repeat(proof, 10_000).ToArray() } }) };
        db.Add(run); await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var service = new ReportService(db);
        await SataxisEfTransaction.ExecuteReadOnlyAsync(db, async ct =>
        {
            var prepare = typeof(ReportService).GetMethod("PrepareCertificationKeysAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var task = (Task)prepare.Invoke(service, [new Dictionary<string, string> { ["runId"] = run.PublicId.ToString() }, null, null, ct])!;
            await task; var state = task.GetType().GetProperty("Result")!.GetValue(task)!;
            string Table(string name) => (string)state.GetType().GetMethod("Table", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(state, [name])!;
            try
            {
                var sources = typeof(ReportService).GetMethod("PrepareCertificationSourcesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await (Task)sources.Invoke(service, [state, ct])!;
                await using var command = db.Database.GetDbConnection().CreateCommand(); command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
                command.CommandText = "SELECT ConnectorId,Name,LooseAvailable,StrictAvailable,DATALENGTH(RawJson),DATALENGTH(MetaJson) FROM " + Table("Sources") + ";";
                await using var reader = await command.ExecuteReaderAsync(ct); Assert.True(await reader.ReadAsync(ct));
                Assert.Equal(connector, reader.GetGuid(0)); Assert.Equal("Fuente completa", reader.GetString(1));
                Assert.False(reader.GetBoolean(2)); Assert.True(reader.GetBoolean(3));
                Assert.True(reader.GetInt64(4) > 16L * 1024 * 1024); Assert.True(reader.GetInt64(5) < 4096);
                Assert.False(await reader.ReadAsync(ct));
            }
            finally
            {
                var drop = typeof(ReportService).GetMethod("DropCertificationTablesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await (ValueTask)drop.Invoke(service, [state])!;
            }
            return true;
        }, CancellationToken.None, IsolationLevel.Snapshot);
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task KeysKeepCampaignDatePrecedenceLatestLinksAndSeparateLargeSnapshotArrays()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var instant = new DateTimeOffset(2026, 11, 1, 10, 0, 0, TimeSpan.Zero);
        var campaign = new CertificationCampaign { Code = "PREP-CAMPAIGN", Name = "Campaña", CreatedAt = instant };
        var platform = new TechnicalPlatform { Code = "PREP-PLATFORM", Name = "Plataforma" };
        var people = Enumerable.Range(0, 3).Select(index => new Person { EmployeeNumber = $"PREP-P-{index}", FirstName = $"Persona {index}" }).ToArray();
        db.AddRange(campaign, platform); db.AddRange(people); await db.SaveChangesAsync();
        var account = new Account { Username = "prep-account", PersonId = people[0].Id, TechnicalPlatformId = platform.Id };
        var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "PREP-RUN", Status = "Completed",
            EvidenceSourcesJson = JsonSerializer.Serialize(new[] { new { connectorId = Guid.NewGuid(), connectorName = "Fuente",
                absenceAccountIds = Enumerable.Range(0, 5000).ToArray() } }),
            ScopeSnapshotJson = JsonSerializer.Serialize(new { personContexts = new[] { new { personId = people[0].Id }, new { personId = people[1].Id } },
                technicalScopeApplications = new[] { new { businessApplicationId = 0 } } }) };
        db.AddRange(account, run); await db.SaveChangesAsync();
        var item = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
            AccountId = account.Id, CanonicalAccessKey = "PREP-KEY", SequenceNumber = 1, CreatedAt = instant.AddMonths(-1) };
        db.Add(item); await db.SaveChangesAsync();
        db.AddRange(new AccessDeviation { DeviationNumber = "PREP-D1", CertificationItemId = item.Id, PersonId = people[1].Id, CreatedAt = instant },
            new AccessDeviation { DeviationNumber = "PREP-D2", CertificationItemId = item.Id, PersonId = people[2].Id, CreatedAt = instant });
        await db.SaveChangesAsync();
        // SaveChanges asigna CreatedAt del dominio. Fijar después las fechas
        // históricas que este escenario necesita contrastar.
        await db.CertificationCampaigns.Where(row => row.Id == campaign.Id).ExecuteUpdateAsync(set => set.SetProperty(row => row.CreatedAt, instant));
        await db.CertificationItems.Where(row => row.Id == item.Id).ExecuteUpdateAsync(set => set.SetProperty(row => row.CreatedAt, instant.AddMonths(-1)));
        await db.AccessDeviations.Where(row => row.CertificationItemId == item.Id).ExecuteUpdateAsync(set => set.SetProperty(row => row.CreatedAt, instant));
        var service = new ReportService(db);
        await SataxisEfTransaction.ExecuteReadOnlyAsync(db, async ct =>
        {
            var prepare = typeof(ReportService).GetMethod("PrepareCertificationKeysAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var task = (Task)prepare.Invoke(service, [new Dictionary<string, string>(), instant.AddDays(-1), instant.AddDays(1), ct])!;
            await task;
            var state = task.GetType().GetProperty("Result")!.GetValue(task)!;
            string Table(string name) => (string)state.GetType().GetMethod("Table", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(state, [name])!;
            try
            {
                await using var command = db.Database.GetDbConnection().CreateCommand();
                command.Transaction = db.Database.CurrentTransaction!.GetDbTransaction();
                command.CommandText = "SELECT Id,PersonId,PlatformId FROM " + Table("Items") + "; SELECT DATALENGTH(RawJson),DATALENGTH(MetaJson) FROM " + Table("Sources")
                    + "; SELECT COUNT_BIG(*) FROM " + Table("RawScopes") + ";";
                await using var reader = await command.ExecuteReaderAsync(ct);
                Assert.True(await reader.ReadAsync(ct)); Assert.Equal(item.Id, reader.GetInt64(0));
                Assert.Equal(people[2].Id, reader.GetInt64(1)); Assert.True(reader.IsDBNull(2)); Assert.False(await reader.ReadAsync(ct));
                Assert.True(await reader.NextResultAsync(ct)); Assert.True(await reader.ReadAsync(ct));
                Assert.True(reader.GetInt64(0) > 20_000); Assert.True(reader.GetInt64(1) < 4096);
                Assert.True(await reader.NextResultAsync(ct)); Assert.True(await reader.ReadAsync(ct)); Assert.Equal(3L, reader.GetInt64(0));
            }
            finally
            {
                var drop = typeof(ReportService).GetMethod("DropCertificationTablesAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
                await (ValueTask)drop.Invoke(service, [state])!;
            }
            return true;
        }, CancellationToken.None, IsolationLevel.Snapshot);
    }
}
