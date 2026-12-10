using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerTheory, InlineData(false, false), InlineData(true, false), InlineData(true, true), Trait("Category", "LiveConnector")]
    public async Task IdentityDeletionWaitsForRealSqlRevocationsAndThenFinishesWithoutRepeatingThem(bool recoverAfterFailure, bool missingEvidence)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, true); await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var account = await db.Accounts.SingleAsync(x => x.Id == seed.AccountId);
        var person = await db.Persons.SingleAsync(x => x.Id == account.PersonId);
        var recipient = await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.PersonId == person.Id);
        var prior = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var configuredPermission = await db.TechnicalPermissions.FirstAsync(x => x.BusinessApplicationId == prior.BusinessApplicationId
            && x.Code.StartsWith("P-"));
        foreach (var permission in await db.TechnicalPermissions.Where(x => x.BusinessApplicationId == prior.BusinessApplicationId).ToArrayAsync())
        {
            permission.Action = configuredPermission.Action;
            permission.AccessMechanismId = configuredPermission.AccessMechanismId;
            if (!await db.TechnicalPermissionOperations.AnyAsync(x => x.TechnicalPermissionId == permission.Id && x.OperationType == "Revoke"))
                db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = "Revoke", ExecutionMode = "Automatic" });
        }
        prior.Status = AccessRemediationStatuses.Verified; prior.VerifiedAt = DateTimeOffset.UtcNow.AddMinutes(-1);
        var priorQueue = await db.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId);
        priorQueue.Status = ExecutionQueueStatuses.Completed; priorQueue.LockedByWorkerName = ""; priorQueue.LockedUntil = null;
        var observations = new TechnicalAccessAssignmentStateService(db);
        foreach (var row in await db.AccountTechnicalRoleAssignments.Where(x => x.AccountId == account.Id).ToArrayAsync())
            await observations.RecordVerifiedRoleStateAsync(account.Id, recipient.Id, row.TechnicalRoleId, true, [], "Observación previa al retiro");
        foreach (var row in await db.AccountTechnicalPermissionAssignments.Where(x => x.AccountId == account.Id).ToArrayAsync())
            await observations.RecordVerifiedPermissionStateAsync(account.Id, recipient.Id, row.TechnicalPermissionId, true, [], "Observación previa al retiro");
        await db.SaveChangesAsync();
        var model = new AccessChangeTaskApplicationService(db, PartialUpdateSqlFixture.CurrentUser(), audit: PartialUpdateSqlFixture.Audit(db));
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db), modelTasks: model);
        var lifecycle = new FormalOrganizationLifecycleService(db, PartialUpdateSqlFixture.Audit(db), null!, model, recipients);
        var requested = await lifecycle.DeletePersonAsync(person.PublicId, operationReason: "Eliminar Identidad y todas sus Cuentas de prueba");
        Assert.True((int)requested.Status < 400, JsonSerializer.Serialize(requested.Value));
        var root = await db.ExecutionQueueItems.SingleAsync(x => x.EntityType == nameof(Person) && x.OperationType == ExecutionOperationTypes.Delete);
        Assert.Equal(UseCaseHttpStatus.Ok, (await model.ApplyNowAsync(new([root.PublicId]))).Status);
        var queue = new ExecutionQueueService(db);
        var rootClaim = await queue.ClaimNextAsync("worker-eliminacion", TimeSpan.FromMinutes(5));
        Assert.NotNull(rootClaim); Assert.Equal(root.Id, rootClaim.Id);
        var waiting = await lifecycle.ApplyDeletePersonByInternalIdAsync(person.Id, root.Id);
        Assert.Equal(UseCaseHttpStatus.Accepted, waiting.Status);
        var progress = Assert.IsType<PersonDeletionProgress>(waiting.Value); Assert.NotEmpty(progress.PendingAccessTaskIds);
        await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-eliminacion", new(true, JsonSerializer.Serialize(progress)) { ExpectedAttempt = 1 });
        db.ChangeTracker.Clear();
        root = await db.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id);
        Assert.Equal(ExecutionQueueStatuses.Queued, root.Status); Assert.Null(root.FinishedAt);
        Assert.False(ExecutionQueueCompletionCheckpoint.Contains(root.ResultJson));
        Assert.False((await db.Persons.SingleAsync(x => x.Id == person.Id)).IsDeleted);
        Assert.Equal("Retiring", (await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.Id == recipient.Id)).Status);
        var tasks = await db.AccessRemediationTasks.Where(x => progress.PendingAccessTaskIds.Contains(x.Id)).OrderBy(x => x.Id).ToArrayAsync();
        Assert.All(tasks, task => Assert.EndsWith("Revoke", task.RemediationType));
        Assert.All(tasks, task => Assert.Equal(AccessRemediationStatuses.PendingExecution, task.Status));
        foreach (var task in tasks)
        {
            var job = await db.ExecutionQueueItems.SingleOrDefaultAsync(x => x.EntityType == nameof(AccessRemediationTask)
                && x.EntityId == task.Id && x.JobType == ExecutionQueueTypes.AccessRemediationExecution && x.Status != ExecutionQueueStatuses.Completed);
            if (job is null)
            {
                job = new ExecutionQueueItem { QueueName = ExecutionQueueNames.PlatformRemediation, JobType = ExecutionQueueTypes.AccessRemediationExecution,
                    EntityType = nameof(AccessRemediationTask), EntityId = task.Id, ParentExecutionQueueItemId = root.Id };
                db.Add(job);
            }
            await db.SaveChangesAsync();
            var claimed = await queue.ClaimNextAsync("worker-retiro-identidad", TimeSpan.FromMinutes(5));
            Assert.NotNull(claimed); Assert.Equal(job.Id, claimed.Id);
            if (recoverAfterFailure)
            {
                // Fallo controlado anterior al comando externo. La recuperación real
                // debe liberar el modelo sin declarar retirado el acceso que sigue presente.
                task.Status = AccessRemediationStatuses.Failed;
                task.ErrorMessage = "Fallo controlado antes de ejecutar la revocación";
                task.ResultSummary = missingEvidence ? "{}" : """{"externalMutationStarted":false}""";
                await db.SaveChangesAsync();
                await queue.CompleteOwnedByInternalIdAsync(job.Id, "worker-retiro-identidad",
                    new(false, task.ResultSummary, task.ErrorMessage) { ExpectedAttempt = 1 });
                var failedRootClaim = await queue.ClaimNextAsync("worker-eliminacion", TimeSpan.FromMinutes(5));
                if (missingEvidence)
                {
                    Assert.Null(failedRootClaim);
                    await using var verify = fixture.CreateContext();
                    Assert.False((await verify.Persons.SingleAsync(x => x.Id == person.Id)).IsDeleted);
                    Assert.Equal("Retiring", (await verify.ApplicationConnectorAccountRecipients.SingleAsync(x => x.Id == recipient.Id)).Status);
                    Assert.True(await verify.AccountTechnicalRoleAssignments.AnyAsync(x => x.AccountId == account.Id
                        && x.ObservedState == TechnicalAccessAssignmentStates.Present));
                    return;
                }
                Assert.NotNull(failedRootClaim); Assert.Equal(root.Id, failedRootClaim.Id);
                var failed = await lifecycle.ApplyDeletePersonByInternalIdAsync(person.Id, root.Id);
                Assert.Equal(UseCaseHttpStatus.Conflict, failed.Status);
                await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-eliminacion",
                    new(false, "{}", "El retiro conserva una incidencia") { ExpectedAttempt = 2 });

                var administrator = new SysUser { Username = "administrador-retiro" };
                var role = new SysRole { Code = SysRoleCodes.IamAdministrator, Name = "Administración" };
                db.AddRange(administrator, role); await db.SaveChangesAsync();
                db.Add(new SysUserRole { SysUserId = administrator.Id, SysRoleId = role.Id }); await db.SaveChangesAsync();
                var recovery = new ExecutionQueueService(db, new PersonDeletionRecoveryActor(administrator.PublicId), PartialUpdateSqlFixture.Audit(db));
                var beforeRecovery = (await recovery.GetAsync(root.PublicId))!;
                var recovered = await recovery.RecoverOperabilityAsync(root.PublicId,
                    new(beforeRecovery.RowVersion, "Continuar editando y conservar la incidencia de retiro", true));
                Assert.NotNull(recovered!.OperationalRecovery);
                db.ChangeTracker.Clear();
                Assert.Equal(ExecutionQueueStatuses.Failed, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id)).Status);
                Assert.Equal(AccessRemediationStatuses.Failed, (await db.AccessRemediationTasks.SingleAsync(x => x.Id == task.Id)).Status);
                Assert.False((await db.Persons.SingleAsync(x => x.Id == person.Id)).IsDeleted);
                Assert.False((await db.Accounts.SingleAsync(x => x.Id == account.Id)).IsDeleted);
                Assert.Equal("Retiring", (await db.ApplicationConnectorAccountRecipients.SingleAsync(x => x.Id == recipient.Id)).Status);
                Assert.True(await db.AccountTechnicalRoleAssignments.AnyAsync(x => x.AccountId == account.Id && x.ObservedState == TechnicalAccessAssignmentStates.Present));
                await SataxisEfTransaction.ExecuteAsync(db, async ct =>
                {
                    await ModelChangeAdmissionGuard.RequireWriteAsync(db, nameof(Person), person.Id, ct);
                    return true;
                }, default);
                return;
            }
            var executor = new AccessImpactService(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);
            var executed = await executor.ExecuteAccessRemediationTaskByInternalIdAsync(task.Id,
                new(IsDryRun: false, InternalExecutionQueueItemId: job.Id, ExecutionQueueWorkerName: "worker-retiro-identidad"));
            Assert.NotNull(executed); Assert.Equal(AccessRemediationStatuses.Verified, executed.Status);
            await queue.CompleteOwnedByInternalIdAsync(job.Id, "worker-retiro-identidad", new(true, "{}") { ExpectedAttempt = 1 });
            db.ChangeTracker.Clear();
        }
        var finalClaim = await queue.ClaimNextAsync("worker-eliminacion", TimeSpan.FromMinutes(5));
        Assert.NotNull(finalClaim); Assert.Equal(root.Id, finalClaim.Id);
        var completed = await lifecycle.ApplyDeletePersonByInternalIdAsync(person.Id, root.Id);
        Assert.True(completed.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(completed.Value));
        await queue.CompleteOwnedByInternalIdAsync(root.Id, "worker-eliminacion", new(true, JsonSerializer.Serialize(completed.Value)) { ExpectedAttempt = 2 });
        db.ChangeTracker.Clear();
        Assert.True((await db.Persons.IgnoreQueryFilters().SingleAsync(x => x.Id == person.Id)).IsDeleted);
        Assert.True((await db.Accounts.IgnoreQueryFilters().SingleAsync(x => x.Id == account.Id)).IsDeleted);
        Assert.Equal(ExecutionQueueStatuses.Completed, (await db.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id)).Status);
        Assert.False(await db.AccountTechnicalRoleAssignments.AnyAsync(x => x.AccountId == account.Id && x.ObservedState == TechnicalAccessAssignmentStates.Present));
        Assert.False(await db.AccountTechnicalPermissionAssignments.AnyAsync(x => x.AccountId == account.Id && x.ObservedState == TechnicalAccessAssignmentStates.Present));
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(db.Database.GetConnectionString()); await connection.OpenAsync();
        using var command = connection.CreateCommand(); command.CommandText = "SELECT COUNT(*) FROM sys.database_role_members m JOIN sys.database_principals r ON r.principal_id=m.role_principal_id JOIN sys.database_principals u ON u.principal_id=m.member_principal_id WHERE r.name=N'rol_retorno' AND u.name=N'cuenta_retorno';";
        Assert.Equal(0, (int)(await command.ExecuteScalarAsync())!);
    }

    private sealed record PersonDeletionRecoveryActor(Guid Id) : ICurrentSysUserService
    {
        public Guid? SysUserPublicId => Id;
        public string Username => "administrador-retiro";
        public IReadOnlyList<string> Roles => [SysRoleCodes.IamAdministrator];
        public string IpAddress => "";
        public string UserAgent => "Prueba de recuperación de eliminación";
        public string CorrelationId => "recuperacion-eliminacion";
        public string RequestPath => "";
        public string HttpMethod => "";
    }
}
