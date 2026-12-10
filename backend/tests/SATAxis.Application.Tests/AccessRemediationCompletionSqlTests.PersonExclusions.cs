using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveSqlServer")]
    public async Task ExclusionReconciliationRecoversPartialSqlOutcomeAfterWorkerRestartWithoutRepeatingRevoke()
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role: false, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        Guid changeId;
        long personId;
        long secondId;
        await using (var db = fixture.CreateContext())
        {
            var previous = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
            previous.Status = AccessRemediationStatuses.Cancelled;
            db.Add(new SystemParameter
            {
                Key = WorkerDispatchParameterKeys.ForGroup(WorkerDispatchGroups.TechnicalAccessChange),
                Value = WorkerDispatchModes.AutomaticAfterApproval
            });
            personId = previous.PersonId!.Value;
            var person = await db.Persons.SingleAsync(x => x.Id == personId);
            var first = await db.TechnicalPermissions.SingleAsync(x => x.Id == seed.AccessId);
            var resource = new TechnicalAccessResource
            {
                Code = "SEGUNDO-199", ExternalReference = "rol_segundo_199", ExternalReferenceType = "SqlDatabaseRole",
                TechnicalConnectionId = await db.TechnicalConnections.Select(x => x.Id).SingleAsync()
            };
            db.Add(resource);
            await db.SaveChangesAsync();
            var second = new TechnicalPermission
            {
                Code = "SEGUNDO-199", Name = "Segunda autorización", Action = first.Action, AccessMechanismId = first.AccessMechanismId,
                Status = "Active", BusinessApplicationId = first.BusinessApplicationId, ConnectorId = first.ConnectorId,
                TechnicalAccessResourceId = resource.Id
            };
            var guild = new AgileGuild { Code = "GREMIO-199", Name = "Gremio de prueba" };
            var agile = new AgileRole { Code = "FUNCION-199", Name = "Función" };
            db.AddRange(second, guild, agile);
            await db.SaveChangesAsync();
            secondId = second.Id;
            var assignment = new PersonAgileRoleAssignment { PersonId = personId, StructureType = "Guild", GuildId = guild.Id,
                AgileRoleId = agile.Id, StartDate = DateTimeOffset.UtcNow.AddDays(-1) };
            var config = new AgileStructureRoleConfiguration { StructureType = "Guild", GuildId = guild.Id, AgileRoleId = agile.Id };
            db.AddRange(assignment, config);
            await db.SaveChangesAsync();
            var revoke = await db.TechnicalPermissionOperations.SingleAsync(x => x.TechnicalPermissionId == first.Id);
            revoke.IdempotencyMode = TechnicalPermissionIdempotencyModes.Executor;
            foreach (var permission in new[] { first, second })
            {
                db.Add(new AgileStructureRoleTechnicalPermission { AgileStructureRoleConfigurationId = config.Id, TechnicalPermissionId = permission.Id });
                db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = permission.Id, OperationType = "Query", ExecutionMode = "Automatic" });
            }
            db.Add(new TechnicalPermissionOperation { TechnicalPermissionId = second.Id, OperationType = "Revoke", ExecutionMode = "Automatic",
                IdempotencyMode = TechnicalPermissionIdempotencyModes.Executor });
            await db.Database.ExecuteSqlRawAsync("CREATE ROLE [rol_segundo_199]; ALTER ROLE [rol_segundo_199] ADD MEMBER [cuenta_retorno];");
            await new TechnicalAccessAssignmentStateService(db).RecordVerifiedPermissionStateAsync(seed.AccountId, null, second.Id,
                true, null, "Observación previa a la exclusión");
            await db.SaveChangesAsync();

            var editor = new PersonAccessExclusionService(db, PartialUpdateSqlFixture.Audit(db));
            var request = new PersonAccessExclusionRequest(person.PublicId, "Guild", assignment.PublicId);
            var preview = await editor.PreviewAsync(request, default);
            var selection = new AccessExclusionSelection([new("TechnicalPermission", first.PublicId), new("TechnicalPermission", second.PublicId)],
                "Excluir dos permisos del mismo origen", preview.Version);
            changeId = Assert.IsType<Guid>(await editor.SaveAsync(request with { Selection = selection }, default));
        }

        const string worker = "worker-exclusiones";
        var lease = TimeSpan.FromMinutes(5);
        await using (var planning = fixture.CreateContext())
        {
            var queue = new ExecutionQueueService(planning);
            var root = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync(worker, lease));
            Assert.Equal(changeId, root.PublicId);
            var result = await BuildExclusionTestExecutor(planning).ReconcilePersonAccessByInternalIdAsync(personId,
                new AccessImpactRequest(true, false, "Aplicar exclusiones", InternalOriginExecutionQueueItemId: root.Id));
            Assert.True(result!.Success, result.Message);
            var parent = await queue.CompleteOwnedByInternalIdAsync(root.Id, worker,
                new CompleteExecutionQueueItemRequest(true, "{}") { ExpectedAttempt = root.Attempts });
            Assert.Equal(ExecutionQueueStatuses.Completed, parent!.Status);
            var tasks = await planning.AccessRemediationTasks.AsNoTracking().Where(x => x.Id != seed.TaskId).ToArrayAsync();
            Assert.Equal(new long?[] { seed.AccessId, secondId }, tasks.Select(x => x.TechnicalPermissionId).Order().ToArray());
            Assert.All(tasks, x => Assert.Equal("GovernedPermissionRevoke", x.RemediationType));
        }

        long interruptedId;
        long interruptedQueueId;
        long firstFinishedId;
        await using (var db = fixture.CreateContext())
        {
            var queue = new ExecutionQueueService(db);
            var first = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync(worker, lease));
            Assert.Equal(ExecutionQueueTypes.AccessRemediationExecution, first.JobType);
            firstFinishedId = first.EntityId!.Value;
            var completed = await BuildExclusionTestExecutor(db).ExecuteAccessRemediationTaskByInternalIdAsync(firstFinishedId,
                new AutomatedRemediationRequest(IsDryRun: false, InternalExecutionQueueItemId: first.Id, ExecutionQueueWorkerName: worker));
            Assert.True(completed!.Status == AccessRemediationStatuses.Verified, completed.ErrorMessage);
            Assert.Equal(ExecutionQueueStatuses.Completed, (await queue.CompleteOwnedByInternalIdAsync(first.Id, worker,
                new CompleteExecutionQueueItemRequest(true, completed.ResultJson) { ExpectedAttempt = first.Attempts }))!.Status);

            var second = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync(worker, lease));
            Assert.Equal(ExecutionQueueTypes.AccessRemediationExecution, second.JobType);
            interruptedId = second.EntityId!.Value;
            interruptedQueueId = second.Id;
            var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == interruptedId);
            Assert.NotEmpty(task.EffectiveOperationHash);
            var roleName = task.TechnicalPermissionId == secondId ? "rol_segundo_199" : "rol_retorno";
            // Simular la interrupción después de confirmar el efecto externo, antes de guardar la respuesta del ejecutor.
            await db.Database.ExecuteSqlRawAsync(roleName == "rol_segundo_199"
                ? "ALTER ROLE [rol_segundo_199] DROP MEMBER [cuenta_retorno];"
                : "ALTER ROLE [rol_retorno] DROP MEMBER [cuenta_retorno];");
            task.Status = AccessRemediationStatuses.Running;
            var lost = await db.ExecutionQueueItems.SingleAsync(x => x.Id == second.Id);
            lost.StartedAt = lost.LastHeartbeatAt = lost.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-20);
            await db.SaveChangesAsync();
        }

        await using (var recovery = fixture.CreateContext())
        {
            var queue = new ExecutionQueueService(recovery);
            Assert.Equal(1, await queue.RecoverStaleRunningItemsAsync());
            var retried = await recovery.ExecutionQueueItems.SingleAsync(x => x.Id == interruptedQueueId);
            Assert.Equal(ExecutionQueueStatuses.Retry, retried.Status);
            retried.AvailableAt = DateTimeOffset.UtcNow;
            await recovery.SaveChangesAsync();
        }
        await using (var restart = fixture.CreateContext())
        {
            var queue = new ExecutionQueueService(restart);
            var recovered = Assert.IsType<ExecutionQueueItemDto>(await queue.ClaimNextAsync("worker-reiniciado", lease));
            Assert.Equal(interruptedQueueId, recovered.Id);
            Assert.Equal(2, recovered.Attempts);
            var result = await BuildExclusionTestExecutor(restart).ExecuteAccessRemediationTaskByInternalIdAsync(interruptedId,
                new AutomatedRemediationRequest(IsDryRun: false, InternalExecutionQueueItemId: recovered.Id, ExecutionQueueWorkerName: "worker-reiniciado"));
            Assert.True(result!.Status == AccessRemediationStatuses.Verified, result.ErrorMessage + " " + result.ResultJson);
            using var resultJson = JsonDocument.Parse(result.ResultJson);
            Assert.True(resultJson.RootElement.GetProperty("externalMutationStarted").GetBoolean(), result.ResultJson);
            var operations = resultJson.RootElement.GetProperty("operations").EnumerateArray().ToArray();
            Assert.NotEmpty(operations);
            Assert.All(operations, operation =>
            {
                Assert.True(operation.GetProperty("Verified").GetBoolean(), result.ResultJson);
                Assert.False(operation.GetProperty("Executed").GetBoolean(), result.ResultJson);
            });
            Assert.Equal(ExecutionQueueStatuses.Completed, (await queue.CompleteOwnedByInternalIdAsync(recovered.Id, "worker-reiniciado",
                new CompleteExecutionQueueItemRequest(true, result.ResultJson) { ExpectedAttempt = recovered.Attempts }))!.Status);
        }

        await using var verify = fixture.CreateContext();
        Assert.Equal(2, await verify.PersonAccessExclusions.CountAsync(x => !x.IsDeleted));
        Assert.Equal(2, await verify.AccessRemediationTasks.CountAsync(x => x.Status == AccessRemediationStatuses.Verified));
        Assert.Single(await verify.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == firstFinishedId).ToArrayAsync());
        Assert.Single(await verify.AutomatedRemediationRuns.Where(x => x.AccessRemediationTaskId == interruptedId).ToArrayAsync());
        Assert.Equal(seed.UnrelatedVersion, (await verify.AccountTechnicalPermissionAssignments.SingleAsync(x => x.Id == seed.UnrelatedAssignmentId)).RowVersion);
        Assert.Equal(0, await verify.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS [Value] FROM sys.database_role_members WHERE role_principal_id IN (DATABASE_PRINCIPAL_ID(N'rol_retorno'),DATABASE_PRINCIPAL_ID(N'rol_segundo_199')) AND member_principal_id=DATABASE_PRINCIPAL_ID(N'cuenta_retorno')").SingleAsync());
    }

    private static AccessImpactService BuildExclusionTestExecutor(SataxisDbContext db)
    {
        var calculator = new EffectiveAccessCalculationService(db);
        var audit = PartialUpdateSqlFixture.Audit(db);
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, calculator, new AccessGovernancePolicyService(db), audit,
            new ExecutionQueueService(db));
        return new AccessImpactService(db, audit, calculator, null!, recipients);
    }
}
