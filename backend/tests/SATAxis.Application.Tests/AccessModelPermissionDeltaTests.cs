using System.Text.Json;
using SATAxis.Application.Operations;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class AccessModelPermissionDeltaTests
{
    [Fact]
    public void RoleDeltaIsIndependentOfPermissionDelta()
    {
        var removed = Guid.NewGuid();
        var retained = Guid.NewGuid();
        var added = Guid.NewGuid();
        var before = JsonSerializer.Serialize(new { TechnicalRoleIds = new[] { removed, retained } });
        var after = JsonSerializer.Serialize(new { technicalRoleIds = new[] { retained, added } });
        Assert.Equal(new[] { removed, added }.Order(), AccessModelPermissionDelta.ReadAffectedRoles(before, after));
        Assert.Equal(new[] { removed }, AccessModelPermissionDelta.ReadRemovedRoles(before, after));
        Assert.Empty(AccessModelPermissionDelta.ReadAffectedPermissions(before, after));
        Assert.Throws<InvalidOperationException>(() => AccessModelPermissionDelta.ReadAffectedRoles("{\"TechnicalRoleIds\":[123]}", "{}"));
    }

    [Fact]
    public void DeltaKeepsOnlyRemovedPublicIdsAndDoesNotDependOnLocalObservation()
    {
        var removed = Guid.NewGuid();
        var retained = Guid.NewGuid();
        var added = Guid.NewGuid();
        var before = JsonSerializer.Serialize(new { TechnicalPermissionIds = new[] { removed, retained, removed } });
        var after = JsonSerializer.Serialize(new { technicalPermissionIds = new[] { retained, added } });
        Assert.Equal(new[] { removed }, AccessModelPermissionDelta.ReadRemovedPermissions(before, after));
    }

    [Fact]
    public void AffectedDeltaIncludesAddedAndRemovedPermissionsButNotRetainedPermissions()
    {
        var removed = Guid.NewGuid();
        var retained = Guid.NewGuid();
        var added = Guid.NewGuid();
        var before = JsonSerializer.Serialize(new { TechnicalPermissionIds = new[] { removed, retained, removed } });
        var after = JsonSerializer.Serialize(new { technicalPermissionIds = new[] { retained, added, added } });

        Assert.Equal(
            new[] { removed, added }.OrderBy(x => x),
            AccessModelPermissionDelta.ReadAffectedPermissions(before, after));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("{\"TechnicalPermissionIds\":[123]}")]
    [InlineData("{\"TechnicalPermissionIds\":[\"incorrecto\"]}")]
    [InlineData("{\"TechnicalPermissionIds\":null}")]
    public void InvalidSnapshotCannotBecomeAnEmptySuccessfulDelta(string before)
    {
        Assert.Throws<InvalidOperationException>(() => AccessModelPermissionDelta.ReadRemovedPermissions(before, "{}"));
    }

    [Fact]
    public void RemovedCandidatesAreInternalAndCannotBeInjectedThroughPublicRequestJson()
    {
        var id = Guid.NewGuid();
        var json = JsonSerializer.Serialize(new AccessImpactRequest(
            RemovedTechnicalPermissionIds: [id],
            AffectedTechnicalPermissionIds: [id],
            ReconciliationScope: new([1], [2], [3])));
        Assert.DoesNotContain("RemovedTechnicalPermissionIds", json);
        Assert.DoesNotContain("AffectedTechnicalPermissionIds", json);
        Assert.DoesNotContain("ReconciliationScope", json);
        var request = JsonSerializer.Deserialize<AccessImpactRequest>(
            JsonSerializer.Serialize(new
            {
                RemovedTechnicalPermissionIds = new[] { id },
                AffectedTechnicalPermissionIds = new[] { id },
                ReconciliationScope = new PolicyAccessReconciliationScope([1], [2], [3])
            }));
        Assert.Null(request!.RemovedTechnicalPermissionIds);
        Assert.Null(request.AffectedTechnicalPermissionIds);
        Assert.Null(request.ReconciliationScope);
    }

}
