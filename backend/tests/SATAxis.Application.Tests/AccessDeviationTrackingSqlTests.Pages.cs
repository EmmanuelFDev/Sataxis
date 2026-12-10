using System.Data.Common;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class AccessDeviationTrackingSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task LastPagesAndCaseHistoryKeepRunReferencesWithoutLoadingBodiesBeforePaging()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        Guid oldCaseId, oldDeviationId, runPublicId, reconciliationPublicId;
        Guid[] oldDetectionIds;
        await using (var seed = fixture.CreateContext())
        {
            var platform = new TechnicalPlatform { Code = "PAGE-DEV", Name = "Plataforma de prueba" };
            var campaign = new CertificationCampaign { Code = "PAGE-DEV", Name = "Campaña de prueba" };
            seed.AddRange(platform, campaign); await seed.SaveChangesAsync();
            var account = new Account { TechnicalPlatformId = platform.Id, Username = "cuenta.antigua" };
            var other = new Account { TechnicalPlatformId = platform.Id, Username = "cuenta.nueva" };
            var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id, RunNumber = "PAGE-DEV",
                ScopeSnapshotJson = "{\"scope\":\"" + new string('x', 2_000_000) + "\"}" };
            var reconciliation = new AccessReconciliationRun { RunNumber = "PAGE-DEV", Summary = new string('y', 2_000_000) };
            seed.AddRange(account, other, run, reconciliation); await seed.SaveChangesAsync();
            var at = DateTimeOffset.UtcNow.AddDays(-10);
            var item = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                SequenceNumber = 1, CanonicalAccessKey = "PAGE-DEV", AccountId = account.Id, EvaluatedAt = at };
            seed.Add(item); await seed.SaveChangesAsync();
            var old = new AccessDeviation { DeviationNumber = "PAGE-OLD", AccountId = account.Id,
                DeviationType = AccessDeviationTypes.MissingRequiredAccess, CertificationCampaignId = campaign.Id,
                CertificationItemId = item.Id, AccessReconciliationRunId = reconciliation.Id, Description = "Detección antigua" };
            var newer = new AccessDeviation { DeviationNumber = "PAGE-NEW", AccountId = other.Id,
                DeviationType = AccessDeviationTypes.OrphanAccount, SourceDetectedAt = at.AddDays(5),
                SourceEvidenceAt = at.AddDays(5), Description = "Detección nueva" };
            seed.AddRange(old, newer); await seed.SaveChangesAsync();
            var oldCase = await seed.AccessDeviationCases.SingleAsync(row => row.Id == old.AccessDeviationCaseId);
            var firstDetection = await seed.AccessDeviationDetections.SingleAsync(row => row.AccessDeviationId == old.Id);
            var extra = Enumerable.Range(1, 3).Select(i => new AccessDeviationDetection
            {
                AccessDeviationCaseId = oldCase.Id, AccessDeviationId = old.Id, OriginKey = $"PAGE-DEV-{i}",
                CertificationCampaignRunId = run.Id, AccessReconciliationRunId = reconciliation.Id,
                DetectedAt = firstDetection.DetectedAt.AddHours(i), EvidenceAt = firstDetection.EvidenceAt.AddHours(i),
                Description = $"Detección histórica {i}"
            }).ToArray();
            seed.AddRange(extra); oldCase.DetectionCount = 4;
            oldCase.LastDetectedAt = extra[^1].DetectedAt; oldCase.LastEvidenceAt = extra[^1].EvidenceAt;
            // Las referencias históricas se conservan aunque se retire su ejecución.
            run.IsDeleted = true; reconciliation.IsDeleted = true;
            await seed.SaveChangesAsync();
            oldCaseId = oldCase.PublicId; oldDeviationId = old.PublicId;
            runPublicId = run.PublicId; reconciliationPublicId = reconciliation.PublicId;
            oldDetectionIds = extra.Reverse().Select(row => row.PublicId).Append(firstDetection.PublicId).ToArray();
        }

        var commands = new DeviationPageCommands();
        await using var db = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options)
            .AddInterceptors(commands).Options);
        await db.Database.OpenConnectionAsync();
        var connection = (SqlConnection)db.Database.GetDbConnection();
        connection.StatisticsEnabled = true; connection.ResetStatistics();
        var service = new AccessDeviationQueryService(db, new AccessCatalogPublicBoundaryService(db));
        var last = await service.GetPageAsync(new() { Page = 999, PageSize = 1 });
        Assert.Equal(2, last.Total); Assert.Equal(2, last.Page);
        var latest = Assert.Single(last.Items);
        Assert.Equal(oldCaseId, latest.CaseId); Assert.Equal(oldDeviationId, latest.Id);
        Assert.Equal(oldDetectionIds[0], latest.DetectionId);
        Assert.Equal(runPublicId, latest.CertificationCampaignRunId);
        Assert.Equal(reconciliationPublicId, latest.AccessReconciliationRunId);
        var historyLast = await service.GetPageAsync(new() { View = "history", Page = 999, PageSize = 1 });
        Assert.Equal(5, historyLast.Total); Assert.Equal(5, historyLast.Page);
        Assert.Equal(oldDetectionIds[^1], Assert.Single(historyLast.Items).DetectionId);
        var inner = await service.GetPageAsync(new() { View = "history", CaseId = oldCaseId });
        Assert.Equal(4, inner.Total); Assert.Equal(oldDetectionIds, inner.Items.Select(row => Assert.IsType<Guid>(row.DetectionId)));
        Assert.All(inner.Items, row =>
        {
            Assert.Equal(runPublicId, row.CertificationCampaignRunId);
            Assert.Equal(reconciliationPublicId, row.AccessReconciliationRunId);
        });
        var innerLast = await service.GetPageAsync(new() { View = "history", CaseId = oldCaseId, Page = 2, PageSize = 2 });
        Assert.Equal(oldDetectionIds.Skip(2), innerLast.Items.Select(row => Assert.IsType<Guid>(row.DetectionId)));
        var unique = await service.GetPageAsync(new() { View = "history", CaseId = oldCaseId, Unique = true });
        Assert.Equal(1, unique.Total); Assert.Equal(oldDetectionIds[0], Assert.Single(unique.Items).DetectionId);
        Assert.DoesNotContain(commands.Text, sql => sql.Contains("ScopeSnapshotJson"));
        var reconciliationReads = commands.Text.Where(sql => sql.Contains("FROM [sataxis].[AccessReconciliationRun]"));
        Assert.NotEmpty(reconciliationReads);
        Assert.All(reconciliationReads, sql => Assert.DoesNotContain("[Summary]", sql));
        // Los predicados correlacionados pueden conservar columnas no usadas
        // en una subconsulta. Comprobar el resultado real del lector de página.
        Assert.Equal(5, commands.PageFieldCounts.Count);
        Assert.All(commands.PageFieldCounts, count => Assert.Equal(1, count));
        Assert.True(Assert.IsType<long>(connection.RetrieveStatistics()["BytesReceived"]) < 500_000);
        Assert.False(db.ChangeTracker.HasChanges());
    }

    private sealed class DeviationPageCommands : DbCommandInterceptor
    {
        internal List<string> Text { get; } = [];
        internal List<int> PageFieldCounts { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
            CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        { Text.Add(command.CommandText); return ValueTask.FromResult(result); }
        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command,
            CommandExecutedEventData eventData, DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("OFFSET")) PageFieldCounts.Add(result.FieldCount);
            return ValueTask.FromResult(result);
        }
    }
}
