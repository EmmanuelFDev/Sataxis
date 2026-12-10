using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using Xunit.Abstractions;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    private readonly ITestOutputHelper _scheduleOutput;
    public CertificationCampaignScheduleGovernanceSqlTests(ITestOutputHelper scheduleOutput) => _scheduleOutput = scheduleOutput;

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CampaignScheduleReprogramAndCancellationAllowOwnedProgressBeforeCommit()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db);
        var start = DateTimeOffset.UtcNow.AddDays(5);
        foreach (var action in new[] { "Programar", "Reprogramar", "Cancelar" })
        {
            db.ChangeTracker.Clear();
            var campaign = await db.CertificationCampaigns.SingleAsync(x => x.Id == seed.Campaign.Id);
            var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            var body = action == "Programar"
                ? JsonSerializer.SerializeToElement(new CertificationCampaignInitialScheduleRequest
                    { RowVersion = campaign.RowVersion, StartAt = start.ToString("O"), Reason = "Programar campaña de prueba" }, json)
                : JsonSerializer.SerializeToElement(new PutCertificationCampaignScheduleRequest
                    { RowVersion = campaign.RowVersion, StartAt = start.AddDays(2).ToString("O"), Reason = "Prueba de agenda con reserva independiente" }, json);
            var service = Service(db, seed.Requester);
            var response = action switch
            {
                "Programar" => await service.ScheduleDraftAsync(campaign.PublicId, body, default),
                "Reprogramar" => await service.ReprogramScheduledAsync(campaign.PublicId, body, default),
                _ => await service.CancelScheduledAsync(campaign.PublicId, JsonSerializer.SerializeToElement(new
                    { rowVersion = Convert.ToBase64String(campaign.RowVersion), reason = "Cancelar agenda de prueba" }), default)
            };
            Assert.Equal(UseCaseHttpStatus.Accepted, response.Status);
            var task = await db.ExecutionQueueItems.Where(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle
                && x.EntityType == nameof(CertificationCampaign) && x.EntityId == campaign.Id).OrderByDescending(x => x.Id).FirstAsync();
            await ApproveAsync(db, seed.Approver, task);
            Assert.Equal(UseCaseHttpStatus.Ok, (await new AccessChangeTaskApplicationService(db, new Actor(seed.Requester))
                .ApplyNowAsync(new([task.PublicId]))).Status);
            const string worker = "prueba-agenda-campana";
            var claimed = await new ExecutionQueueService(db).ClaimNextAsync(worker, TimeSpan.FromMinutes(5));
            Assert.NotNull(claimed); Assert.Equal(task.Id, claimed.Id);
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            await SataxisEfTransaction.ExecuteAsync(db, async ct =>
            {
                await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id, ct);
                await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id, ct);
                await using var progressDb = fixture.CreateContext(); progressDb.Database.SetCommandTimeout(5);
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
                var progress = new ExecutionQueueService(progressDb);
                await progress.HeartbeatByInternalIdAsync(task.Id, worker, TimeSpan.FromMinutes(5), timeout.Token);
                Assert.NotNull(await progress.UpdateOwnedProgressByInternalIdAsync(task.Id, worker, TimeSpan.FromMinutes(5),
                    new(71, 0, 1, "Agenda aplicada todavía sin commit", "agenda"), timeout.Token));
                return true;
            }, isolationLevel: IsolationLevel.Serializable);
            _scheduleOutput.WriteLine($"Agenda {action}, con heartbeat/progreso antes del commit: {elapsed.ElapsedMilliseconds} ms.");
            task = await db.ExecutionQueueItems.SingleAsync(x => x.Id == task.Id);
            await db.Entry(task).ReloadAsync(); Assert.Equal(71, task.ProgressPercent);
            await new ExecutionQueueService(db).CompleteOwnedByInternalIdAsync(task.Id, worker, new(true));
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal(CertificationCampaignStatuses.Cancelled, (await verify.CertificationCampaigns.SingleAsync()).Status);
        Assert.Equal(3, await verify.AccessChangeEntitySnapshots.CountAsync(x => x.AppliedAt != null));
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType == CertificationCampaignQueueJobTypes.Execute
            && x.Status != ExecutionQueueStatuses.Cancelled && x.Status != ExecutionQueueStatuses.Completed));
    }
}
