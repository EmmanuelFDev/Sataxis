using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class BusinessApplicationConnectorRegressionTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Grant"), InlineData("Revoke")]
    public async Task ManualCertificationItemWithoutDeviationUsesTheSameGeneralPolicySql(string operation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var connectionSource = fixture.CreateContext();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", connectionSource.Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition);
            var deviation = await db.AccessDeviations.SingleAsync();
            var campaign = new CertificationCampaign { Code = "MANUAL-CERT", Name = "Certificación" };
            db.Add(campaign); await db.SaveChangesAsync();
            var run = new CertificationCampaignRun { CertificationCampaignId = campaign.Id };
            db.Add(run); await db.SaveChangesAsync();
            var item = new CertificationItem { CertificationCampaignId = campaign.Id, CertificationCampaignRunId = run.Id,
                PersonId = deviation.PersonId, AccountId = deviation.AccountId, TechnicalPlatformId = deviation.TechnicalPlatformId,
                BusinessApplicationId = deviation.BusinessApplicationId, TechnicalPermissionId = deviation.TechnicalPermissionId };
            db.Add(item); await db.SaveChangesAsync();
            var service = ManualService(db, seed.Requester);
            var result = await service.RequestRemediationAsync(new(null, campaign.PublicId, item.PublicId,
                operation + "TechnicalPermission", "Acceso directo", Justification: "Resolver certificación"));
            Assert.NotNull(result.GovernedTask); Assert.Null(result.Id);
            var root = await db.ExecutionQueueItems.SingleAsync(); Assert.Equal(nameof(CertificationItem), root.EntityType);
            Assert.Single(await db.ApprovalWorkflows.ToArrayAsync());
            await ManualApproveAsync(db, root, seed.Approver);
            var applied = await service.ApplyByInternalTaskIdAsync(root.Id);
            Assert.NotNull(applied.AccessRemediationTaskId);
            Assert.Equal("PendingApproval", (await db.AccessRemediationTasks.SingleAsync()).Status);
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("AcceptRisk"), InlineData("MarkFalsePositive")]
    public async Task ManualDecisionWithoutConfiguredPolicyUsesTheGovernedDefaultSql(string operation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var connectionSource = fixture.CreateContext();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", connectionSource.Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition);
            db.ActionGovernancePolicies.Remove(await db.ActionGovernancePolicies.SingleAsync(x => x.EntityType == "AccessDeviation" && x.OperationType == operation));
            await db.SaveChangesAsync(); var deviation = await db.AccessDeviations.SingleAsync();
            var service = ManualService(db, seed.Requester);
            var response = await service.RequestDeviationDecisionAsync(deviation.PublicId, operation, new() { Comment = "Revisión", RowVersion = deviation.RowVersion });
            Assert.NotNull(Assert.IsType<AccessDeviationResponse>(response.Value).GovernedTask);
            Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
            var root = await db.ExecutionQueueItems.SingleAsync(); await ManualRunningAsync(db, root);
            await service.ApplyByInternalTaskIdAsync(root.Id);
            Assert.Equal(operation == "AcceptRisk" ? "AcceptedRisk" : "FalsePositive", (await db.AccessDeviations.SingleAsync()).Status);
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Person"), InlineData("Account"), InlineData("AcceptRisk"), InlineData("MarkFalsePositive")]
    [InlineData("RunManually"), InlineData("Grant"), InlineData("Revoke")]
    public async Task ManualBusinessActionsChooseTheExecutorAndKeepAccessReinforcementSql(string operation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var connectionSource = fixture.CreateContext();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", connectionSource.Database.GetConnectionString());
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition);
            var policyOperation = operation is "Person" or "Account" ? "SynchronizeAccess" : operation;
            var entityType = operation is "Person" or "Account" ? operation : operation == "RunManually" ? "ScheduledJob" : "AccessDeviation";
            var policy = await db.ActionGovernancePolicies.SingleAsync(x => x.OperationType == policyOperation && x.EntityType == entityType);
            policy.ExecutionMode = "Immediate"; policy.RequiredApprovalCount = 0; policy.ApprovalLevels = [];
            await db.SaveChangesAsync(); var service = ManualService(db, seed.Requester, Guid.NewGuid());
            if (operation == "Person") await service.RequestPersonSynchronizationAsync(seed.Person.PublicId, "Control", new("ConnectorApplications"));
            else if (operation == "Account") await service.RequestAccountSynchronizationAsync(seed.Person.PublicId, seed.Accounts[0].PublicId, null, null, "Control");
            else if (operation == "RunManually") Assert.NotNull((await service.RequestJobExecutionAsync((await db.ScheduledJobs.SingleAsync()).PublicId,
                operationReason: "Ejecución manual para revisar los datos"))!.GovernedTask);
            else
            {
                var deviation = await db.AccessDeviations.SingleAsync();
                if (operation is "Grant" or "Revoke")
                {
                    deviation.DeviationType = operation == "Grant" ? "MissingRequiredAccess" : "UnauthorizedAccess"; await db.SaveChangesAsync();
                    var request = new CreateAccessRemediationRequest(deviation.PublicId, null, null, operation + "TechnicalPermission", "Acceso directo");
                    var preview = await service.PreviewRemediationReasonAsync(request);
                    Assert.Equal("Required", preview.Mode);
                    Assert.True(preview.RequiredByApproval);
                    Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
                    await Assert.ThrowsAsync<System.ComponentModel.DataAnnotations.ValidationException>(() => service.RequestRemediationAsync(request));
                    Assert.Equal("Open", (await db.AccessDeviations.AsNoTracking().SingleAsync()).Status);
                    Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
                    var response = await service.RequestRemediationAsync(request with { Justification = "Control" });
                    Assert.NotNull(response.GovernedTask); Assert.Null(response.Id);
                    Assert.Empty(await db.AccessRemediationTasks.ToArrayAsync());
                    var root = await db.ExecutionQueueItems.SingleAsync();
                    await DispatchManualSynchronizationAsync(db, root, seed.Requester);
                    await service.ApplyByInternalTaskIdAsync(root.Id);
                    Assert.Equal("PendingApproval", (await db.AccessRemediationTasks.SingleAsync()).Status);
                    Assert.Equal("Access", (await db.ApprovalWorkflows.SingleAsync()).SourceType);
                }
                else
                {
                    var response = await service.RequestDeviationDecisionAsync(deviation.PublicId, operation, new() { Comment = "Control", RowVersion = deviation.RowVersion });
                    var task = Assert.IsType<AccessDeviationResponse>(response.Value).GovernedTask!;
                    Assert.Equal("Api", task.Executor);
                    Assert.Equal("Applied", task.ApplicationStatus);
                    Assert.Empty(await db.ExecutionQueueItems.Where(x => x.JobType != ExecutionQueueTypes.Notification).ToArrayAsync());
                    return;
                }
            }
            var authorization = Assert.Single(await db.ExecutionQueueItems
                .Where(x => x.JobType == ExecutionQueueTypes.OperationalCatalogLifecycle).ToArrayAsync());
            if (operation is "Person" or "Account" or "RunManually")
            {
                Assert.Equal(WorkerDispatchStatuses.WaitingManual, WorkerDispatchMetadata.ReadFromResult(authorization.ResultJson)?.Status);
                Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync());
            }
            Assert.Empty(await db.ModelChangeRequests.ToArrayAsync());
        }
    }

    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData("Account"), InlineData("Person")]
    public async Task ManualSynchronizationDoesNotBlockReservedWorkerProgressSql(string entity)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var connectionSource = fixture.CreateContext();
        var (db, definition) = await CreateExternalResolutionTestContextAsync("CommandLine", "CommandLine", "consulta", connectionSource.Database.GetConnectionString());
        long rootId;
        SysUser requester;
        await using (db)
        {
            var seed = await ManualSeedAsync(db, definition); requester = seed.Requester;
            var service = ManualService(db, seed.Requester);
            if (entity == "Person") await service.RequestPersonSynchronizationAsync(seed.Person.PublicId, "Control con progreso", new("ConnectorApplications"));
            else await service.RequestAccountSynchronizationAsync(seed.Person.PublicId, seed.Accounts[0].PublicId, null, null, "Control con progreso");
            var root = await db.ExecutionQueueItems.SingleAsync(); await ManualApproveAsync(db, root, seed.Approver);
            root = await db.ExecutionQueueItems.SingleAsync(x => x.Id == root.Id);
            root.LockedByWorkerName = "prueba-manual"; root.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5); await db.SaveChangesAsync(); rootId = root.Id;
        }
        var probe = new ManualProgressProbe(async () =>
        {
            await using var progress = fixture.CreateContext(); progress.Database.SetCommandTimeout(5);
            Assert.Equal(1, await progress.ExecutionQueueItems.Where(x => x.Id == rootId && x.Status == "Running")
                .ExecuteUpdateAsync(update => update.SetProperty(x => x.ProgressPercent, 37)
                    .SetProperty(x => x.ProgressMessage, "Progreso independiente dentro de la transacción de negocio")
                    .SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(6))));
        });
        await using var applying = new SataxisDbContext(new DbContextOptionsBuilder<SataxisDbContext>(fixture.Options).AddInterceptors(probe).Options);
        await ManualService(applying, requester).ApplyByInternalTaskIdAsync(rootId);
        Assert.True(probe.WroteProgress);
        await using var check = fixture.CreateContext(); Assert.Equal(37, (await check.ExecutionQueueItems.SingleAsync(x => x.Id == rootId)).ProgressPercent);
    }

    private sealed class ManualProgressProbe(Func<Task> publish) : DbCommandInterceptor
    {
        public bool WroteProgress { get; private set; }
        public override async ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData eventData,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            if (!WroteProgress && command.Transaction is not null && command.CommandText.Contains("UPDATE [sataxis].[AccessChangeEntitySnapshot]", StringComparison.Ordinal))
            {
                WroteProgress = true;
                await publish();
            }
            return result;
        }
    }
}
