using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class PersonDefinitionGovernanceSqlTests
{
    [LiveSqlServerTheory, Trait("Category", "LiveConnector")]
    [InlineData(false)] [InlineData(true)]
    public async Task ImmediateRemovalAndSimulationKeepTheirOwnModesOnSqlServer(bool simulate)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var assignment = await RemovalSourceAsync(db);
        if (simulate) await RemovalPolicyAsync(db, approver);
        else await ExplicitGovernanceTestPolicies.ImmediateAsync(db, nameof(PersonAdditionalLaborRoleAssignment));
        var result = await RemovalImpact(db, requester).RemoveLaborRoleAssignmentByInternalIdAsync(assignment.PersonId,
            assignment.Id, new(Execute: !simulate, DryRun: simulate, Reason: "Modo explícito o simulación"));
        Assert.True(result!.Success); Assert.Null(result.ModelChangeTask);
        Assert.Equal(simulate ? 1 : 0, await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters().CountAsync());
        Assert.Empty(await db.ApprovalWorkflows.ToArrayAsync()); Assert.Empty(await db.AccessChangeEntitySnapshots.ToArrayAsync());
        Assert.Contains(await db.AuditLogs.ToArrayAsync(), audit => audit.Action == (simulate
            ? "LaborRoleRemovalSimulatedWithGovernedImpact" : "LaborRoleRemovedWithGovernedImpact"));
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task PendingPersonProposalStillBlocksRemovalWithoutRetainingOperationalLocks()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, _) = await ActorsAsync(db);
        var assignment = await RemovalSourceAsync(db);
        var pending = new ExecutionQueueItem { QueueName = ExecutionQueueNames.IamAccess, JobType = ExecutionQueueTypes.FormalOrganizationLifecycle,
            EntityType = nameof(Person), EntityId = assignment.PersonId, OperationType = ExecutionOperationTypes.UpdateAttributes,
            Status = ExecutionQueueStatuses.Paused, PayloadJson = "{}" };
        db.Add(pending); await db.SaveChangesAsync();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
            await Assert.ThrowsAsync<ResourceVersionConflictException>(() => RemovalImpact(db, requester)
                .RemoveLaborRoleAssignmentByInternalIdAsync(assignment.PersonId, assignment.Id, new()));
            await using var heartbeat = fixture.CreateContext(); using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
            Assert.Equal(1, await heartbeat.ExecutionQueueItems.Where(x => x.Id == pending.Id).ExecuteUpdateAsync(update => update
                .SetProperty(x => x.LastHeartbeatAt, DateTimeOffset.UtcNow).SetProperty(x => x.ProgressPercent, 87)
                .SetProperty(x => x.LockedUntil, DateTimeOffset.UtcNow.AddMinutes(5)), timeout.Token));
            await transaction.RollbackAsync();
        });
        db.ChangeTracker.Clear(); Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Equal(87, (await db.ExecutionQueueItems.SingleAsync()).ProgressPercent);
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task RemovalKeepsItsFrozenDestinationsAfterAuthorizedTechnicalCorrections()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var assignment = await RemovalSourceAsync(db); await RemovalPolicyAsync(db, approver);
        var otherRole = new LaborRole { Code = "OTHER", Name = "Rol ajeno" };
        var platform = new TechnicalPlatform { Code = "P", Name = "Plataforma" };
        var application = new BusinessApplication { Code = "A", Name = "Aplicación" };
        db.AddRange(otherRole, platform, application); await db.SaveChangesAsync();
        var connection = new TechnicalConnection { Code = "C", Name = "Conexión", TechnicalPlatformId = platform.Id,
            Type = TechnicalConnectionTypes.ActiveDirectoryLdap, ConfigurationJson = "{\"host\":\"original.example.invalid\"}" };
        db.Add(connection); await db.SaveChangesAsync();
        var connector = new Connector { Code = "C", Name = "Conector", TechnicalConnectionId = connection.Id };
        var wantedResource = new TechnicalAccessResource { Code = "W", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id, ExternalReference = "Solicitado" };
        var otherResource = new TechnicalAccessResource { Code = "O", TechnicalConnectionId = connection.Id, BusinessApplicationId = application.Id, ExternalReference = "Ajeno" };
        db.AddRange(connector, wantedResource, otherResource); await db.SaveChangesAsync();
        var wanted = new TechnicalPermission { Code = "W", Name = "Solicitado", BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = wantedResource.Id };
        var unrelated = new TechnicalPermission { Code = "O", Name = "Ajeno", BusinessApplicationId = application.Id, ConnectorId = connector.Id, TechnicalAccessResourceId = otherResource.Id };
        db.AddRange(wanted, unrelated); await db.SaveChangesAsync();
        db.AddRange(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = assignment.LaborRoleId, TechnicalPermissionId = wanted.Id },
            new LaborRoleTechnicalPermissionRequirement { LaborRoleId = otherRole.Id, TechnicalPermissionId = unrelated.Id },
            new PersonAdditionalLaborRoleAssignment { PersonId = assignment.PersonId, LaborRoleId = otherRole.Id }); await db.SaveChangesAsync();
        await RemovalImpact(db, requester).RemoveLaborRoleAssignmentByInternalIdAsync(assignment.PersonId, assignment.Id, new(Reason: "Retirar el Rol Laboral de esta Identidad"));
        var task = await db.ExecutionQueueItems.SingleAsync();
        var frozen = PolicyAccessReconciliationCheckpoint.Read(task.ResultJson)!.PersonScopes[assignment.PersonId];
        Assert.Equal(new[] { wanted.Id }, frozen.RemovedTechnicalPermissionIds); Assert.Empty(frozen.GrantTechnicalPermissionIds!);
        connection.ConfigurationJson = "{\"host\":\"corregido.example.invalid\",\"port\":636}";
        connector.OperationalConfigurationJson = "{\"mappingCorrection\":true}"; await db.SaveChangesAsync(); db.ChangeTracker.Clear();
        var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo el mismo retiro", flow.PublicId))).Status);
        await RunRemovalHandlerAsync(db, task.Id, requester);
        var preserved = await db.PersonAdditionalLaborRoleAssignments.SingleAsync(); Assert.Equal(otherRole.Id, preserved.LaborRoleId);
        var applied = PolicyAccessReconciliationCheckpoint.Read((await db.ExecutionQueueItems.SingleAsync()).ResultJson)!.PersonScopes[assignment.PersonId];
        Assert.Equal(frozen.TechnicalPermissionIds, applied.TechnicalPermissionIds); Assert.DoesNotContain(unrelated.Id, applied.TechnicalPermissionIds);
        Assert.NotNull((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
        Assert.Empty(await db.AccessRemediationTasks.Where(x => x.TechnicalPermissionId == unrelated.Id).ToArrayAsync());
    }

    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task ApprovedRemovalCannotBeAppliedUsingAnotherPersonsIdentity()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var (requester, approver) = await ActorsAsync(db);
        var assignment = await RemovalSourceAsync(db); await RemovalPolicyAsync(db, approver);
        var other = Existing("OTHER"); db.Add(other); await db.SaveChangesAsync();
        await RemovalImpact(db, requester).RemoveLaborRoleAssignmentByInternalIdAsync(assignment.PersonId, assignment.Id, new(Reason: "Retirar el Rol Laboral de esta Identidad"));
        var task = await db.ExecutionQueueItems.SingleAsync(); var flow = await db.ApprovalWorkflows.SingleAsync();
        Assert.Equal(UseCaseHttpStatus.Ok, (await Tasks(db, approver).ApproveAsync(task.PublicId, new("Apruebo", flow.PublicId))).Status);
        task = await db.ExecutionQueueItems.SingleAsync(); task.Status = ExecutionQueueStatuses.Running; await db.SaveChangesAsync();
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => RemovalImpact(db, requester)
            .RemoveLaborRoleAssignmentByInternalIdAsync(other.Id, assignment.Id, new(InternalOriginExecutionQueueItemId: task.Id)));
        Assert.Contains("Identidad", error.Message); db.ChangeTracker.Clear();
        Assert.Single(await db.PersonAdditionalLaborRoleAssignments.ToArrayAsync());
        Assert.Null((await db.AccessChangeEntitySnapshots.SingleAsync()).AppliedAt);
    }
}
