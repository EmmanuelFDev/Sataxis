using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Certification;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class UserNotificationCenterSqlTests
{
    [Fact]
    public async Task CertificationBatchRegistersReasonOnlyForItsPendingTasksAndResolvesTheirNotifications()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var users = await UsersAsync(db);
        var requester = new SysUser { Username = "solicitante", Email = "solicitante@example.invalid", IsActive = true };
        var remediator = new SysUser { Username = "remediador", Email = "remediador@example.invalid", IsActive = true };
        var remediationRole = new SysRole { Code = SysRoleCodes.Remediator, Name = "Remediador", IsActive = true };
        var levels = new List<ApprovalLevelDefinition> { new() { UserId = users[1].PublicId } };
        var policy = new AccessGovernancePolicy
        {
            Code = "MOTIVO-LOTE", Name = "Aprobación de acceso", Status = "Active",
            RequiredApprovalCount = 1, ApprovalLevels = levels
        };
        var campaign = new CertificationCampaign { Code = "MOTIVO-LOTE", Name = "Certificación de prueba" };
        db.AddRange(requester, remediator, remediationRole, policy, campaign);
        await db.SaveChangesAsync();
        db.SysUserRoles.Add(new() { SysUserId = remediator.Id, SysRoleId = remediationRole.Id });
        var runs = new[] { "RUN-MOTIVO-1", "RUN-MOTIVO-2" }.Select(number => new CertificationCampaignRun
        {
            CertificationCampaignId = campaign.Id, RunNumber = number, Status = CertificationCampaignRunStatuses.PendingVerification
        }).ToArray();
        db.AddRange(runs);
        await db.SaveChangesAsync();
        var items = runs.Select(run => new CertificationItem
        {
            CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id, SequenceNumber = 1
        }).ToArray();
        db.AddRange(items);
        await db.SaveChangesAsync();
        var tasks = items.Select((item, index) => new AccessRemediationTask
        {
            TaskNumber = $"MOTIVO-{index}", CertificationCampaignId = campaign.Id, CertificationItemId = item.Id,
            Status = AccessRemediationStatuses.PendingApproval, GovernancePolicyIds = policy.PublicId.ToString(),
            RequiredApprovalCount = 1, RequiresJustification = true, ApprovalLevelsForNewWorkflow = levels,
            CreatedBySysUserId = requester.Id, ResponsibleSysUserId = index == 0 ? users[0].Id : null
        }).ToArray();
        db.AddRange(tasks);
        await db.SaveChangesAsync();

        var sourceId = tasks[0].PublicId;
        var notice = await db.UserNotifications.Include(x => x.Occurrence)
            .SingleAsync(x => x.Occurrence.SourceId == sourceId && x.Occurrence.Kind == "AccessReasonPending");
        Assert.Equal(users[0].Id, notice.RecipientSysUserId);
        Assert.Equal("Responsable de la remediación", notice.ReceiptReason);
        var center = Center(db, users[0]);
        var pending = await center.DetailAsync(notice.PublicId, default);
        Assert.True(pending!.Notification.RequiresAction);
        Assert.False(pending.Notification.CanApprove);
        Assert.Equal(Convert.ToBase64String(tasks[0].RowVersion), pending.AccessReasonTaskRowVersion);
        Assert.Null(await Center(db, users[1]).DetailAsync(notice.PublicId, default));
        Assert.Equal(1, (await center.SummaryAsync(default)).ActionRequiredCount);
        var fallback = await db.UserNotifications.Include(x => x.Occurrence)
            .SingleAsync(x => x.Occurrence.SourceId == tasks[1].PublicId && x.Occurrence.Kind == "AccessReasonPending");
        Assert.Equal(remediator.Id, fallback.RecipientSysUserId);
        Assert.Equal("Remediación de accesos", fallback.ReceiptReason);
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());

        var actor = new Actor(users[0]);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var queue = new ExecutionQueueService(db, actor);
        var remediation = new AccessRemediationTaskService(db, audit, null!, actor);
        var certification = new CertificationCampaignApplicationService(db, null!, audit, null!, remediation, actor);
        var plan = (await certification.PreviewRemediationBatchAsync(runs[0].PublicId))!;
        Assert.Equal(1, plan.TaskCount);
        Assert.Equal(1, plan.PendingReasonCount);
        Assert.True(plan.RequiredByApproval);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await certification.RequestRemediateRunAsync(runs[0].PublicId,
            new("Motivo fuera de versión", "versión anterior"), queue)).Status);
        Assert.Equal(UseCaseHttpStatus.BadRequest, (await certification.RequestRemediateRunAsync(runs[0].PublicId,
            new("", plan.Version), queue)).Status);
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());

        var accepted = await certification.RequestRemediateRunAsync(runs[0].PublicId, new("Motivo del lote", plan.Version), queue);
        Assert.Equal(UseCaseHttpStatus.Accepted, accepted.Status);
        db.ChangeTracker.Clear();
        var saved = await db.AccessRemediationTasks.OrderBy(x => x.TaskNumber).ToArrayAsync();
        Assert.Equal("Motivo del lote", saved[0].Justification);
        Assert.Equal(AccessRemediationStatuses.PendingApproval, saved[0].Status);
        Assert.Equal(AccessRemediationStatuses.Created, saved[1].Status);
        Assert.Empty(saved[1].Justification);
        var context = OperationReasonContextStorage.Read(saved[0].OperationReasonContextJson)!;
        Assert.Equal(users[0].PublicId, context.AuthorUserId);
        var workflow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(sourceId, workflow.SourceId);
        Assert.Equal(requester.Id, workflow.RequesterSysUserId);
        var job = await db.ExecutionQueueItems.SingleAsync(x => x.JobType == CertificationCampaignQueueJobTypes.RemediateRun);
        using var payload = JsonDocument.Parse(job.PayloadJson);
        Assert.Equal(sourceId, Assert.Single(payload.RootElement.GetProperty("taskIds").EnumerateArray()).GetGuid());
        var result = await certification.RemediateRunAsync(runs[0].PublicId, "Prueba", queue: queue,
            originId: job.Id, taskIds: [sourceId]);
        Assert.Equal(1, result.PendingApproval);
        Assert.Equal(0, result.Queued);
        Assert.Equal(0, result.Failed);
        var resolved = await center.DetailAsync(notice.PublicId, default);
        Assert.Equal("ReasonProvided", resolved!.Notification.State!.Code);
        Assert.False(resolved.Notification.RequiresAction);
        Assert.Null(resolved.AccessReasonTaskRowVersion);
        var approval = await db.UserNotifications.Include(x => x.Occurrence)
            .SingleAsync(x => x.Occurrence.Kind == "ApprovalPending");
        Assert.Equal(users[1].Id, approval.RecipientSysUserId);
    }
}
