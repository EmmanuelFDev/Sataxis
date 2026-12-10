using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueCertificationCancellationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingCampaignCancellationPreservesAtomicityRecurrenceAndWorkerOwnershipSql()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        foreach (var status in new[] { ExecutionQueueStatuses.Queued, ExecutionQueueStatuses.Scheduled, ExecutionQueueStatuses.Paused, ExecutionQueueStatuses.Retry })
        {
            await using var db = fixture.CreateContext();
            var (campaign, item) = await SeedAsync(db, status);
            var service = new ExecutionQueueService(db, PartialUpdateSqlFixture.CurrentUser(), PartialUpdateSqlFixture.Audit(db));
            Assert.Null((await service.GetByInternalIdAsync(item.Id))!.CancelBlockReason);
            Assert.Equal(ExecutionQueueStatuses.Cancelled, (await service.CancelAsync(item.PublicId, "Prueba de cancelación pendiente"))!.Status);
            await service.CancelAsync(item.PublicId, "Segundo intento idempotente");
            await using var verify = fixture.CreateContext();
            Assert.Equal(CertificationCampaignStatuses.Cancelled, (await verify.CertificationCampaigns.SingleAsync(x => x.Id == campaign.Id)).Status);
            Assert.Single(await verify.CertificationCampaignEvents.Where(x => x.CertificationCampaignId == campaign.Id).ToListAsync());
            Assert.Single(await verify.AuditLogs.Where(x => x.TargetEntityPublicId == campaign.PublicId).ToListAsync());
            Assert.Empty(await verify.CertificationCampaignRuns.Where(x => x.CertificationCampaignId == campaign.Id).ToListAsync());
        }
        await using (var db = fixture.CreateContext())
        {
            var (campaign, item) = await SeedAsync(db, ExecutionQueueStatuses.Scheduled);
            campaign.RecurrenceFrequency = "Daily";
            campaign.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Active;
            campaign.NextOccurrenceAt = DateTimeOffset.UtcNow.AddDays(1);
            await db.SaveChangesAsync();
            var next = campaign.NextOccurrenceAt;
            await new ExecutionQueueService(db).CancelAsync(item.PublicId, "Cancelar sólo esta ocurrencia");
            await using var verify = fixture.CreateContext();
            var saved = await verify.CertificationCampaigns.SingleAsync(x => x.Id == campaign.Id);
            Assert.Equal(CertificationCampaignStatuses.Scheduled, saved.Status);
            Assert.Equal(CertificationCampaignRecurrenceStatuses.Active, saved.RecurrenceStatus);
            Assert.Equal(next, saved.NextOccurrenceAt);
        }
        await using (var db = fixture.CreateContext())
        {
            var (campaign, item) = await SeedAsync(db, ExecutionQueueStatuses.Paused);
            item.Attempts = 1;
            await db.SaveChangesAsync();
            var service = new ExecutionQueueService(db);
            Assert.Contains("ya inició", (await service.GetByInternalIdAsync(item.Id))!.CancelBlockReason);
            await Assert.ThrowsAsync<InvalidOperationException>(() => service.CancelAsync(item.PublicId, "No cancelar evidencia iniciada"));
            await using var verify = fixture.CreateContext();
            Assert.Equal(ExecutionQueueStatuses.Paused, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == item.Id)).Status);
            Assert.Equal(CertificationCampaignStatuses.Scheduled, (await verify.CertificationCampaigns.SingleAsync(x => x.Id == campaign.Id)).Status);
        }

        long racedId;
        long racedCampaignId;
        await using (var seed = fixture.CreateContext())
        {
            var (campaign, item) = await SeedAsync(seed, ExecutionQueueStatuses.Queued);
            racedId = item.Id;
            racedCampaignId = campaign.Id;
        }
        var takeover = new WorkerTakeover(fixture.Options, racedId);
        var options = new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(takeover).Options;
        await using (var cancelling = new SataxisDbContext(options))
        {
            await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => new ExecutionQueueService(cancelling)
                .CancelByInternalIdAsync(racedId, "Carrera con la toma del Worker"));
        }
        await using (var verify = fixture.CreateContext())
        {
            Assert.Equal(ExecutionQueueStatuses.Running, (await verify.ExecutionQueueItems.SingleAsync(x => x.Id == racedId)).Status);
            Assert.Equal(CertificationCampaignStatuses.Scheduled, (await verify.CertificationCampaigns.SingleAsync(x => x.Id == racedCampaignId)).Status);
            Assert.Empty(await verify.CertificationCampaignEvents.Where(x => x.CertificationCampaignId == racedCampaignId).ToListAsync());
            Assert.Empty(await verify.ExecutionQueueItemLogs.Where(x => x.ExecutionQueueItemId == racedId).ToListAsync());
        }
    }

    private static async Task<(CertificationCampaign Campaign, ExecutionQueueItem Item)> SeedAsync(SataxisDbContext db, string status)
    {
        var campaign = new CertificationCampaign { Code = Guid.NewGuid().ToString("N"), Name = "Cancelación de prueba", Status = CertificationCampaignStatuses.Scheduled };
        db.Add(campaign);
        await db.SaveChangesAsync();
        var item = new ExecutionQueueItem { JobType = CertificationCampaignQueueJobTypes.Execute, QueueName = ExecutionQueueNames.Certification,
            EntityType = nameof(CertificationCampaign), EntityId = campaign.Id, Status = status };
        db.Add(item);
        await db.SaveChangesAsync();
        return (campaign, item);
    }

    private sealed class WorkerTakeover(DbContextOptions<SataxisDbContext> options, long itemId) : SaveChangesInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await using var worker = new SataxisDbContext(options);
            await worker.ExecutionQueueItems.Where(x => x.Id == itemId).ExecuteUpdateAsync(setters => setters
                .SetProperty(x => x.Status, ExecutionQueueStatuses.Running).SetProperty(x => x.Attempts, 1), cancellationToken);
            return result;
        }
    }
}
