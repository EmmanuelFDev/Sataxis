using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationRunPublicationSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task WorkbenchShowsOnlyEffectiveNextCertificationExecutions()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var first = DateTimeOffset.UtcNow.AddDays(3);
        var next = first.AddDays(7);
        var once = new CertificationCampaign { Code = "ONCE", Name = "Única", Status = CertificationCampaignStatuses.Scheduled,
            Schedule = "Once", ScopeJson = """{"executionMode":"ScheduleOnce"}""", StartDate = first };
        var draft = new CertificationCampaign { Code = "DRAFT", Name = "Propuesta", Status = CertificationCampaignStatuses.Draft,
            ScopeJson = """{"executionMode":"ScheduleOnce"}""", StartDate = first };
        var recurring = new CertificationCampaign { Code = "REC", Name = "Recurrente", Status = CertificationCampaignStatuses.Running,
            ScopeJson = """{"executionMode":"Recurring"}""", RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Active,
            NextOccurrenceAt = next };
        var immediate = new CertificationCampaign { Code = "NOW", Name = "Inmediata", Status = CertificationCampaignStatuses.Running,
            ScopeJson = """{"executionMode":"RunNow"}""", StartDate = first };
        db.AddRange(once, draft, recurring, immediate);
        await db.SaveChangesAsync();
        var job = new ExecutionQueueItem { EntityType = nameof(CertificationCampaign), EntityId = once.Id,
            JobType = CertificationCampaignQueueJobTypes.Execute, Status = ExecutionQueueStatuses.Scheduled, AvailableAt = first };
        db.Add(job);
        await db.SaveChangesAsync();

        var workbench = CreateControlWorkbench(db);
        async Task<Dictionary<string, DateTimeOffset?>> ReadAsync()
        {
            var response = await workbench.GetCampaignsAsync(CancellationToken.None);
            Assert.Equal(UseCaseHttpStatus.Ok, response.Status);
            return JsonSerializer.SerializeToElement(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web))
                .EnumerateArray().ToDictionary(row => row.GetProperty("code").GetString()!, row =>
                {
                    var value = row.GetProperty("nextExecutionAt");
                    return value.ValueKind == JsonValueKind.Null ? (DateTimeOffset?)null : value.GetDateTimeOffset();
                });
        }

        var initial = await ReadAsync();
        Assert.Equal(first, initial[once.Code]);
        Assert.Equal(next, initial[recurring.Code]);
        Assert.Null(initial[draft.Code]);
        Assert.Null(initial[immediate.Code]);

        job.AvailableAt = next.AddDays(1);
        recurring.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Paused;
        await db.SaveChangesAsync();
        var rescheduled = await ReadAsync();
        Assert.Equal(job.AvailableAt, rescheduled[once.Code]);
        Assert.Null(rescheduled[recurring.Code]);

        job.Status = ExecutionQueueStatuses.Running;
        job.StartedAt = DateTimeOffset.UtcNow;
        recurring.RecurrenceStatus = CertificationCampaignRecurrenceStatuses.Active;
        await db.SaveChangesAsync();
        var resumed = await ReadAsync();
        Assert.Null(resumed[once.Code]);
        Assert.Equal(next, resumed[recurring.Code]);

        job.Status = ExecutionQueueStatuses.Cancelled;
        recurring.NextOccurrenceAt = null;
        await db.SaveChangesAsync();
        var ended = await ReadAsync();
        Assert.Null(ended[once.Code]);
        Assert.Null(ended[recurring.Code]);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task GovernedDeletionPreservesPublishedHistoryAndVerificationButBlocksNewExecutions()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = (await SeedCampaignsAsync(fixture, recurring: false, count: 1))[0];
        await using var db = fixture.CreateContext();
        var currentUser = PartialUpdateSqlFixture.CurrentUser();
        var service = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(),
            PartialUpdateSqlFixture.Audit(db), new EmptyCapture(), null!, currentUser,
            tasks: new AccessChangeTaskApplicationService(db, currentUser));
        var result = await service.ExecuteAsync(campaignId, "Manual");
        var campaign = await db.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId);
        var run = await db.CertificationCampaignRuns.SingleAsync(x => x.PublicId == result.Run.Id);
        var scope = run.ScopeSnapshotJson;
        var evidence = run.EvidenceSourcesJson;
        var package = JsonSerializer.Serialize(await db.CertificationEvidencePackages.AsNoTracking()
            .SingleAsync(x => x.CertificationCampaignRunId == run.Id));

        Assert.Equal(UseCaseHttpStatus.Created, (await service.DeleteCampaignAsync(campaignId)).Status);
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(CertificationCampaign)
            && x.EntityId == campaign.Id && x.OperationType == ExecutionOperationTypes.Delete);
        task.Status = ExecutionQueueStatuses.Running;
        await db.SaveChangesAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await service.ApplyDeleteCampaignByInternalIdAsync(campaign.Id, task.Id)).Status);
        db.ChangeTracker.Clear();

        Assert.Empty(await service.ListOperationalAsync());
        Assert.True(Assert.Single((await service.ListRunsAsync()).Items).CampaignDeleted);
        Assert.True((await service.GetRunAsync(run.PublicId))!.Run.CampaignDeleted);
        Assert.True((await service.GetLatestRunForCampaignAsync(campaignId))!.CampaignDeleted);
        Assert.Equal(scope, (await db.CertificationCampaignRuns.SingleAsync(x => x.Id == run.Id)).ScopeSnapshotJson);
        Assert.Equal(evidence, (await db.CertificationCampaignRuns.SingleAsync(x => x.Id == run.Id)).EvidenceSourcesJson);
        Assert.Equal(package, JsonSerializer.Serialize(await db.CertificationEvidencePackages.AsNoTracking()
            .SingleAsync(x => x.CertificationCampaignRunId == run.Id)));
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.ExecuteAsync(campaignId, "Manual"));

        var user = await db.SysUsers.SingleAsync(x => x.Username == "publication-owner");
        var workbench = new CertificationWorkbenchApplicationService(new EfApplicationDataSession(db), null!, null!, null!,
            new EffectiveAccessCalculationService(db), new Verifier(user.PublicId), PartialUpdateSqlFixture.Audit(db));
        var persistedRun = await db.CertificationCampaignRuns.AsNoTracking().SingleAsync(x => x.Id == run.Id);
        var verified = await workbench.VerifyRunAsync(run.PublicId, JsonSerializer.SerializeToElement(new
        {
            comment = "Verificación conservada tras eliminar la definición",
            rowVersion = Convert.ToBase64String(persistedRun.RowVersion)
        }), CancellationToken.None);
        Assert.Equal(UseCaseHttpStatus.Ok, verified.Status);
        Assert.Equal(CertificationCampaignRunStatuses.Verified,
            (await db.CertificationCampaignRuns.AsNoTracking().SingleAsync(x => x.Id == run.Id)).Status);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemediationQueueReferencesItsRunAndBlocksCampaignDeletion()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var campaignId = (await SeedCampaignsAsync(fixture, recurring: false, count: 1))[0];
        await using var db = fixture.CreateContext();
        var currentUser = PartialUpdateSqlFixture.CurrentUser();
        var service = new CertificationCampaignApplicationService(db, new CertificationEvaluationEngine(),
            PartialUpdateSqlFixture.Audit(db), new EmptyCapture(), null!, currentUser,
            tasks: new AccessChangeTaskApplicationService(db, currentUser));
        var result = await service.ExecuteAsync(campaignId, "Manual");
        var run = await db.CertificationCampaignRuns.SingleAsync(x => x.PublicId == result.Run.Id);
        var queue = new ExecutionQueueService(db, currentUser);
        var queued = await queue.EnqueueAsync(new EnqueueExecutionRequest(
            JobType: CertificationCampaignQueueJobTypes.RemediateRun,
            QueueName: ExecutionQueueNames.Certification,
            PayloadJson: JsonSerializer.Serialize(new { runId = run.PublicId }),
            EntityType: nameof(CertificationCampaignRun)));

        Assert.Equal(run.Id, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == queued.Id)).EntityId);
        Assert.False(Assert.Single(await service.ListOperationalAsync()).CanDelete);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.DeleteCampaignAsync(campaignId)).Status);
        var workbench = CreateControlWorkbench(db);
        var list = await workbench.GetCampaignsAsync(CancellationToken.None);
        var row = Assert.Single(JsonSerializer.SerializeToElement(list.Value,
            new JsonSerializerOptions(JsonSerializerDefaults.Web)).EnumerateArray());
        Assert.False(row.GetProperty("canDelete").GetBoolean());
    }
}
