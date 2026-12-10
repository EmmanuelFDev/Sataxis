using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class RecipientNeedClosureSqlTests
{
    [Theory]
    [InlineData(false, "Absent")]
    [InlineData(true, "Absent")]
    [InlineData(false, "Present")]
    [InlineData(true, "Present")]
    [InlineData(false, "Failure")]
    [InlineData(true, "Failure")]
    public async Task MultipleClosureTargetsUseOneTaskAndPreservePerTargetEvidence(bool role, string situation)
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        await db.Database.ExecuteSqlRawAsync("CREATE USER [cuenta_cierre] WITHOUT LOGIN; CREATE ROLE [rol_cierre];");
        var seed = await SeedAsync(db, role, nativeSql: true);
        var mechanism = role ? (await db.TechnicalRoles.SingleAsync()).AccessMechanismId
            : (await db.TechnicalPermissions.SingleAsync()).AccessMechanismId;
        var permission = await AddUnobservedSqlTargetAsync(db, seed, false, mechanism);
        var physicalRole = await AddUnobservedSqlTargetAsync(db, seed, true, mechanism, "Deleted");
        if (situation == "Present")
            await db.Database.ExecuteSqlRawAsync("ALTER ROLE [" + permission.NativeRole + "] ADD MEMBER [cuenta_cierre];");
        if (situation == "Failure")
        {
            (await db.TechnicalPermissionOperations.SingleAsync(x => x.TechnicalPermissionId == permission.AccessId)).ExecutionMode = TechnicalPermissionExecutionModes.Unavailable;
            await db.SaveChangesAsync();
        }
        await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId);
        var task = Assert.Single(await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync());
        Assert.Null(task.TechnicalRoleId); Assert.Null(task.TechnicalPermissionId);
        var queue = Assert.Single(await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id).ToArrayAsync());
        var scope = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson)!.PersonScopes[seed.PersonId];
        Assert.Equal(new[] { physicalRole.AccessId }, scope.TechnicalRoleIds);
        Assert.Equal(new[] { permission.AccessId }, scope.TechnicalPermissionIds);
        Assert.Empty(await new TechnicalRolePackagePreflightService(db).ValidateTaskAsync(task, true, default));
        await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId);
        Assert.Single(await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync());

        var result = await RunClosureQueryAsync(db, task.Id);
        Assert.True(result.Status == (situation == "Failure" ? AccessRemediationStatuses.Failed : AccessRemediationStatuses.Verified),
            result.ErrorMessage + " " + result.ResultJson);
        var proofs = await db.PlatformAccessChangeEvidence.Where(x => x.AccessRemediationTaskId == task.Id).ToArrayAsync();
        Assert.Contains(proofs, proof => proof.TechnicalRoleId == physicalRole.AccessId);
        if (situation != "Failure") Assert.Contains(proofs, proof => proof.TechnicalPermissionId == permission.AccessId);
        Assert.All(proofs, proof => Assert.Equal(TechnicalPermissionOperationTypes.Query, proof.Operation));
        Assert.Equal(situation == "Absent", await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
        Assert.Equal(situation == "Present" ? 1 : 0, await CountSqlTargetMembershipAsync(db, permission.NativeRole));
        Assert.Equal(0, await CountSqlTargetMembershipAsync(db, physicalRole.NativeRole));
        if (situation != "Absent")
        {
            Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
            Assert.Single(await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync());
        }
        if (situation == "Failure")
        {
            (await db.TechnicalPermissionOperations.SingleAsync(x => x.TechnicalPermissionId == permission.AccessId)).ExecutionMode = TechnicalPermissionExecutionModes.Automatic;
            await db.SaveChangesAsync();
            var retried = await RunClosureQueryAsync(db, task.Id);
            Assert.True(retried.Status == AccessRemediationStatuses.Verified, retried.ErrorMessage + " " + retried.ResultJson);
            Assert.True(await db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Where(x => x.Id == seed.RecipientId).Select(x => x.IsDeleted).SingleAsync());
            Assert.Single(await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync());
            Assert.Single(await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id).ToArrayAsync());
        }
    }

    [Fact]
    public async Task FiftyClosureTargetsRegisterOneJobAndFreezeTheirScope()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var seed = await SeedAsync(db, false);
        var original = await db.TechnicalPermissions.SingleAsync();
        var originalResource = await db.TechnicalAccessResources.SingleAsync();
        var resources = Enumerable.Range(0, 50).Select(index => new TechnicalAccessResource
        {
            Code = "LOTE-RECURSO-" + index, BusinessApplicationId = original.BusinessApplicationId,
            TechnicalConnectionId = originalResource.TechnicalConnectionId, ExternalReference = "destino-" + index
        }).ToArray();
        db.AddRange(resources); await db.SaveChangesAsync();
        var permissions = resources.Select((resource, index) => new TechnicalPermission
        {
            Code = "LOTE-" + index, Name = "Destino pendiente " + index,
            BusinessApplicationId = original.BusinessApplicationId, ConnectorId = original.ConnectorId,
            TechnicalAccessResourceId = resource.Id
        }).ToArray();
        db.AddRange(permissions); await db.SaveChangesAsync();
        var accountId = (await db.Accounts.SingleAsync()).Id;
        db.AddRange(permissions.Select(permission => new AccountTechnicalPermissionAssignment
        {
            AccountId = accountId, ApplicationConnectorAccountRecipientId = seed.RecipientId,
            TechnicalPermissionId = permission.Id
        }));
        await db.SaveChangesAsync();
        await Service(db).CompleteRetirementByInternalIdAsync(seed.TaskId);
        var task = Assert.Single(await db.AccessRemediationTasks.Where(x => x.RemediationType == AccessRemediationTypes.RecipientClosureVerification).ToArrayAsync());
        var queue = Assert.Single(await db.ExecutionQueueItems.Where(x => x.EntityType == nameof(AccessRemediationTask) && x.EntityId == task.Id).ToArrayAsync());
        var scope = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson)!.PersonScopes[seed.PersonId];
        Assert.Equal(permissions.Select(x => x.Id).Order(), scope.TechnicalPermissionIds.Order());
        Assert.Equal(new[] { (await db.Accounts.SingleAsync()).Id }, scope.AccountIds);
        Assert.Empty(scope.GrantTechnicalPermissionIds!); Assert.Empty(scope.GrantTechnicalRoleIds!);
        for (var index = 0; index < 3; index++) Assert.False(await Service(db).TryCloseUnusedRecipientAsync(seed.RecipientId));
        Assert.Single(await db.ExecutionQueueItems.Where(x => x.RequestSource == "SATAxis.VerificacionCierreReceptor").ToArrayAsync());
        Assert.NotNull(await new PolicyAccessReconciliationExecutionScopeService(db).ValidateAsync(task, seed.PersonId, "Grant", default));
        Assert.NotNull(await new PolicyAccessReconciliationExecutionScopeService(db).ValidateAsync(task, seed.PersonId, "Revoke", default));
        var scopeReader = new PolicyAccessReconciliationExecutionScopeService(db);
        var originalAccount = task.AccountId;
        task.AccountId = long.MaxValue;
        Assert.NotNull(await scopeReader.ValidateAsync(task, seed.PersonId, "Query", default));
        task.AccountId = originalAccount;
        var originalRecipient = task.ApplicationConnectorAccountRecipientId;
        task.ApplicationConnectorAccountRecipientId = long.MaxValue;
        Assert.NotNull(await scopeReader.ValidateAsync(task, seed.PersonId, "Query", default));
        task.ApplicationConnectorAccountRecipientId = originalRecipient;
        task.TechnicalPermissionId = seed.AccessId;
        Assert.NotNull(await scopeReader.ValidateAsync(task, seed.PersonId, "Query", default));
        task.TechnicalPermissionId = null;
    }
}
