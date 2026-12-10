using SATAxis.Sap.Contracts;

namespace SATAxis.Application.Tests;

public sealed class SapRoleWriteOriginTests
{
    private static SapRoleAssignment[] Current() => [new() { RoleName = "Z_AJENO", ValidFrom = "20000101", ValidTo = "99991231" }];
    private static SapRoleAssignmentOrigin[] Origins() => [new() { RoleName = "Z_AJENO", ValidFrom = "20000101", ValidTo = "99991231" }];

    [Fact]
    public void DirectSetCanPreserveAnUnrelatedRoleWhileAddingAnother()
    {
        var before = Current(); var after = new[] { before[0], new SapRoleAssignment { RoleName = "Z_NUEVO", ValidFrom = "20260101", ValidTo = "99991231" } };
        Assert.Equal("", SapRoleWriteOriginValidation.Validate(before, after, Origins(), []));
    }

    [Theory]
    [InlineData("X", "")]
    [InlineData("?", "")]
    [InlineData("", "X")]
    public void AnUnmodifiedIndirectOrExcludedRowStillPreventsReplacingTheWholeSet(string composite, string excluded)
    {
        var origins = Origins(); origins[0].CompositeFlag = composite; origins[0].ExcludedFlag = excluded;
        Assert.Equal("UnresolvedAssignmentOrigin", SapRoleWriteOriginValidation.Validate(Current(), Current(), origins, []));
    }

    [Fact]
    public void BothAddingAndRemovingACompositeRoleRequireExplicitSupport()
    {
        Assert.Equal("UnsupportedCompositeRole", SapRoleWriteOriginValidation.Validate(Current(), [], Origins(), ["Z_AJENO"]));
        Assert.Equal("UnsupportedCompositeRole", SapRoleWriteOriginValidation.Validate([], Current(), [], ["Z_AJENO"]));
        var lowercase = Current(); lowercase[0].RoleName = "z_ajeno";
        Assert.Equal("UnsupportedCompositeRole", SapRoleWriteOriginValidation.Validate([], lowercase, [], ["Z_AJENO"]));
    }

    [Fact]
    public void ChangedOriginReadAndIncompleteTypeReadDoNotPermitWriting()
    {
        Assert.Equal("ConcurrentRoleChange", SapRoleWriteOriginValidation.Validate(Current(), [], [], []));
        Assert.Equal("IncompleteRoleTypeRead", SapRoleWriteOriginValidation.Validate(Current(), [], Origins(), null));
    }
}
