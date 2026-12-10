using SATAxis.Application.Operations;

namespace SATAxis.Application.Tests;

public sealed class AgileConfigurationAccessDeltaTests
{
    [Fact]
    public void CompositionChangesExcludeUnchangedTargetsAndKeepRemovedCandidates()
    {
        var scope = AgileConfigurationAccessDelta.Read(
            """{"TechnicalRoleIds":[1,2],"TechnicalPermissionIds":[10,20]}""",
            """{"TechnicalRoleIds":[2,3],"TechnicalPermissionIds":[20,30]}""");
        Assert.Equal(new long[] { 1, 3 }, scope.RequestedTechnicalRoleIds);
        Assert.Equal(new long[] { 10, 30 }, scope.TechnicalPermissionIds);
        Assert.Equal(new long[] { 1 }, scope.RemovedRequestedTechnicalRoleIds);
        Assert.Equal(new long[] { 10 }, scope.RemovedTechnicalPermissionIds);
        Assert.False(scope.ReconcileRemovedTargets);
    }

    [Fact]
    public void RetirementUsesTheBeforeSnapshotEvenWhenTheAfterRetainsItsComposition()
    {
        var scope = AgileConfigurationAccessDelta.Read(
            """{"Status":"Activo","TechnicalRoleIds":[1],"TechnicalPermissionIds":[10]}""",
            """{"IsDeleted":true,"Status":"Retirado","TechnicalRoleIds":[1],"TechnicalPermissionIds":[10]}""");
        Assert.Equal(new long[] { 1 }, scope.RequestedTechnicalRoleIds);
        Assert.Equal(new long[] { 10 }, scope.RemovedTechnicalPermissionIds);
    }

    [Fact]
    public void MetadataOnlyChangeHasAnExplicitEmptyScope()
    {
        var scope = AgileConfigurationAccessDelta.Read(
            """{"Name":"Anterior","TechnicalRoleIds":[1],"TechnicalPermissionIds":[10]}""",
            """{"Name":"Nuevo","TechnicalRoleIds":[1],"TechnicalPermissionIds":[10]}""");
        Assert.Empty(scope.RequestedTechnicalRoleIds);
        Assert.Empty(scope.TechnicalPermissionIds);
    }

    [Fact]
    public void ValidityChangeIncludesTheUnchangedComposition()
    {
        var scope = AgileConfigurationAccessDelta.Read(
            """{"ValidTo":null,"TechnicalRoleIds":[1],"TechnicalPermissionIds":[10]}""",
            """{"ValidTo":"2026-09-01","TechnicalRoleIds":[1],"TechnicalPermissionIds":[10]}""");
        Assert.Equal(new long[] { 1 }, scope.RequestedTechnicalRoleIds);
        Assert.Equal(new long[] { 10 }, scope.RemovedTechnicalPermissionIds);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{")]
    [InlineData("""{"TechnicalRoleIds":["1"]}""")]
    [InlineData("""{"TechnicalPermissionIds":[0]}""")]
    public void InvalidInternalSnapshotFailsClosed(string snapshot) =>
        Assert.Throws<InvalidOperationException>(() => AgileConfigurationAccessDelta.Read(snapshot, "{}"));
}
