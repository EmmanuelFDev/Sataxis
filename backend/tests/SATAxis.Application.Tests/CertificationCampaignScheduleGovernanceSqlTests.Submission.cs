using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Auth;
using SATAxis.Application.Certification;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class CertificationCampaignScheduleGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task CustomRoleCanRunOrScheduleNewCampaignsWithAnotherResponsiblePerson()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db, immediate: true);
        var requesterPerson = new Person
        {
            EmployeeNumber = "SOLICITANTE-R1", FirstName = "Juan", LastName = "Ejemplo", CompanyId = seed.Owner.CompanyId
        };
        var role = new SysRole { Code = "R1", Name = "Responsable de campañas", IsActive = true };
        db.AddRange(requesterPerson, role);
        await db.SaveChangesAsync();
        var requester = new SysUser { Username = "solicitante-r1", PersonId = requesterPerson.Id, IsActive = true };
        db.Add(requester);
        await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = requester.Id, SysRoleId = role.Id });
        foreach (var permission in new[] { CertificationCampaignPermissions.Read, CertificationCampaignPermissions.RunManually,
                     CertificationCampaignPermissions.Schedule, CertificationCampaignPermissions.Create })
            db.Add(new SysRoleResourcePermission { SysRoleId = role.Id, PermissionKey = permission });
        await db.SaveChangesAsync();
        var actor = new Actor(requester, ["R1"]);
        var service = new CertificationWorkbenchApplicationService(
            new EfApplicationDataSession(db), new AgileGovernanceStore(db), new ExecutionQueueService(db, actor),
            new CertificationScopeResolver(db, null!), new EffectiveAccessCalculationService(db), actor,
            PartialUpdateSqlFixture.Audit(db), tasks: new AccessChangeTaskApplicationService(db, actor),
            permissions: new ResourcePermissionEvaluator(db, actor));

        Assert.Equal(UseCaseHttpStatus.Forbidden,
            (await service.ScheduleDraftAsync(seed.Campaign.PublicId, InitialRecurrenceRequest(seed.Campaign, 5), default)).Status);

        foreach (var mode in new[] { "RunNow", "ScheduleOnce", "Recurring" })
        {
            var input = JsonSerializer.SerializeToNode(new
            {
                requestId = Guid.NewGuid(),
                campaignName = "Campaña delegada " + mode,
                ownerPersonId = seed.Owner.PublicId,
                scopeType = "Person",
                primaryScopeType = "Person",
                personIds = new[] { seed.Owner.PublicId },
                executionMode = mode,
                reason = "Certificar los accesos de la Empresa"
            })!.AsObject();
            if (mode == "ScheduleOnce")
                input["startAt"] = JsonSerializer.SerializeToNode(DateTimeOffset.UtcNow.AddDays(5));
            if (mode == "Recurring")
            {
                foreach (var field in InitialRecurrenceRequest(seed.Campaign, 5).EnumerateObject())
                {
                    if (field.Name.StartsWith("recurrence", StringComparison.Ordinal))
                        input[field.Name] = JsonNode.Parse(field.Value.GetRawText());
                }
            }

            var payload = JsonSerializer.SerializeToElement(input);
            var result = mode == "RunNow" ? await service.RunAsync(payload, default) : await service.ScheduleAsync(payload, default);
            Assert.True(result.Status == UseCaseHttpStatus.Accepted, JsonSerializer.Serialize(result.Value));
            var response = JsonSerializer.SerializeToElement(result.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var campaignId = response.GetProperty("campaign").GetProperty("id").GetGuid();
            var campaign = await db.CertificationCampaigns.SingleAsync(item => item.PublicId == campaignId);
            Assert.Equal(seed.Owner.Id, campaign.OwnerPersonId);
            var activationTask = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => item.EntityId == campaign.Id
                && item.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle);
            Assert.Equal(requester.Id, activationTask.RequestedBySysUserId);
            await CompleteSetupScheduleAsync(db, campaign);
            Assert.Equal(seed.Owner.Id, campaign.OwnerPersonId);
            Assert.Equal(CertificationCampaignStatuses.Scheduled, campaign.Status);
            if (mode == "Recurring")
            {
                Assert.Equal(CertificationCampaignRecurrenceStatuses.Active, campaign.RecurrenceStatus);
                continue;
            }

            var job = await db.ExecutionQueueItems.AsNoTracking().SingleAsync(item => item.EntityId == campaign.Id
                && item.JobType == CertificationCampaignQueueJobTypes.Execute);
            Assert.Equal(requester.Id, job.RequestedBySysUserId);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task DirectModelChangeRunDraftValidatesTheVersionAndRequiresOnlyTheRunVote()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db);
        var service = Service(db, seed.Requester);
        db.Add(new ActionGovernancePolicy { Code = "CREAR", Name = "Crear Campaña", EntityType = nameof(CertificationCampaign),
            OperationType = ExecutionOperationTypes.Create, Status = GovernancePolicyStatuses.Active,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = seed.Approver.PublicId }] });
        await db.SaveChangesAsync();
        const string reason = "Ejecutar la campaña revisada";
        var id = seed.Campaign.PublicId;
        Assert.Equal(UseCaseHttpStatus.Conflict, (await service.RunDraftAsync(id, new byte[8], reason, default)).Status);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        var response = await service.RunDraftAsync(id, seed.Campaign.RowVersion, reason, default);
        Assert.True(response.Status == UseCaseHttpStatus.Accepted, JsonSerializer.Serialize(response.Value));
        var task = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle);
        Assert.Equal(ExecutionOperationTypes.RunManually, task.OperationType);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId);
        Assert.EndsWith(ExecutionOperationTypes.RunManually, flow.OperationType, StringComparison.Ordinal);
        Assert.Equal(CertificationCampaignStatuses.Draft, seed.Campaign.Status);
        Assert.Empty(await db.ModelChangeRequests.ToArrayAsync());
    }

    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveConnector")]
    public async Task InitialRunAndScheduleReserveInertCampaignsAndReplayTheirOriginalReceiptsWithoutDuplicatingExecution(bool fromSource)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db); var service = Service(db, seed.Requester);
        db.Add(new ActionGovernancePolicy { Code = "CREAR", Name = "Crear Campaña", EntityType = nameof(CertificationCampaign),
            OperationType = ExecutionOperationTypes.Create, Status = GovernancePolicyStatuses.Active,
            RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = seed.Approver.PublicId }] });
        await db.SaveChangesAsync();
        foreach (var runNow in new[] { true, false })
        {
            var definition = JsonSerializer.SerializeToNode(new { requestId = Guid.NewGuid(), campaignName = runNow ? "Ejecutar nueva" : "Programar nueva",
                description = "Definición original", ownerPersonId = seed.Owner.PublicId, scopeType = "Person", primaryScopeType = "Person",
                personIds = new[] { seed.Owner.PublicId }, startAt = runNow ? (DateTimeOffset?)null : DateTimeOffset.UtcNow.AddDays(5),
                reason = "Crear campaña y programar ejecución de prueba" })!.AsObject();
            if (fromSource)
            {
                definition["sourceCampaignId"] = seed.Campaign.PublicId;
                definition["rowVersion"] = Convert.ToBase64String(seed.Campaign.RowVersion);
            }
            var payload = JsonSerializer.SerializeToElement(definition);
            var response = runNow ? await service.RunAsync(payload, default) : await service.ScheduleAsync(payload, default);
            Assert.Equal(UseCaseHttpStatus.Accepted, response.Status);
            var campaignId = JsonSerializer.SerializeToElement(response.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("campaign").GetProperty("id").GetGuid();
            var campaign = await db.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId);
            if (fromSource)
            {
                Assert.Equal(seed.Campaign.Id, campaign.SourceCertificationCampaignId);
                Assert.Equal(seed.Campaign.VersionNumber + 1, campaign.VersionNumber);
            }
            else Assert.Null(campaign.SourceCertificationCampaignId);
            Assert.Equal(CertificationCampaignStatuses.Draft, campaign.Status); Assert.Null(campaign.StartDate);
            var task = await db.ExecutionQueueItems.SingleAsync(x => x.EntityId == campaign.Id);
            var only = Assert.Single(await db.ApprovalWorkflows.Where(x => x.SourceId == task.PublicId).ToArrayAsync());
            Assert.EndsWith(runNow ? ExecutionOperationTypes.RunManually : ExecutionOperationTypes.Schedule,
                only.OperationType, StringComparison.Ordinal);
            Assert.Empty(await db.ModelChangeRequests.ToArrayAsync());
            Assert.Empty(await db.ExecutionQueueItems.Where(x => x.EntityId == campaign.Id && x.JobType == CertificationCampaignQueueJobTypes.Execute).ToArrayAsync());
            var repeated = runNow ? await service.RunAsync(payload, default) : await service.ScheduleAsync(payload, default);
            Assert.Equal(task.PublicId, JsonSerializer.SerializeToElement(repeated.Value, new JsonSerializerOptions(JsonSerializerDefaults.Web)).GetProperty("governedTask").GetProperty("id").GetGuid());
            await ApproveAsync(db, seed.Approver, task); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
            var failed = new CallbackAudit(async action =>
            {
                if (action != (runNow ? "CertificationCampaignStarted" : "CertificationCampaignScheduled")) return;
                await WriteHeartbeatAsync(db, task.Id); throw new InvalidOperationException("Fallo simulado tras crear la ejecución.");
            });
            await Assert.ThrowsAsync<InvalidOperationException>(() => Service(db, null, failed).ApplyScheduleByInternalTaskIdAsync(task.Id));
            await using (var verify = fixture.CreateContext())
            {
                Assert.Equal(CertificationCampaignStatuses.Draft, (await verify.CertificationCampaigns.SingleAsync(x => x.PublicId == campaignId)).Status);
                Assert.Empty(await verify.ExecutionQueueItems.Where(x => x.EntityId == campaign.Id && x.JobType == CertificationCampaignQueueJobTypes.Execute).ToArrayAsync());
            }
            await Service(db, null).ApplyScheduleByInternalTaskIdAsync(task.Id);
            var again = runNow ? await service.RunAsync(payload, default) : await service.ScheduleAsync(payload, default);
            Assert.Equal(UseCaseHttpStatus.Accepted, again.Status);
            await using var final = fixture.CreateContext();
            Assert.Single(await final.ExecutionQueueItems.Where(x => x.EntityId == campaign.Id && x.JobType == CertificationCampaignQueueJobTypes.Execute).ToArrayAsync());
        }
    }
}
