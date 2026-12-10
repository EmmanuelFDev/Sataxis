using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed class ExecutionQueueGovernanceBulkSqlTests
{
    [Theory]
    [InlineData("resume", false)] [InlineData("retry", false)]
    [InlineData("resume", true)] [InlineData("retry", true)]
    public async Task BulkControlCannotBypassModelOrAccessApprovalAndRollsBackTheEntireSelection(string action, bool access)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var approver = new SysUser { Username = "aprobador-lote", DisplayName = "Aprobador de lote", IsActive = true };
        var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administrador IAM", IsActive = true };
        db.AddRange(approver, role); await db.SaveChangesAsync();
        db.Add(new SysUserRole { SysUserId = approver.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
        var levels = new[] { new ApprovalLevelDefinition { UserId = approver.PublicId } };
        var status = action == "resume" ? ExecutionQueueStatuses.Paused : ExecutionQueueStatuses.Failed;
        var first = new ExecutionQueueItem { JobType = "PruebaOperativa", Status = status, PauseRequested = action == "resume" };
        var blocked = new ExecutionQueueItem { JobType = ExecutionQueueTypes.AccessModelReconciliation, Status = ExecutionQueueStatuses.Paused,
            EntityType = nameof(Position), OperationType = ExecutionOperationTypes.UpdateAttributes, PauseRequested = action == "resume",
            PayloadJson = System.Text.Json.JsonSerializer.Serialize(new { requiredApprovalCount = 1, approvalLevels = levels }) };
        if (access)
        {
            var task = new AccessRemediationTask { TaskNumber = "ACCESO-SIN-APROBAR", Status = AccessRemediationStatuses.PendingApproval,
                RequiredApprovalCount = 1, ApprovalCount = 0, IsDryRunOnly = false,
                GovernancePolicyIds = Guid.NewGuid().ToString(), ApprovalLevelsForNewWorkflow = levels.ToList() };
            db.Add(task); await db.SaveChangesAsync(); blocked.JobType = ExecutionQueueTypes.AccessRemediationExecution;
            task.Status = AccessRemediationStatuses.Failed;
            blocked.EntityType = nameof(AccessRemediationTask); blocked.EntityId = task.Id;
            blocked.PayloadJson = System.Text.Json.JsonSerializer.Serialize(new { accessRemediationTaskId = task.Id });
        }
        db.AddRange(first, blocked); await db.SaveChangesAsync();
        blocked.Status = status; await db.SaveChangesAsync();
        var beforeFirst = first.RowVersion.ToArray(); var beforeBlocked = blocked.RowVersion.ToArray();
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => new ExecutionQueueService(db)
            .ExecuteBulkActionAsync(new ExecutionQueueBulkActionRequest([first.PublicId, blocked.PublicId], action, "Operación masiva de prueba")));
        Assert.Contains(blocked.PublicId.ToString(), failure.Message);
        Assert.Contains(access ? "requiere aprobaciones" : "todos sus flujos estén aprobados", failure.Message);
        await using var verify = fixture.CreateContext();
        var savedFirst = await verify.ExecutionQueueItems.SingleAsync(x => x.Id == first.Id);
        var savedBlocked = await verify.ExecutionQueueItems.SingleAsync(x => x.Id == blocked.Id);
        Assert.Equal(status, savedFirst.Status); Assert.Equal(status, savedBlocked.Status);
        Assert.Equal(beforeFirst, savedFirst.RowVersion); Assert.Equal(beforeBlocked, savedBlocked.RowVersion);
        Assert.Empty(await verify.ExecutionQueueItemLogs.ToArrayAsync());
        if (access) Assert.Empty(await verify.ApprovalWorkflows.ToArrayAsync());
        else Assert.Equal("Pending", (await verify.ApprovalWorkflows.SingleAsync()).Status);
        if (access) Assert.Equal(0, (await verify.AccessRemediationTasks.SingleAsync()).ApprovalCount);
    }
}
