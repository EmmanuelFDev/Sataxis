using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Application.Tests;

public sealed partial class TechnicalPartialUpdateSqlTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task RecipientReconciliationPreservesUnvotedWorkflowAndBlocksLevelCountChanges(
        bool roleTarget, bool sameCount)
    {
        await using var fixture = new PartialUpdateSqlFixture();
        await fixture.InitializeAsync();
        await SeedAsync(fixture);
        await using var db = fixture.CreateContext();
        var role = await db.TechnicalRoles.SingleAsync();
        var permission = await db.TechnicalPermissions.SingleAsync();
        var connector = await db.Connectors.SingleAsync();
        var platform = await db.TechnicalPlatforms.SingleAsync();
        var resource = await db.TechnicalAccessResources.SingleAsync();
        if (roleTarget)
        {
            role.BusinessApplicationId = permission.BusinessApplicationId;
            role.ConnectorId = connector.Id;
            role.TechnicalAccessResourceId = resource.Id;
            role.MaterializationMode = "PlatformEntitlement";
            role.DefaultTargetScope = "RoleOnly";
            role.Action = permission.Action;
        }
        var person = new Person { EmployeeNumber = "APPROVAL-REFRESH", FirstName = "Persona", LastName = "Prueba" };
        var labor = new LaborRole { Code = "APPROVAL-REFRESH", Name = "Rol de prueba" };
        db.AddRange(person, labor);
        await db.SaveChangesAsync();
        var account = new Account { PersonId = person.Id, TechnicalPlatformId = platform.Id, Username = "cuenta_ficticia" };
        db.Add(account);
        await db.SaveChangesAsync();
        var identity = new AccountTechnicalConnection
        {
            AccountId = account.Id, ConnectorId = connector.Id, TechnicalConnectionId = connector.TechnicalConnectionId,
            ExternalAccountId = Guid.NewGuid().ToString(), ExternalAccountIdType = "ObjectGuid",
            ResolutionStatus = AccountTechnicalConnectionResolutionStatuses.Verified
        };
        db.Add(identity);
        await db.SaveChangesAsync();
        db.Add(new ApplicationConnectorAccountRecipient
        {
            PersonId = person.Id, AccountTechnicalConnectionId = identity.Id,
            BusinessApplicationConnectorId = (await db.BusinessApplicationConnectors.SingleAsync()).Id
        });
        db.Add(new PersonAdditionalLaborRoleAssignment
        {
            PersonId = person.Id, LaborRoleId = labor.Id, ValidFrom = DateTimeOffset.UtcNow.AddDays(-1)
        });
        if (roleTarget)
            db.Add(new LaborRoleTechnicalRoleRequirement { LaborRoleId = labor.Id, TechnicalRoleId = role.Id });
        else
            db.Add(new LaborRoleTechnicalPermissionRequirement { LaborRoleId = labor.Id, TechnicalPermissionId = permission.Id });
        var levels = await PackageApprovalLevelsAsync(db);
        var policy = new AccessGovernancePolicy
        {
            Code = "REFRESH", Name = "Política de prueba", Status = "Active", RequiredApprovalCount = 1,
            ApprovalLevels = levels.Take(1).ToList(),
            TechnicalRoleId = roleTarget ? role.Id : null,
            TechnicalPermissionId = roleTarget ? null : permission.Id
        };
        db.Add(policy);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var recipients = new ApplicationConnectorAccountRecipientAccessService(db, new EffectiveAccessCalculationService(db),
            new AccessGovernancePolicyService(db), PartialUpdateSqlFixture.Audit(db));
        var scope = new PolicyAccessReconciliationScope(roleTarget ? [role.Id] : [], [], roleTarget ? [] : [permission.Id]);
        await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Solicitud humana de prueba", reconciliationScope: scope);
        var task = Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
        var originalFlow = Assert.Single(await db.ApprovalWorkflows.Where(value => value.SourceId == task.PublicId && value.IsCurrent).ToArrayAsync());
        Assert.Equal(0, task.ApprovalCount);

        // Cambiar designados conserva el flujo; cambiar su estructura queda bloqueado.
        policy = await db.AccessGovernancePolicies.SingleAsync();
        policy.ApprovalLevels = sameCount ? levels.Skip(1).Take(1).ToList() : levels.Take(2).ToList();
        policy.RequiredApprovalCount = policy.ApprovalLevels.Count;
        var expectedApprovers = (sameCount ? policy.ApprovalLevels : levels.Take(1)).Select(level => level.UserId).ToArray();
        if (sameCount)
            await db.SaveChangesAsync();
        else
            await Assert.ThrowsAsync<GovernancePolicyChangeBlockedException>(() => db.SaveChangesAsync());
        db.ChangeTracker.Clear();
        await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Revalidación del gobierno", reconciliationScope: scope);
        db.ChangeTracker.Clear();
        task = Assert.Single(await db.AccessRemediationTasks.ToArrayAsync());
        var current = Assert.Single(await db.ApprovalWorkflows.Where(value => value.SourceId == task.PublicId && value.IsCurrent).ToArrayAsync());
        Assert.Equal(originalFlow.Id, current.Id);
        Assert.Equal(expectedApprovers, current.Levels.Select(level => level.UserId).ToArray());
        Assert.Equal("Pending", current.Status);
        Assert.Equal(1, (await db.AccessGovernancePolicies.SingleAsync()).RequiredApprovalCount);
        Assert.Equal(AccessRemediationStatuses.PendingApproval, task.Status);
        Assert.Equal(0, task.ApprovalCount);
        Assert.Empty(await new TechnicalRolePackagePreflightService(db).ValidateTaskAsync(task, true, default));
        await recipients.ReconcilePolicyAccountsByInternalIdAsync(person.Id, "Reintento sin cambios", reconciliationScope: scope);
        db.ChangeTracker.Clear();
        Assert.Equal(current.Id, (await db.ApprovalWorkflows.SingleAsync(value => value.SourceId == task.PublicId && value.IsCurrent)).Id);
        Assert.Equal(1, await db.ApprovalWorkflows.CountAsync(value => value.SourceId == task.PublicId));
    }
}
