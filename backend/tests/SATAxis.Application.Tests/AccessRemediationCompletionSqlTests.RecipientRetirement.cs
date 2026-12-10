using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RetirementRechecksPreviouslyAbsentTargetsBeforeRemovingRecipient(bool ownedWorker)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, true);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("ALTER ROLE [rol_retorno] DROP MEMBER [cuenta_retorno];");
        // Eliminar sólo el destino ajeno del armado aislado; este caso conserva un rol y un permiso.
        await db.AccountTechnicalPermissionAssignments.Where(x => x.Id == seed.UnrelatedAssignmentId).ExecuteDeleteAsync();
        var account = await db.Accounts.SingleAsync(x => x.Id == seed.AccountId);
        var link = await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.AccountTechnicalConnection.AccountId == account.Id);
        var state = new TechnicalAccessAssignmentStateService(db);
        foreach (var assignment in await db.AccountTechnicalRoleAssignments.Where(x => x.AccountId == account.Id).ToArrayAsync())
            await state.RecordVerifiedRoleStateAsync(account.Id, link.Id, assignment.TechnicalRoleId, false, [], "Ausencia anterior");
        foreach (var assignment in await db.AccountTechnicalPermissionAssignments.Where(x => x.AccountId == account.Id).ToArrayAsync())
            await state.RecordVerifiedPermissionStateAsync(account.Id, link.Id, assignment.TechnicalPermissionId, false, [], "Ausencia anterior");
        var prior = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        prior.Status = AccessRemediationStatuses.Verified; prior.VerifiedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        var previousQueue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
        previousQueue.Status = ExecutionQueueStatuses.Completed; previousQueue.LockedUntil = null; previousQueue.LockedByWorkerName = "";
        db.ActionGovernancePolicies.Add(new() { Code = "RETIRAR", Name = "Retirar destinatario en esta prueba de verificación", EntityType = nameof(Account),
            OperationType = ExecutionOperationTypes.UpdateConnectors, ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
        await db.SaveChangesAsync();
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db),
            modelTasks: new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser()));
        var response = await recipients.UnlinkByInternalIdsAsync(account.PersonId!.Value, link.Id,
            new("Retirar vínculo ya ausente con verificación física fresca"));
        Assert.True(response.Status == UseCaseHttpStatus.Ok, System.Text.Json.JsonSerializer.Serialize(response.Value));
        var tasks = await db.AccessRemediationTasks.Where(x => x.ApplicationConnectorAccountRecipientId == link.Id
            && x.Id != prior.Id).OrderBy(x => x.Id).ToArrayAsync();
        Assert.Equal(2, tasks.Length); Assert.False(link.IsDeleted); Assert.Equal("Retiring", link.Status);
        foreach (var task in tasks)
        {
            ExecutionQueueItem? job = null;
            if (ownedWorker)
            {
                job = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == nameof(AccessRemediationTask)
                    && x.EntityId == task.Id && x.JobType == ExecutionQueueTypes.AccessRemediationExecution);
                if (job is null)
                {
                    job = new() { JobType = ExecutionQueueTypes.AccessRemediationExecution,
                        EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
                        QueueName = ExecutionQueueNames.PlatformRemediation };
                    db.ExecutionQueueItems.Add(job);
                }
                job.Status = ExecutionQueueStatuses.Running;
                job.Attempts = 1; job.LockedByWorkerName = "worker-retiro";
                job.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
                await db.SaveChangesAsync();
            }
            var executor = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
            var result = await executor.ExecuteAccessRemediationTaskByInternalIdAsync(task.Id,
                new(IsDryRun: false, InternalExecutionQueueItemId: job?.Id,
                    ExecutionQueueWorkerName: ownedWorker ? "worker-retiro" : ""));
            Assert.NotNull(result); Assert.Equal(AccessRemediationStatuses.Verified, result.Status);
            Assert.True(AccessRemediationExecutionPolicy.IsKnownBeforeExternalMutation(result.ResultJson));
            if (job is null) await recipients.CompleteRetirementByInternalIdAsync(task.Id);
            else
            {
                var queue = new ExecutionQueueService(db, audit: PartialUpdateSqlFixture.Audit(db), recipientAccess: () => recipients);
                await queue.CompleteOwnedByInternalIdAsync(job.Id, "worker-retiro", new(true, "{}") { ExpectedAttempt = 1 });
                Assert.Equal(1, job.Attempts);
            }
            if (task.Id != tasks[^1].Id)
                Assert.False(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters()
                    .Where(x => x.Id == link.Id).Select(x => x.IsDeleted).SingleAsync());
        }
        db.ChangeTracker.Clear();
        Assert.True((await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync(x => x.Id == link.Id)).IsDeleted);
        await using var sql = new SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync();
        await using var count = new SqlCommand("SELECT COUNT(*) FROM sys.database_role_members m JOIN sys.database_principals r ON r.principal_id=m.role_principal_id WHERE r.name=N'rol_retorno'", sql);
        Assert.Equal(0, await count.ExecuteScalarAsync());
    }
}
