using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;
using SATAxis.Worker.QueueProcessing;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeCloneKeepsSourceAndReturnsEffectiveDraft()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db, immediate: true);
        await CertificationDraftTestData.AddPermissionAsync(db);
        var version = seed.Campaign.RowVersion.ToArray();
        var audit = PartialUpdateSqlFixture.Audit(db);
        CertificationWorkbenchApplicationService Submit()
        {
            var actor = new Actor(seed.Requester) { ModelSubmissionKey = Guid.NewGuid() };
            return new(new EfApplicationDataSession(db), new AgileGovernanceStore(db), new ExecutionQueueService(db, actor),
                new CertificationScopeResolver(db, new EnterpriseLookupService(db)), new EffectiveAccessCalculationService(db),
                actor, audit, tasks: new AccessChangeTaskApplicationService(db, actor, audit: audit));
        }
        var input = JsonSerializer.SerializeToElement(new
        {
            requestId = Guid.NewGuid(), campaignName = "Versión de ventas", description = "Revisión anual",
            ownerPersonId = seed.Owner.PublicId, scopeDefinition = CertificationDraftTestData.Scope(),
            rowVersion = version, operationReason = "Crear una copia para una nueva revisión"
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var result = await Submit().CloneAsDraftAsync(seed.Campaign.PublicId, input, default);
        Assert.True(result.Status == UseCaseHttpStatus.Created, JsonSerializer.Serialize(result.Value));
        var body = JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.Equal(seed.Campaign.PublicId, body.GetProperty("campaign").GetProperty("sourceCampaignId").GetGuid());
        await using var check = fixture.CreateContext();
        var request = await check.ModelChangeRequests.SingleAsync();
        Assert.Equal(ModelChangeRequestStatuses.Applied, request.Status);
        var clone = await check.CertificationCampaigns.SingleAsync(x => x.Id == request.EntityId);
        Assert.Equal(seed.Campaign.Id, clone.SourceCertificationCampaignId);
        Assert.Equal(clone.RowVersion, body.GetProperty("campaign").GetProperty("rowVersion").GetBytesFromBase64());
        Assert.Equal(version, (await check.CertificationCampaigns.SingleAsync(x => x.Id == seed.Campaign.Id)).RowVersion);
        Assert.False(await check.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        Assert.Single(await check.CertificationCampaignEvents.Where(x => x.Stage == "Cloned").ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeCampaignDraftAndEditRequireIndependentVotes()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        await CertificationDraftTestData.AddPermissionAsync(db);
        db.Add(new ActionGovernancePolicy { Code = "Crear", Name = "Autorizar borrador", EntityType = nameof(CertificationCampaign),
            OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Governed,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = seed.Approver.PublicId }] });
        await db.SaveChangesAsync();
        var audit = PartialUpdateSqlFixture.Audit(db);
        CertificationWorkbenchApplicationService Submit()
        {
            var actor = new Actor(seed.Requester) { ModelSubmissionKey = Guid.NewGuid() };
            return new(new EfApplicationDataSession(db), new AgileGovernanceStore(db), new ExecutionQueueService(db, actor),
                new CertificationScopeResolver(db, new EnterpriseLookupService(db)), new EffectiveAccessCalculationService(db),
                actor, audit, tasks: new AccessChangeTaskApplicationService(db, actor, audit: audit));
        }
        async Task ApproveDraft(Guid id)
        {
            await using var voteDb = fixture.CreateContext();
            var vote = await voteDb.ApprovalWorkflows.AsNoTracking().SingleAsync(x => x.SourceId == id);
            var service = new AccessChangeTaskApplicationService(voteDb, new Actor(seed.Approver),
                audit: PartialUpdateSqlFixture.Audit(voteDb));
            var result = await service.ApproveAsync(id, new("Revisado", vote.PublicId));
            Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(result.Value).ApplicationStatus);
            db.ChangeTracker.Clear();
        }
        var create = JsonSerializer.SerializeToElement(new
        {
            requestId = Guid.NewGuid(), campaignName = "Borrador de ventas", description = "Alcance inicial",
            ownerPersonId = seed.Owner.PublicId, scopeDefinition = CertificationDraftTestData.Scope(), operationReason = "Crear borrador"
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        var submitted = await Submit().SaveDraftAsync(create, default);
        Assert.True(submitted.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(submitted.Value));
        var first = await db.ModelChangeRequests.AsNoTracking().SingleAsync();
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, first.Status);
        Assert.False(await db.CertificationCampaigns.AnyAsync(x => x.Id == first.EntityId));
        Assert.False(await db.CertificationCampaignEvents.AnyAsync(x => x.CertificationCampaignId == first.EntityId));
        Assert.Equal(UseCaseHttpStatus.Ok, (await Submit().SaveDraftAsync(create, default)).Status);
        Assert.Single(await db.ModelChangeRequests.ToListAsync());
        await ApproveDraft(first.PublicId);
        var saved = await db.CertificationCampaigns.AsNoTracking().SingleAsync(x => x.Id == first.EntityId);
        Assert.False(saved.CreationPending);
        Assert.Equal("Borrador de ventas", saved.Name);
        var patch = JsonSerializer.SerializeToElement(new { rowVersion = saved.RowVersion, operationReason = "Ampliar borrador",
            changes = new { campaignName = "Ventas Norte" } });
        var edited = await Submit().PatchDraftAsync(saved.PublicId, patch, default);
        Assert.True(edited.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(edited.Value));
        var second = await db.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.OperationType == ExecutionOperationTypes.UpdateAttributes);
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, second.Status);
        Assert.Equal(saved.Name, (await db.CertificationCampaigns.AsNoTracking().SingleAsync(x => x.Id == saved.Id)).Name);
        var schedule = await Submit().ScheduleDraftAsync(saved.PublicId, JsonSerializer.SerializeToElement(new
            { startAt = DateTimeOffset.UtcNow.AddDays(10), rowVersion = saved.RowVersion, reason = "Programar borrador" }), default);
        Assert.Equal(UseCaseHttpStatus.Conflict, schedule.Status);
        await ApproveDraft(second.PublicId);
        await using var check = fixture.CreateContext();
        var current = await check.CertificationCampaigns.SingleAsync(x => x.Id == saved.Id);
        Assert.Equal("Ventas Norte", current.Name);
        Assert.Equal(saved.Description, current.Description);
        Assert.Equal(CertificationCampaignStatuses.Draft, current.Status);
        Assert.Equal(2, await check.CertificationCampaignEvents.CountAsync(x => x.CertificationCampaignId == current.Id));

        var copy = JsonSerializer.SerializeToElement(new
        {
            requestId = Guid.NewGuid(), campaignName = "Copia explícita de Ventas Norte",
            ownerPersonId = seed.Owner.PublicId, scopeDefinition = CertificationDraftTestData.Scope(),
            rowVersion = current.RowVersion, operationReason = "Revisar una copia del borrador"
        });
        var cloned = await Submit().CloneAsDraftAsync(current.PublicId, copy, default);
        Assert.Equal(UseCaseHttpStatus.Created, cloned.Status);
        var cloneRequest = await check.ModelChangeRequests.AsNoTracking().SingleAsync(x => x.OperationType == ExecutionOperationTypes.Create
            && x.EntityId != first.EntityId);
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, cloneRequest.Status);
        Assert.False(await check.CertificationCampaigns.AnyAsync(x => x.Id == cloneRequest.EntityId));
        Assert.False(await check.CertificationCampaignEvents.AnyAsync(x => x.CertificationCampaignId == cloneRequest.EntityId));
        await ApproveDraft(cloneRequest.PublicId);
        var effectiveCopy = await check.CertificationCampaigns.AsNoTracking().SingleAsync(x => x.Id == cloneRequest.EntityId);
        Assert.Equal(current.Id, effectiveCopy.SourceCertificationCampaignId);
        Assert.Equal(CertificationCampaignStatuses.Draft, effectiveCopy.Status);
        Assert.Equal(current.RowVersion, (await check.CertificationCampaigns.AsNoTracking().SingleAsync(x => x.Id == current.Id)).RowVersion);
        Assert.Single(await check.CertificationCampaignEvents.Where(x => x.CertificationCampaignId == effectiveCopy.Id && x.Stage == "Cloned").ToArrayAsync());
        Assert.False(await check.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
    }
}
