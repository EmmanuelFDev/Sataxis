using System.Text.Json.Nodes;
using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class PolicyAccessReconciliationCheckpointTests
{
    [Theory]
    [InlineData("LaborRole")]
    [InlineData("OrganizationUnitPosition")]
    [InlineData("Position")]
    public void ModelPopulationTemplatePreservesDestinationsBeforeItsFirstResolution(string entityType)
    {
        var scope = new PolicyAccessReconciliationScope([], [], [4], GrantTechnicalPermissionIds: [4]);
        var checkpoint = new PolicyAccessReconciliationCheckpoint(entityType, 1,
            new Dictionary<long, PolicyAccessReconciliationScope>(), PopulationScope: scope, PopulationResolved: false);
        var json = checkpoint.Write("{\"approvalCount\":2}");
        Assert.Equal(2, JsonNode.Parse(json)!["approvalCount"]!.GetValue<int>());
        var read = PolicyAccessReconciliationCheckpoint.Read(json)!;
        Assert.False(read.PopulationResolved);
        Assert.Empty(read.PersonScopes);
        Assert.Equal(new long[] { 4 }, read.PopulationScope!.TechnicalPermissionIds);
        Assert.Equal(new long[] { 4 }, read.PopulationScope.GrantTechnicalPermissionIds);
    }

    [Theory]
    [InlineData("LaborRole", false)]
    [InlineData("OrganizationUnitPosition", false)]
    [InlineData("Position", true)]
    [InlineData("Position", false)]
    [InlineData("BusinessApplication", true)]
    public void UnresolvedPopulationRequiresItsOwnFrozenModelTemplate(string entityType, bool withScope)
    {
        var checkpoint = new PolicyAccessReconciliationCheckpoint(entityType, 1,
            new Dictionary<long, PolicyAccessReconciliationScope>(),
            PopulationScope: withScope ? PolicyAccessReconciliationScope.Empty : null, PopulationResolved: false);
        if (entityType == "Position" && withScope)
        {
            var read = PolicyAccessReconciliationCheckpoint.Read(checkpoint.Write(null))!;
            Assert.False(read.PopulationResolved); Assert.NotNull(read.PopulationScope); Assert.Empty(read.PersonScopes);
        }
        else Assert.Throws<InvalidOperationException>(() => PolicyAccessReconciliationCheckpoint.Read(checkpoint.Write(null)));
    }

    [Fact]
    public void RoundTripPreservesTargetsAccountsAndOtherWorkerState()
    {
        var checkpoint = new PolicyAccessReconciliationCheckpoint("AgileRole", 1,
            new Dictionary<long, PolicyAccessReconciliationScope>
            {
                [2] = new([], [3], [4], AccountIds: [5], RemovedTechnicalRoleIds: [3], ReconcileAccountSelection: true,
                    GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: [4]),
                [6] = PolicyAccessReconciliationScope.Empty
            });
        var json = checkpoint.Write("{\"progress\":7}");
        Assert.Equal(7, JsonNode.Parse(json)!["progress"]!.GetValue<int>());
        var read = PolicyAccessReconciliationCheckpoint.Read(json)!;
        Assert.Equal(new long[] { 3 }, read.PersonScopes[2].TechnicalRoleIds);
        Assert.Equal(new long[] { 4 }, read.PersonScopes[2].TechnicalPermissionIds);
        Assert.Equal(new long[] { 5 }, read.PersonScopes[2].AccountIds);
        Assert.True(read.PersonScopes[2].ReconcileAccountSelection);
        Assert.False(read.PersonScopes[6].ReconcileAccountSelection);
        Assert.Equal(new long[] { 3 }, read.PersonScopes[2].RemovedTechnicalRoleIds);
        Assert.Empty(read.PersonScopes[2].GrantTechnicalRoleIds!);
        Assert.Equal(new long[] { 4 }, read.PersonScopes[2].GrantTechnicalPermissionIds);
        Assert.Null(read.PersonScopes[6].GrantTechnicalPermissionIds);
        Assert.Empty(read.PersonScopes[6].TechnicalPermissionIds);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"policyAccessReconciliationCheckpoint\":null}")]
    [InlineData("{")]
    [InlineData("{\"policyAccessReconciliationCheckpoint\":{\"Version\":2}}")]
    [InlineData("{\"policyAccessReconciliationCheckpoint\":{\"EntityType\":\"AgileRole\",\"EntityId\":1,\"PersonScopes\":{\"2\":{\"RequestedTechnicalRoleIds\":[],\"TechnicalRoleIds\":[0],\"TechnicalPermissionIds\":[]}}}}")]
    public void InvalidCheckpointFailsClosed(string json)
    {
        Assert.Throws<InvalidOperationException>(() => PolicyAccessReconciliationCheckpoint.Read(json));
    }

    [Fact]
    public void UnrelatedQueueResultHasNoScope()
    {
        Assert.Null(PolicyAccessReconciliationCheckpoint.Read("{\"progress\":1}"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void GrantOutsideAffectedTargetsFailsClosed(bool role)
    {
        var scope = new PolicyAccessReconciliationScope([], [3], [4],
            GrantTechnicalRoleIds: role ? [99] : [], GrantTechnicalPermissionIds: role ? [] : [99]);
        var checkpoint = new PolicyAccessReconciliationCheckpoint("Position", 1,
            new Dictionary<long, PolicyAccessReconciliationScope> { [2] = scope });
        Assert.Throws<InvalidOperationException>(() => PolicyAccessReconciliationCheckpoint.Read(checkpoint.Write(null)));
    }

    [Theory]
    [InlineData(5L, 3L, null, "Grant", false)]
    [InlineData(5L, null, 4L, "Grant", true)]
    [InlineData(5L, 3L, null, "Revoke", true)]
    [InlineData(5L, null, 4L, "Revoke", false)]
    [InlineData(6L, null, 4L, "Grant", false)]
    [InlineData(5L, null, 99L, "Grant", false)]
    [InlineData(5L, 3L, 4L, "Grant", false)]
    [InlineData(5L, null, null, "Grant", false)]
    [InlineData(5L, null, 4L, "Unknown", false)]
    public void PhysicalExecutionHonorsAccountTargetAndDirection(long accountId,
        long? roleId, long? permissionId, string operation, bool allowed)
    {
        var scope = new PolicyAccessReconciliationScope([], [3], [4], AccountIds: [5],
            RemovedTechnicalRoleIds: [3], GrantTechnicalRoleIds: [], GrantTechnicalPermissionIds: [4]);
        Assert.Equal(allowed, scope.AllowsPhysicalOperation(accountId, roleId, permissionId, operation));
    }

    [Fact]
    public void UnresolvedRootCannotExpandExecutionScope()
    {
        var scope = new PolicyAccessReconciliationScope([10], [], []);
        Assert.Throws<InvalidOperationException>(() => scope.AllowsPhysicalOperation(5, 3, null, "Grant"));
    }
}
