using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Application.Tests;

public sealed partial class SysSecurityModelGovernanceSqlTests
{
    [LiveSqlServerFact, Trait("Category", "LiveConnector")]
    public async Task SharedBusinessAliasesPersistOneAuthorityAndRejectADuplicateActivePolicy()
    {
        await using var fixture = new PartialUpdateSqlFixture(); await fixture.InitializeAsync();
        await using var db = fixture.CreateContext();
        var (requester, approver, _, _, _) = await SeedAsync(db);
        var tasks = new AccessChangeTaskApplicationService(db, new Actor(requester));
        var policy = await tasks.CreateActionGovernancePolicyAsync(new("ASIGNACION_SQUAD", "Asignar Identidad a Squad",
            "AgileSquad", "AssignIdentity", ActionExecutionModes.Governed, 1, GovernancePolicyStatuses.Active,
            [new() { UserId = approver.PublicId }]));
        Assert.Equal("Person", policy.EntityType);
        Assert.Equal("AssignAgileRoleInSquad", policy.OperationType);
        var settings = await tasks.GetActionGovernanceSettingsAsync();
        var aliases = settings.ActionPolicies.Where(x => x.PolicyEntityType == policy.EntityType
            && x.PolicyOperationType == policy.OperationType).ToArray();
        Assert.Equal(3, aliases.Length);
        Assert.All(aliases, x => { Assert.Equal(policy.Id, x.PolicyId); Assert.True(x.IsShared); Assert.Equal(1, x.RequiredApprovalCount); });
        await Assert.ThrowsAsync<InvalidOperationException>(() => tasks.CreateActionGovernancePolicyAsync(new(
            "OTRA_FICHA", "Misma acción desde Rol", "AgileRole", "AssignAgileRoleInSquad", ActionExecutionModes.Governed, 1,
            GovernancePolicyStatuses.Active, [new() { UserId = approver.PublicId }])));
        await using var verify = fixture.CreateContext();
        Assert.Single(await verify.ActionGovernancePolicies.Where(x => x.EntityType == policy.EntityType
            && x.OperationType == policy.OperationType && x.Status == GovernancePolicyStatuses.Active).ToArrayAsync());
    }
}
