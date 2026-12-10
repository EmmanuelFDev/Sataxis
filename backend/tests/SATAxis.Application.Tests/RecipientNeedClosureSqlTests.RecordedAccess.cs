using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task UntouchedCatalogDoesNotQueryThePlatformToCloseRecipient(bool role, bool previousClosureScan)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db, role);
        var target = await db.BusinessApplicationConnectors.SingleAsync();
        var account = await db.Accounts.SingleAsync();
        var resource = await db.TechnicalAccessResources.SingleAsync();
        for (var index = 0; index < 50; index++)
        {
            long accessId;
            if (role)
            {
                var access = new TechnicalRole { Code = "SIN-USO-" + index, Name = "Rol del catálogo",
                    BusinessApplicationId = target.BusinessApplicationId, ConnectorId = target.ConnectorId,
                    TechnicalAccessResourceId = resource.Id, MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement,
                    DefaultTargetScope = TechnicalRoleOperationTargetScopes.RoleOnly };
                db.Add(access); await db.SaveChangesAsync(); accessId = access.Id;
                if (previousClosureScan) db.Add(new AccountTechnicalRoleAssignment { AccountId = account.Id,
                    ApplicationConnectorAccountRecipientId = seed.RecipientId, TechnicalRoleId = accessId,
                    ObservedState = TechnicalAccessAssignmentStates.Absent, LastObservedAt = DateTimeOffset.UtcNow });
            }
            else
            {
                var access = new TechnicalPermission { Code = "SIN-USO-" + index, Name = "Permiso del catálogo",
                    BusinessApplicationId = target.BusinessApplicationId, ConnectorId = target.ConnectorId, TechnicalAccessResourceId = resource.Id };
                db.Add(access); await db.SaveChangesAsync(); accessId = access.Id;
                if (previousClosureScan) db.Add(new AccountTechnicalPermissionAssignment { AccountId = account.Id,
                    ApplicationConnectorAccountRecipientId = seed.RecipientId, TechnicalPermissionId = accessId,
                    ObservedState = TechnicalAccessAssignmentStates.Absent, LastObservedAt = DateTimeOffset.UtcNow });
            }
            if (previousClosureScan) db.Add(new AccessRemediationTask { TaskNumber = "CONSULTA-" + index,
                PersonId = seed.PersonId, AccountId = account.Id, AccountTechnicalConnectionId = seed.RelationId,
                ApplicationConnectorAccountRecipientId = seed.RecipientId, BusinessApplicationId = target.BusinessApplicationId,
                ConnectorId = target.ConnectorId, RemediationType = AccessRemediationTypes.RecipientClosureVerification,
                TechnicalRoleId = role ? accessId : null, TechnicalPermissionId = role ? null : accessId,
                Status = AccessRemediationStatuses.Verified, VerifiedAt = DateTimeOffset.UtcNow, IsDryRunOnly = false });
        }
        await db.SaveChangesAsync();
        var taskCount = await db.AccessRemediationTasks.CountAsync();
        await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId);
        db.ChangeTracker.Clear();
        Assert.True((await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.Equal(taskCount, await db.AccessRemediationTasks.CountAsync());
        Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Single(await db.PlatformAccessChangeEvidence.ToArrayAsync());
        Assert.False((await db.Accounts.SingleAsync()).IsDeleted);
        Assert.False((await db.AccountTechnicalConnections.SingleAsync()).IsDeleted);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, null)]
    [InlineData(true, null)]
    public async Task EmptyRecipientRetirementDistinguishesCancelledGrantFromUncertainMutation(bool role, bool? externalMutation)
    {
        var uncertain = externalMutation != false;
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, role);
        var task = await db.AccessRemediationTasks.SingleAsync();
        task.RemediationType = role ? "GovernedRoleGrant" : "GovernedPermissionGrant";
        task.RecommendedAction = "Grant"; task.Status = AccessRemediationStatuses.Cancelled; task.VerifiedAt = null;
        task.ResultSummary = "{}";
        db.ActionGovernancePolicies.Add(new() { Code = "RETIRO-INMEDIATO", Name = "Retiro de vínculo en prueba aislada",
            EntityType = nameof(Account), OperationType = ExecutionOperationTypes.UpdateConnectors,
            ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
        db.RemoveRange(await db.PlatformAccessChangeEvidence.ToArrayAsync());
        // Una observación antigua de ausencia no acredita que se haya concedido.
        db.Add(new ExecutionQueueItem { EntityType = nameof(AccessRemediationTask), EntityId = task.Id,
            JobType = ExecutionQueueTypes.AccessRemediationExecution, Status = ExecutionQueueStatuses.Cancelled,
            Attempts = 1, ResultJson = externalMutation is { } started
                ? JsonSerializer.Serialize(new { externalMutationStarted = started,
                    retryEvidence = new AccessRetryEvidence(1, false, started, started, null) })
                : "{}" });
        await db.SaveChangesAsync();
        var response = await Service(db).UnlinkByInternalIdsAsync(seed.PersonId, seed.RecipientId, new("Retirar receptor sin concesión física"));
        Assert.True(response.Status == (uncertain ? UseCaseHttpStatus.Conflict : UseCaseHttpStatus.Ok), JsonSerializer.Serialize(response));
        if (uncertain) Assert.Contains("efecto externo", JsonSerializer.Serialize(response.Value));
        db.ChangeTracker.Clear();
        Assert.Equal(!uncertain, (await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
        Assert.Single(await db.ExecutionQueueItems.ToArrayAsync());
        Assert.Empty(await db.PlatformAccessChangeEvidence.ToArrayAsync());
    }

    [Theory]
    [InlineData(false, "Current")]
    [InlineData(true, "Current")]
    [InlineData(false, "ChangedIdentity")]
    [InlineData(true, "ChangedIdentity")]
    [InlineData(false, "FailedGrant")]
    [InlineData(true, "FailedGrant")]
    [InlineData(false, "PendingGrant")]
    [InlineData(true, "PendingGrant")]
    public async Task ManualRetirementReusesOnlyCurrentVerifiedAbsence(bool role, string situation)
    {
        var currentProof = situation == "Current";
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext(); var seed = await SeedAsync(db, role);
        if (role) (await db.AccountTechnicalRoleAssignments.SingleAsync()).AssignedAt = DateTimeOffset.UtcNow.AddDays(-1);
        else (await db.AccountTechnicalPermissionAssignments.SingleAsync()).GrantedAt = DateTimeOffset.UtcNow.AddDays(-1);
        var original = await db.AccessRemediationTasks.SingleAsync();
        var cancelled = new AccessRemediationTask { TaskNumber = "CONCESION-CANCELADA", PersonId = seed.PersonId,
            AccountId = original.AccountId, BusinessApplicationId = original.BusinessApplicationId,
            ConnectorId = original.ConnectorId, AccountTechnicalConnectionId = seed.RelationId,
            ApplicationConnectorAccountRecipientId = seed.RecipientId,
            TechnicalRoleId = original.TechnicalRoleId, TechnicalPermissionId = original.TechnicalPermissionId,
            RemediationType = role ? "GovernedRoleGrant" : "GovernedPermissionGrant",
            Status = AccessRemediationStatuses.Cancelled, IsDryRunOnly = false };
        db.Add(cancelled);
        db.ActionGovernancePolicies.Add(new() { Code = "RETIRO-INMEDIATO", Name = "Retiro de vínculo en prueba aislada",
            EntityType = nameof(Account), OperationType = ExecutionOperationTypes.UpdateConnectors,
            ExecutionMode = ActionExecutionModes.Immediate, Status = "Active" });
        if (situation == "ChangedIdentity") (await db.AccountTechnicalConnections.SingleAsync()).ExternalAccountId = "identidad-modificada";
        if (situation is "FailedGrant" or "PendingGrant")
        {
            cancelled.Status = situation == "FailedGrant" ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.PendingApproval;
            cancelled.ResultSummary = "{\"externalMutationStarted\":true}";
        }
        await db.SaveChangesAsync();
        var response = await Service(db).UnlinkByInternalIdsAsync(seed.PersonId, seed.RecipientId, new("Retirar vínculo cuya baja ya fue verificada"));
        db.ChangeTracker.Clear();
        Assert.Equal(currentProof, (await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().SingleAsync()).IsDeleted);
        if (currentProof)
        {
            Assert.True(response.Status == UseCaseHttpStatus.Ok, JsonSerializer.Serialize(response));
            Assert.Equal(2, await db.AccessRemediationTasks.CountAsync());
            Assert.Empty(await db.ExecutionQueueItems.ToArrayAsync());
        }
        Assert.Single(await db.PlatformAccessChangeEvidence.ToArrayAsync());
        Assert.False((await db.Accounts.SingleAsync()).IsDeleted);
        Assert.False((await db.AccountTechnicalConnections.SingleAsync()).IsDeleted);
    }
}
