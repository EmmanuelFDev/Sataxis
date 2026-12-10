using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Auth;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerTheory, InlineData(false), InlineData(true), Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeUserCreationDoesNotGrantRolesOrDiscloseCredentialsBeforeApproval(bool internalUser)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, _) = await SeedAsync(db);
        db.Add(new ActionGovernancePolicy
        {
            Code = "ALTA_USUARIO", Name = "Alta de Usuario", EntityType = nameof(SysUser),
            OperationType = ExecutionOperationTypes.Create, ExecutionMode = ActionExecutionModes.Governed,
            Status = GovernancePolicyStatuses.Active, RequiredApprovalCount = 1, ApprovalLevels = [new() { UserId = approver.PublicId }]
        });
        await db.SaveChangesAsync();
        var actor = new Actor(requester);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var hasher = new Pbkdf2PasswordHasher();
        var password = internalUser ? $"Prueba-P200!{Guid.NewGuid():N}" : null;
        var service = new SysUserSecurityAssignmentService(new EfApplicationDataSession(db), audit, hasher,
            actor, new AccessChangeTaskApplicationService(db, actor, audit: audit));
        var result = await service.SaveLocalUserAsync(null,
            new("udirecto", "udirecto@example.invalid", "Usuario directo",
                internalUser ? SysUserTypes.Internal : SysUserTypes.ExternalAd, true, null, password, password)
            { OperationReason = TestOperationReason, SysGroupIds = [group.PublicId], SysRoleIds = [first.PublicId] },
            null, true, Guid.NewGuid(), default);
        Assert.True(result.Status == OperationStatus.Success, result.Error);
        var task = result.Value!.GovernedTask!;
        Assert.Equal("PendingApproval", task.ApplicationStatus);
        var user = await db.SysUsers.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.PublicId == result.Value.Id);
        Assert.True(user.CreationPending);
        Assert.False(user.IsActive);
        Assert.False(await db.SysUserGroups.AnyAsync(x => x.SysUserId == user.Id));
        Assert.False(await db.SysUserRoles.AnyAsync(x => x.SysUserId == user.Id));
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver), audit: audit);
        var flow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.Id);
        var noticeId = await db.UserNotifications.Where(x => x.RecipientSysUserId == approver.Id
            && x.Occurrence.SourceId == task.Id && x.Occurrence.Kind == "ApprovalPending").Select(x => x.PublicId).SingleAsync();
        var center = new UserNotificationCenterService(db, new Actor(approver), audit);
        var detail = await center.DetailAsync(noticeId, default);
        Assert.NotNull(detail);
        Assert.Equal("Model", detail.Notification.SourceType);
        Assert.Equal(task.Id, detail.Notification.SourceId);
        Assert.True(detail.Notification.CanApprove);
        Assert.True(detail.Notification.CanReject);
        if (password is not null)
        {
            Assert.True(hasher.VerifyPassword(password, user.PasswordHash));
            var pending = await db.ModelChangeRequests.AsNoTracking().Include(x => x.Snapshot).SingleAsync();
            AssertPrivate(JsonSerializer.Serialize(new { result.Value, detail, pending.PayloadJson,
                pending.Snapshot.BeforeJson, pending.Snapshot.AfterJson, pending.Snapshot.ApplicationCheckpointJson }));
        }
        var entities = new Dictionary<long, Guid> { [user.Id] = user.PublicId };
        var current = await GovernedOperationSummaryQuery.LatestByEntityAsync(db, nameof(SysUser), entities);
        Assert.Equal(task.Id, Assert.Single(current[user.Id]).TaskId);
        Assert.True(current[user.Id][0].BlocksEntityOperations);
        Assert.Null(await new UserNotificationCenterService(db, actor, audit).DetailAsync(noticeId, default));
        var response = await decisions.ApproveAsync(task.Id, new("Revisado", flow.PublicId));
        var historical = await center.DetailAsync(noticeId, default);
        Assert.NotNull(historical);
        Assert.False(historical.Notification.CanApprove);
        Assert.Equal("Approved", historical.Notification.State?.Code);
        Assert.Equal("Applied", Assert.IsType<AccessChangeTaskDto>(response.Value).ApplicationStatus);
        await using var verify = fixture.CreateContext();
        Assert.True(await verify.SysUsers.AnyAsync(x => x.Id == user.Id && x.IsActive && !x.CreationPending));
        Assert.True(await verify.SysUserGroups.AnyAsync(x => x.SysUserId == user.Id && x.SysGroupId == group.Id));
        Assert.True(await verify.SysUserRoles.AnyAsync(x => x.SysUserId == user.Id && x.SysRoleId == first.Id));
        var snapshot = await verify.ModelChangeSnapshots.SingleAsync();
        Assert.Null(snapshot.ApplicationCheckpointJson);
        Assert.Empty(await GovernedOperationSummaryQuery.LatestByEntityAsync(verify, nameof(SysUser), entities));
        await verify.Database.OpenConnectionAsync();
        var page = await GovernedOperationSummaryQuery.HistoryPageAsync(verify, nameof(SysUser), entities, [user.Id], null,
            false, new(1, 1), default);
        Assert.False(page.HasActiveWork);
        Assert.Equal(1, page.Total);
        Assert.Equal(task.Id, Assert.Single(page.Items).TaskId);
        Assert.True(page.Items[0].Applied);
        Assert.False(await verify.ExecutionQueueItems.AnyAsync(x => x.JobType != ExecutionQueueTypes.Notification));
        if (password is not null)
        {
            var appliedUser = await verify.SysUsers.AsNoTracking().SingleAsync(x => x.Id == user.Id);
            Assert.True(hasher.VerifyPassword(password, appliedUser.PasswordHash));
            var logs = await verify.AuditLogs.AsNoTracking().ToArrayAsync();
            AssertPrivate(JsonSerializer.Serialize(new { response.Value, historical, page, snapshot.EffectiveJson, logs }));
        }

        void AssertPrivate(string json)
        {
            Assert.DoesNotContain(password!, json, StringComparison.Ordinal);
            Assert.DoesNotContain(user.PasswordHash, json, StringComparison.Ordinal);
            Assert.DoesNotContain("passwordHash", json, StringComparison.OrdinalIgnoreCase);
        }
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeSecurityAppliesAtSaveWithoutDispatchAndRetainsMemberships()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, _) = await SeedAsync(db);
        await AssignmentPoliciesAsync(db, approver, immediate: true);
        var service = Service(db, requester);
        var created = await service.SaveLocalGroupAsync(null,
            new("VENTAS", "Ventas Norte", "", SysGroupSources.Internal, "", true)
            { SysUserIds = [requester.PublicId], SysRoleIds = [first.PublicId], OperationReason = TestOperationReason },
            null, Guid.NewGuid(), default);
        Assert.True(created.Status == OperationStatus.Success, created.Error);
        Assert.False(created.Value!.CreationPending);
        Assert.Equal(ModelChangeRequestStatuses.Applied, created.Value.GovernedTask!.ApplicationStatus);
        Assert.Null(created.Value.GovernedTask.WorkerJobId);
        Assert.Equal([requester.PublicId], created.Value.SysUserIds);
        Assert.Equal([first.PublicId], created.Value.SysRoleIds);
        var role = await service.SaveLocalRoleAsync(null, new("VENTAS_ROL", "Responsable de Ventas", "", "{}", true)
            { SysUserIds = [approver.PublicId], SysGroupIds = [group.PublicId, created.Value.Id], OperationReason = TestOperationReason },
            null, Guid.NewGuid(), default);
        Assert.True(role.Status == OperationStatus.Success, role.Error);
        Assert.Equal(ModelChangeRequestStatuses.Applied, role.Value!.GovernedTask!.ApplicationStatus);
        Assert.Equal([approver.PublicId], role.Value.SysUserIds);
        Assert.Equal(2, role.Value.SysGroupIds.Count);
        Assert.Contains((await service.GetGroupAsync(created.Value.Id))!.SysRoleIds, x => x == role.Value.Id);
        await using var verify = fixture.CreateContext();
        Assert.Empty(await verify.ExecutionQueueItems.Where(x => x.JobType != ExecutionQueueTypes.Notification).ToListAsync());
        Assert.Empty(await verify.ApprovalWorkflows.ToListAsync());
        Assert.Equal(2, await verify.ModelChangeRequests.CountAsync(x => x.AppliedAt != null && x.ExecutionQueueItemId == null));
        Assert.Equal(2, await verify.ModelChangeAttempts.CountAsync(x => x.Result == "Applied"));
        Assert.Equal(2, await verify.ModelChangeSnapshots.CountAsync(x => x.BeforeJson == "{}" && x.EffectiveJson != null));
        var history = new AccessChangeTaskApplicationService(verify, new Actor(requester));
        var groupId = created.Value.GovernedTask.Id;
        var detail = await history.GetByIdAsync(groupId);
        Assert.Equal("Api", detail!.Executor);
        Assert.Contains("Ventas Norte", detail.Snapshot!.AfterJson);
        Assert.DoesNotContain("modelDefinitionJson", detail.PayloadJson);
        foreach (var order in new[] { "createdAt", "identity", "status", "startedAt", "finishedAt" })
        {
            var page = await history.ListAsync(1, 1, null, "Completed", sortBy: order);
            var next = await history.ListAsync(2, 1, null, "Completed", sortBy: order);
            Assert.Equal(2, page.Total);
            Assert.Equal(0, page.Totals.PendingApproval);
            Assert.NotEqual(Assert.Single(page.Items).Id, Assert.Single(next.Items).Id);
        }
        Assert.Equal(groupId, Assert.Single((await history.ListAsync(1, 10, groupId.ToString(), null)).Items).Id);
        Assert.Equal(groupId, Assert.Single((await history.ListAsync(1, 10, "Ventas Norte", "Applied", nameof(SysGroup))).Items).Id);
        Assert.Empty((await history.ListAsync(1, 10, null, "PendingExecution")).Items);
        foreach (var id in new[] { created.Value.GovernedTask.Id, role.Value.GovernedTask.Id })
            Assert.Single(await verify.NotificationOccurrences.Where(x => x.EventKey == CatalogModelNotice.Key(id)).ToListAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeGroupKeepsThreeFlowsAndRollsBackBeforeRetry()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, second) = await SeedAsync(db);
        var service = Service(db, requester);
        var roles = (await service.GetGroupRolesAsync(group.PublicId)).Value!;
        var change = GroupRequest((await service.GetGroupAsync(group.PublicId))!, "Ventas Norte", false,
            [second.PublicId], roles.CollectionVersion);
        var saved = await service.SaveGroupModelAsync(group.PublicId, change.ToSaveRequest(), change,
            default, localSubmissionKey: Guid.NewGuid());
        Assert.True(saved.Status == OperationStatus.Success, saved.Error);
        var request = await db.ModelChangeRequests.Include(x => x.Snapshot).SingleAsync();
        Assert.Equal(request.PublicId, saved.Value!.GovernedTask!.Id);
        Assert.Null(saved.Value.GovernedTask.WorkerJobId);
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, request.Status);
        Assert.Empty(await db.ExecutionQueueItems.Where(x => x.JobType != ExecutionQueueTypes.Notification).ToListAsync());
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == request.PublicId).OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(3, flows.Count);
        var requirements = ModelChangeApprovalRequirements.Read(request.PayloadJson);
        Assert.Equal(3, requirements.Count);
        foreach (var requirement in requirements)
        {
            var policyId = Assert.IsType<Guid>(requirement.PolicyId);
            var locks = await ApprovalContinuityPersistence.ReadStructureLocksAsync(db, policyId, false, default);
            Assert.Contains(locks, x => x.RequestId == request.PublicId && x.Operation == requirement.OperationType);
        }
        Assert.Single(flows.Select(x => x.ReportCycleId).Distinct());
        Assert.All(flows, flow => Assert.Equal(ModelChangeApprovalGate.RequestSource, flow.SourceType));
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver));
        for (var i = 0; i < flows.Count; i++)
        {
            request = await decisions.DecideLocalAsync(request.PublicId, new("Revisado", flows[i].PublicId), true, default);
            Assert.Equal(i == 2 ? ModelChangeRequestStatuses.Accepted : ModelChangeRequestStatuses.PendingApproval, request.Status);
            await using var verify = fixture.CreateContext();
            Assert.Equal("Grupo original", (await verify.SysGroups.SingleAsync(x => x.Id == group.Id)).Name);
            Assert.Equal(first.Id, (await verify.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
        }

        var version = request.RowVersion.ToArray();
        var failed = await LocalModelChangeApplication.ApplyAsync(db, request.PublicId, version, approver.Id, false,
            async (_, ct) =>
            {
                var current = await db.SysGroups.SingleAsync(x => x.Id == group.Id, ct);
                current.Name = "No debe persistirse";
                await db.SaveChangesAsync(ct);
                throw new InvalidOperationException("Detalle confidencial del fallo de prueba");
            }, default);
        Assert.Equal(ModelChangeRequestStatuses.Failed, failed.Status);
        Assert.Equal(ModelChangeApprovalStatuses.Approved, failed.ApprovalStatus);
        Assert.Equal("Grupo original", (await db.SysGroups.AsNoTracking().SingleAsync(x => x.Id == group.Id)).Name);
        Assert.Equal(3, await db.ApprovalWorkflowDecisions.CountAsync());
        Assert.Equal("ApplicationFailed", (await db.ModelChangeAttempts.SingleAsync()).FailureCode);
        Assert.False(await db.NotificationOccurrences.AnyAsync(x => x.EventKey == CatalogModelNotice.Key(request.PublicId)));
        await Assert.ThrowsAsync<ResourceVersionConflictException>(() =>
            service.ApplyLocalSecurityAsync(request.PublicId, version, requester.Id, true, default));
        var retryVersion = failed.RowVersion.ToArray();
        var recovery = new AccessChangeTaskApplicationService(db, new Actor(requester), audit: PartialUpdateSqlFixture.Audit(db));
        var detail = await recovery.GetByIdAsync(failed.PublicId);
        Assert.True(detail!.DecisionCapability!.CanRetryDispatch);
        Assert.Equal(UseCaseHttpStatus.Conflict, (await recovery.RetryApplicationAsync(failed.PublicId,
            new(Convert.ToBase64String(version), TestOperationReason), default)).Status);
        var response = await recovery.RetryApplicationAsync(failed.PublicId, new(detail.ApplicationRowVersion!, TestOperationReason), default);
        Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
        var applied = await db.ModelChangeRequests.AsNoTracking().SingleAsync();
        Assert.Equal(ModelChangeRequestStatuses.Applied, applied.Status);
        var repeated = await service.ApplyLocalSecurityAsync(request.PublicId, retryVersion, requester.Id, true, default);
        Assert.Equal(applied.AppliedAt, repeated.AppliedAt);
        await using var check = fixture.CreateContext();
        var effective = await check.SysGroups.SingleAsync(x => x.Id == group.Id);
        Assert.Equal("Ventas Norte", effective.Name);
        Assert.False(effective.IsActive);
        Assert.Equal(second.Id, (await check.SysGroupRoles.SingleAsync(x => x.SysGroupId == group.Id)).SysRoleId);
        Assert.Equal(2, await check.ModelChangeAttempts.CountAsync());
        Assert.Single(await check.NotificationOccurrences.Where(x => x.EventKey == CatalogModelNotice.Key(request.PublicId)).ToListAsync());
        Assert.Empty(await check.ExecutionQueueItems.Where(x => x.JobType != ExecutionQueueTypes.Notification).ToListAsync());
        var photo = await check.ModelChangeSnapshots.SingleAsync();
        Assert.Contains("Grupo original", photo.BeforeJson);
        Assert.Contains("Ventas Norte", photo.AfterJson);
        Assert.Contains("Ventas Norte", photo.EffectiveJson);
        Assert.Null(photo.ApplicationCheckpointJson);
        var audits = await check.AuditLogs.Where(x => x.TargetEntityType == nameof(SysGroup) && x.Action == "Update"
            || x.TargetEntityType == nameof(SysGroupRole) && (x.Action == "Create" || x.Action == "Delete")).ToListAsync();
        Assert.Equal(3, audits.Count);
        Assert.All(audits, log =>
        {
            Assert.Equal(TestOperationReason, log.Justification);
            using var context = JsonDocument.Parse(log.OperationReasonContextJson);
            Assert.Equal(request.PublicId, context.RootElement.GetProperty("originTaskId").GetGuid());
        });
    }

    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task DirectModelChangeLastVoteAppliesAndWithdrawalClosesOpenFlows()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, group, first, second) = await SeedAsync(db);
        var service = Service(db, requester);
        var roles = (await service.GetGroupRolesAsync(group.PublicId)).Value!;
        var change = GroupRequest((await service.GetGroupAsync(group.PublicId))!, "Ventas Norte", false,
            [second.PublicId], roles.CollectionVersion);
        var saved = await service.SaveGroupModelAsync(group.PublicId, change.ToSaveRequest(), change,
            default, localSubmissionKey: Guid.NewGuid());
        Assert.True(saved.Status == OperationStatus.Success, saved.Error);
        var request = await db.ModelChangeRequests.Include(x => x.Snapshot).SingleAsync();
        Assert.Equal(request.PublicId, saved.Value!.GovernedTask!.Id);
        Assert.Null(saved.Value.GovernedTask.WorkerJobId);
        Assert.Equal(ModelChangeRequestStatuses.PendingApproval, request.Status);
        Assert.Empty(await db.ExecutionQueueItems.Where(x => x.JobType != ExecutionQueueTypes.Notification).ToListAsync());
        var flows = await db.ApprovalWorkflows.Where(x => x.SourceId == request.PublicId).OrderBy(x => x.Id).ToListAsync();
        Assert.Equal(3, flows.Count);
        Assert.Single(flows.Select(x => x.ReportCycleId).Distinct());
        Assert.All(flows, flow => Assert.Equal(ModelChangeApprovalGate.RequestSource, flow.SourceType));
        var decisions = new AccessChangeTaskApplicationService(db, new Actor(approver), audit: PartialUpdateSqlFixture.Audit(db));
        var approval = await decisions.GetByIdAsync(request.PublicId);
        Assert.True(approval!.DecisionCapability!.CanApprove);
        Assert.Equal(3, approval.ApprovalRequirements.Count);
        Assert.False(approval.DecisionCapability.CanRetryDispatch);
        foreach (var flow in flows)
        {
            var response = await decisions.ApproveAsync(request.PublicId, new("De acuerdo", flow.PublicId));
            Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response.Value));
            var value = Assert.IsType<AccessChangeTaskDto>(response.Value);
            Assert.Equal(flow == flows[^1] ? "Applied" : "PendingApproval", value.ApplicationStatus);
        }
        await using var verify = fixture.CreateContext();
        Assert.Equal("Ventas Norte", (await verify.SysGroups.SingleAsync(x => x.Id == group.Id)).Name);
        Assert.Single(await verify.ModelChangeAttempts.ToListAsync());
        var task = new AccessChangeTaskApplicationService(verify, new Actor(requester), audit: PartialUpdateSqlFixture.Audit(verify));
        Assert.Equal(UseCaseHttpStatus.Conflict, (await task.RevertAsync(request.PublicId, TestOperationReason, default)).Status);
        var other = Service(verify, requester);
        var updated = (await other.GetGroupAsync(group.PublicId))!;
        var secondChange = GroupRequest(updated, "Título retirado", false, [second.PublicId],
            (await other.GetGroupRolesAsync(group.PublicId)).Value!.CollectionVersion);
        var proposal = await other.SaveGroupModelAsync(group.PublicId, secondChange.ToSaveRequest(), secondChange,
            default, localSubmissionKey: Guid.NewGuid());
        Assert.True(proposal.Status == OperationStatus.Success, proposal.Error);
        var proposalId = proposal.Value!.GovernedTask!.Id;
        var withdrawn = await task.RevertAsync(proposalId, TestOperationReason, default);
        Assert.Equal(UseCaseHttpStatus.Ok, withdrawn.Status);
        Assert.Equal("Withdrawn", Assert.IsType<AccessChangeTaskDto>(withdrawn.Value).ApplicationStatus);
        Assert.False(await verify.ApprovalWorkflows.AnyAsync(x => x.SourceId == proposalId && x.Status == "Pending"));
        Assert.Equal("Ventas Norte", (await verify.SysGroups.AsNoTracking().SingleAsync(x => x.Id == group.Id)).Name);
        Assert.Single(await verify.ModelChangeAttempts.ToListAsync());
    }
}
