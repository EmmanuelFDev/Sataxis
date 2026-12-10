using SATAxis.Infrastructure.Services.Sap;
using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleBasicChangePlannerTests
{
    [Fact]
    public void RevokeRemovesEveryDirectPeriodButPreservesOtherRolesAndInheritedRows()
    {
        var preserved = new[] { Role("Z_PADRE", "20000101", "99991231"),
            Role("Z_OBJETIVO", "20000101", "99991231", "C"), Role("Z_AJENO", "20200101", "20301231") };
        var read = Read(preserved.Concat(new[] { Role("Z_OBJETIVO", "20200101", "20201231"),
            Role("Z_OBJETIVO", "20261001", "20261031"), Role("Z_OBJETIVO", "20300101", "20301231") }).ToArray());
        var plan = SapRoleChangePlanner.Create(Change("Revoke"), read);
        Assert.True(plan.Success); Assert.True(plan.RequiresChange);
        Assert.True(SapRoleAssignmentValidation.AreEquivalent(preserved, plan.After.ToArray()));
        Assert.Equal(6, read.Roles.Length);
        var repeated = SapRoleChangePlanner.Create(Change("Revoke"), Read(plan.After.ToArray()));
        Assert.True(repeated.Success); Assert.False(repeated.RequiresChange);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GrantConsolidatesOnlyTargetCurrentAndFuturePeriodsAndPreservesHistory(bool current)
    {
        var preserved = new[] { Role("Z_OBJETIVO", "20200101", "20201231"),
            Role("Z_PADRE", "20000101", "99991231"), Role("Z_OBJETIVO", "20000101", "99991231", "C") };
        var roles = preserved.Append(Role("Z_OBJETIVO", "20300101", "20301231")).ToList();
        if (current) roles.Add(Role("Z_OBJETIVO", "20261001", "20261031"));
        var plan = SapRoleChangePlanner.Create(Change("Grant"), Read(roles.ToArray()));
        Assert.True(plan.Success); Assert.True(plan.RequiresChange);
        var expected = preserved.Append(Role("Z_OBJETIVO", current ? "20261001" : "20261018", "99991231")).ToArray();
        Assert.True(SapRoleAssignmentValidation.AreEquivalent(expected, plan.After.ToArray()));
        var repeated = SapRoleChangePlanner.Create(Change("Grant"), Read(plan.After.ToArray()));
        Assert.True(repeated.Success); Assert.False(repeated.RequiresChange);
    }

    [Theory]
    [InlineData("Grant")]
    [InlineData("Revoke")]
    public void BasicOperationsStillRejectUnknownOriginAndInitialDate(string operation)
    {
        Assert.Equal("UnresolvedAssignmentOrigin", SapRoleChangePlanner.Create(Change(operation),
            Read(Role("Z_OBJETIVO", "20261001", "99991231", "X"))).ErrorCode);
        Assert.Equal("UnresolvedValidity", SapRoleChangePlanner.Create(Change(operation),
            Read(Role("Z_OBJETIVO", "00000000", "99991231"))).ErrorCode);
    }

    [Theory]
    [InlineData("Grant")]
    [InlineData("Revoke")]
    public void BasicOperationCanResolveOverlappingDirectPeriodsWithoutChangingOtherRoles(string operation)
    {
        var plan = SapRoleChangePlanner.Create(Change(operation), Read(Role("Z_OBJETIVO", "20261001", "20261031"),
            Role("Z_OBJETIVO", "20261010", "20261231"), Role("Z_AJENO", "20200101", "20301231")));
        Assert.True(plan.Success); Assert.True(plan.RequiresChange);
        Assert.Single(plan.After.Where(row => row.RoleName == "Z_AJENO"));
        if (operation == "Grant")
        {
            var target = Assert.Single(plan.After.Where(row => row.RoleName == "Z_OBJETIVO"));
            Assert.Equal("20261001", target.ValidFrom); Assert.Equal("99991231", target.ValidTo);
        }
        else Assert.DoesNotContain(plan.After, row => row.RoleName == "Z_OBJETIVO");
    }

    [Fact]
    public void BasicScopeDoesNotAcceptAnUnknownScopeOrAnImplicitExpiry()
    {
        Assert.Throws<ArgumentException>(() => SapRoleChangePlanner.Validate(Change("Grant") with { Scope = (SapRoleChangeScope)99 }));
        Assert.Throws<ArgumentException>(() => SapRoleChangePlanner.Validate(Change("Grant") with { ValidTo = "20261031" }));
    }

    private static SapRoleChangeRequest Change(string operation) => new("ZSAXRFC01", "Z_OBJETIVO", operation, "20261018", "99991231")
        { Scope = SapRoleChangeScope.DirectRole };
    private static SapRoleAssignment Role(string name, string from, string to, string origin = "") =>
        new() { RoleName = name, ValidFrom = from, ValidTo = to, OriginFlag = origin };
    private static SapBridgeResponse Read(params SapRoleAssignment[] roles) => new()
    {
        Success = true, ConnectionVerified = true, NcoLoaded = true, Operation = SapBridgeProtocol.ReadUserRoles,
        AccountName = "ZSAXRFC01", Roles = roles
    };
}
