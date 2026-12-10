using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class AccessRemediationCompletionSqlTests
{
    [Fact]
    public async Task SapNaturalKeyMaintenanceKeepsIdentityEpochAndContinuesTheSameTask()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        using var target = new SapTarget();
        var seed = await ConfigureSapTaskAsync(fixture, target, false);
        Guid epoch;
        string scope;
        await using (var setup = fixture.CreateContext())
        {
            var relation = await setup.AccountTechnicalConnections.SingleAsync();
            relation.ResolutionEvidenceJson = "{\"provider\":\"SapAbap\",\"client\":\"001\",\"accountName\":\"ZSAXRFC01\"}";
            await setup.SaveChangesAsync();
            epoch = (await setup.Accounts.SingleAsync(x => x.Id == seed.AccountId)).IdentityRevision;
            scope = relation.ExternalScope!;
            await setup.Connectors.ExecuteUpdateAsync(x => x.SetProperty(p => p.AccountSourceRevision, Guid.NewGuid()));
        }
        await using (var worker = fixture.CreateContext())
            Assert.Equal("Verified", (await SapService(worker).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed)))!.Status);
        await using var verify = fixture.CreateContext();
        var current = await verify.AccountTechnicalConnections.SingleAsync();
        Assert.NotEqual(scope, current.ExternalScope);
        Assert.Equal("NaturalKeyVerified", current.ResolutionStatus);
        Assert.Contains("maintenanceHistory", current.ResolutionEvidenceJson);
        Assert.Equal(epoch, (await verify.Accounts.SingleAsync(x => x.Id == seed.AccountId)).IdentityRevision);
        Assert.Equal(1, target.Attempts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ApprovedAccessCanRetryAfterConnectionCorrectionWithoutRepeatingApproval(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        Guid taskPublicId;
        string approvedHash;
        await using (var setup = fixture.CreateContext())
        {
            var task = await FreezeApprovedMaintenancePlanAsync(setup, seed);
            taskPublicId = task.PublicId; approvedHash = task.EffectiveOperationHash;
            var connection = await setup.TechnicalConnections.SingleAsync();
            connection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString =
                "Server=127.0.0.1,1;Database=DestinoFicticio;Integrated Security=true;Encrypt=false;Connect Timeout=1;ConnectRetryCount=0;" });
            await setup.SaveChangesAsync();
        }
        await using (var failed = fixture.CreateContext())
        {
            var result = await MaintenanceExecutor(failed).ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId,
                new AutomatedRemediationRequest(IsDryRun: false));
            Assert.NotNull(result);
            Assert.Contains(result.Status, new[] { "Failed", "PendingExecution" });
            Assert.Equal(1, (await failed.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId)).ApprovalCount);
        }
        await using (var corrected = fixture.CreateContext())
        {
            var connection = await corrected.TechnicalConnections.SingleAsync();
            connection.ConfigurationJson = JsonSerializer.Serialize(new { connectionString = corrected.Database.GetConnectionString() });
            await corrected.SaveChangesAsync();
            var actor = await ChangeTaskTestActor.CreateAsync(corrected);
            var queued = await RecalculationService(corrected, actor).QueueAsync(taskPublicId, new QueueAccessRemediationRequest());
            Assert.NotNull(queued);
            var claimed = await new ExecutionQueueService(corrected).ClaimNextAsync("worker-prueba", TimeSpan.FromMinutes(10));
            Assert.NotNull(claimed);
            seed = seed with { QueueId = claimed.Id, QueuePublicId = claimed.PublicId };
        }
        await using (var worker = fixture.CreateContext())
            Assert.Equal("Verified", (await MaintenanceExecutor(worker)
                .ExecuteAccessRemediationTaskByInternalIdAsync(seed.TaskId, Request(seed)))!.Status);
        await using var verify = fixture.CreateContext();
        var saved = await verify.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(1, saved.ApprovalCount);
        Assert.NotEqual(approvedHash, saved.EffectiveOperationHash);
        Assert.Single(await verify.AccessRemediationApprovals.ToArrayAsync());
        Assert.Equal("Approved", (await verify.ApprovalWorkflows.SingleAsync(x => x.SourceId == taskPublicId && x.IsCurrent)).Status);
        Assert.Equal("Absent", await ObservedAsync(verify, seed));
        Assert.Equal(seed.UnrelatedVersion, (await verify.AccountTechnicalPermissionAssignments.SingleAsync(x => x.Id == seed.UnrelatedAssignmentId)).RowVersion);
        Assert.True(await verify.AuditLogs.AnyAsync(x => x.Action == "RemediationTechnicalConfigurationRefreshed"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RecalculationOfTechnicalCorrectionKeepsApprovalAndManualDispatch(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await using var db = fixture.CreateContext();
        var task = await FreezeApprovedMaintenancePlanAsync(db, seed);
        task.Status = "Created";
        if (role) (await db.TechnicalRoleOperations.SingleAsync()).TimeoutSeconds = 120;
        else (await db.TechnicalPermissionOperations.SingleAsync()).TimeoutSeconds = 120;
        await db.SaveChangesAsync();
        var before = task.EffectiveOperationHash;
        await RecalculationService(db).RecalculateAsync(task.PublicId, "Se corrigió el tiempo de espera.");
        Assert.NotEqual(before, task.EffectiveOperationHash);
        Assert.Equal(1, task.ApprovalCount);
        Assert.Equal("PendingExecution", task.Status);
        Assert.Single(await db.AccessRemediationApprovals.ToArrayAsync());
        Assert.Equal("Manual", WorkerDispatchMetadata.Read(task.WorkerDispatchMetadataJson)!.Mode);
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
    }

    private static AccessImpactService MaintenanceExecutor(SATAxis.Infrastructure.Data.SataxisDbContext db)
        => new(db, PartialUpdateSqlFixture.Audit(db), new EffectiveAccessCalculationService(db), null!);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ChangedAccessIntentStillRequiresApprovalBeforeAnyExternalWrite(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role, reserveQueue: false);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        Guid oldWorkflow;
        await using (var setup = fixture.CreateContext())
        {
            var task = await FreezeApprovedMaintenancePlanAsync(setup, seed);
            oldWorkflow = (await setup.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent)).PublicId;
            if (role) (await setup.TechnicalRoles.SingleAsync(x => x.Id == seed.AccessId)).AccessRight = "Otro derecho";
            else (await setup.TechnicalPermissions.SingleAsync(x => x.Id == seed.AccessId)).AccessRight = "Otro derecho";
            await setup.SaveChangesAsync();
        }
        await using (var worker = fixture.CreateContext())
            Assert.Equal("PendingApproval", (await MaintenanceExecutor(worker).ExecuteAccessRemediationTaskByInternalIdAsync(
                seed.TaskId, new AutomatedRemediationRequest(IsDryRun: false)))!.Status);
        await using var verify = fixture.CreateContext();
        var saved = await verify.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(0, saved.ApprovalCount);
        Assert.Empty(await verify.AccessRemediationApprovals.ToArrayAsync());
        Assert.NotEqual(oldWorkflow, (await verify.ApprovalWorkflows.SingleAsync(x => x.SourceId == saved.PublicId && x.IsCurrent)).PublicId);
        Assert.Equal("Superseded", (await verify.ApprovalWorkflows.SingleAsync(x => x.PublicId == oldWorkflow)).Status);
        Assert.Empty(await verify.Set<PlatformAccessChangeEvidence>().ToArrayAsync());
        Assert.Equal("Present", await ObservedAsync(verify, seed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReconciliationKeepsApprovalWhenOnlyTheTechnicalPlanChanges(bool role)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        var seed = await SeedAsync(fixture, role);
        await ConfigureExecutableSqlTaskAsync(fixture, seed);
        await PrepareExpiringTaskAsync(fixture, seed);
        await using (var setup = fixture.CreateContext())
        {
            var task = await FreezeApprovedMaintenancePlanAsync(setup, seed);
            task.Status = "Approved";
            (await setup.ExecutionQueueItems.SingleAsync(x => x.Id == seed.QueueId)).Status = "Completed";
            if (role) (await setup.TechnicalRoleOperations.SingleAsync()).TimeoutSeconds = 120;
            else (await setup.TechnicalPermissionOperations.SingleAsync()).TimeoutSeconds = 120;
            await setup.SaveChangesAsync();
        }
        await using (var planning = fixture.CreateContext())
        {
            var recipients = new ApplicationConnectorAccountRecipientAccessService(planning,
                new EffectiveAccessCalculationService(planning), new AccessGovernancePolicyService(planning),
                PartialUpdateSqlFixture.Audit(planning), new ExecutionQueueService(planning));
            await new AccountTechnicalPermissionAssignmentExpirationService(planning, recipients).DiscoverDueAsync(DateTimeOffset.UtcNow);
        }
        await using var verify = fixture.CreateContext();
        var current = await verify.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        Assert.Equal(1, current.ApprovalCount);
        Assert.Single(await verify.AccessRemediationApprovals.ToArrayAsync());
        Assert.DoesNotContain(current.Status, new[] { "PendingApproval", "Cancelled" });
        Assert.Contains("vencimiento-concurrente", current.AssignmentSourcesSnapshotJson);
        Assert.Empty(await verify.Set<PlatformAccessChangeEvidence>().ToArrayAsync());
    }

    private static async Task<AccessRemediationTask> FreezeApprovedMaintenancePlanAsync(
        SATAxis.Infrastructure.Data.SataxisDbContext db, Seed seed)
    {
        var task = await db.AccessRemediationTasks.SingleAsync(x => x.Id == seed.TaskId);
        var connector = await db.Connectors.SingleAsync(x => x.Id == task.ConnectorId);
        var connectorOperations = await db.ConnectorOperationConfigurations.Where(x => x.ConnectorId == connector.Id).ToArrayAsync();
        Func<string, AccessImpactService.TechnicalAccessRuntimeCommand?> command;
        if (seed.Role)
        {
            var target = await db.TechnicalRoles.SingleAsync(x => x.Id == seed.AccessId);
            var operations = await db.TechnicalRoleOperations.Where(x => x.TechnicalRoleId == seed.AccessId).ToArrayAsync();
            command = type => AccessImpactService.BuildRuntimeCommand(target, operations, type, connector, connectorOperations);
        }
        else
        {
            var target = await db.TechnicalPermissions.SingleAsync(x => x.Id == seed.AccessId);
            var operations = await db.TechnicalPermissionOperations.Where(x => x.TechnicalPermissionId == seed.AccessId).ToArrayAsync();
            command = type => AccessImpactService.BuildRuntimeCommand(target, operations, type, connector, connectorOperations);
        }
        var main = command("Revoke")!;
        var independent = AccessImpactService.RequiresIndependentPermissionVerification(connector);
        var snapshot = AccessImpactService.BuildEffectiveOperationSnapshot(main, "Revoke",
            independent ? command("Query") : null, independent ? command("Verify") : null,
            independent ? command("Rollback") : null, independent);
        if (seed.Role)
        {
            var resolution = await new TechnicalRoleGraphResolutionService(db).ResolveAsync([seed.AccessId], "Revoke");
            snapshot = AccessImpactService.BuildResolvedRoleEffectiveOperationSnapshot(main, "Revoke",
                independent ? command("Query") : null, independent ? command("Verify") : null,
                independent ? command("Rollback") : null, independent, resolution,
                resolution.Targets.Single(x => x.TargetId == seed.AccessId && x.TargetKind == "TechnicalRole"));
        }
        var relation = await db.AccountTechnicalConnections.SingleAsync(x => x.Id == task.AccountTechnicalConnectionId);
        await using var sql = new SqlConnection(db.Database.GetConnectionString()); await sql.OpenAsync();
        relation.ResolutionEvidenceJson = await AccountIdentityContinuity.ReadSqlProofAsync(sql,
            new Dictionary<string, string> { ["accountSource"] = "Native" }, default);
        var levels = await SeedApprovalLevelsAsync(db, 1);
        var policy = new AccessGovernancePolicy { Code = "MANTENIMIENTO", Name = "Acceso aprobado",
            Status = "Active", RequiredApprovalCount = 1, ApprovalLevels = levels,
            TechnicalRoleId = seed.Role ? seed.AccessId : null, TechnicalPermissionId = seed.Role ? null : seed.AccessId };
        db.Add(policy); await db.SaveChangesAsync();
        task.EffectiveOperationSnapshotJson = snapshot.Json; task.EffectiveOperationHash = snapshot.Hash;
        task.RequiredApprovalCount = 1; task.GovernancePolicyIds = policy.PublicId.ToString();
        task.EffectiveGovernancePolicyName = policy.Name; task.Status = "PendingApproval";
        await db.SaveChangesAsync();
        var workflow = await db.ApprovalWorkflows.SingleAsync(x => x.SourceId == task.PublicId && x.IsCurrent);
        workflow.Status = "Approved";
        task.ApprovalCount = 1; task.Status = "PendingExecution";
        task.WorkerDispatchMetadataJson = WorkerDispatchMetadata.Serialize(WorkerDispatchMetadata.Create(
            "TechnicalAccessChange", "Manual", "WaitingManual", "", policy.Name, 1, 1));
        db.Add(new AccessRemediationApproval { AccessRemediationTaskId = task.Id,
            ApproverSysUserId = (await db.SysUsers.SingleAsync(x => x.PublicId == levels[0].UserId)).Id });
        await db.SaveChangesAsync();
        return task;
    }
}
