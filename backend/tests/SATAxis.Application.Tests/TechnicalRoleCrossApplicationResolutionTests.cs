using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class TechnicalRoleCrossApplicationResolutionTests
{
    [Theory]
    [InlineData("Query")]
    [InlineData("Grant")]
    [InlineData("Revoke")]
    [InlineData("Verify")]
    [InlineData("Rollback")]
    public void LogicalContainerResolvesEveryApplicationAndConnector(string operation)
    {
        var root = Logical(1);
        var permissions = new[] { Permission(10, 100, 1000), Permission(20, 200, 2000) };

        var result = Resolve([root], permissions, [Link(1, 10), Link(1, 20)], [], operation: operation);

        Assert.Equal(new long[] { 10, 20 }, result.Targets.Select(target => target.TargetId));
        Assert.All(result.Targets, target =>
        {
            Assert.Equal(TechnicalRoleResolvedKinds.TechnicalPermission, target.TargetKind);
            Assert.Equal(1, Assert.Single(Assert.Single(target.Paths)).TechnicalRoleId);
        });
        Assert.Equal(2, result.EffectiveCapabilities.Count);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void LogicalContainerPreservesPhysicalRoleScopeAndDeclaredCapabilities()
    {
        var root = Logical(1);
        var physical = Physical(2, 200, 2000, TechnicalRoleOperationTargetScopes.RoleOnly);
        var permissions = new[] { Permission(10, 100, 1000), Permission(20, 200, 2000) };

        var result = Resolve([root, physical], permissions, [Link(1, 10), Link(2, 20)], [Relation(1, 2)]);

        Assert.Equal(2, result.Targets.Count);
        Assert.Contains(result.Targets, target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole && target.TargetId == 2);
        Assert.Contains(result.Targets, target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission && target.TargetId == 10);
        Assert.DoesNotContain(result.Targets, target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission && target.TargetId == 20);
        Assert.Equal(new long[] { 10, 20 }, result.EffectiveCapabilities.Select(capability => capability.TechnicalPermissionId));
    }

    [Fact]
    public void NestedContainersDeduplicateTargetsWithoutLosingPaths()
    {
        var roles = new[] { Logical(1), Logical(2), Logical(3) };
        var permissions = new[] { Permission(10, 100, 1000), Permission(20, 200, 2000) };
        var links = new[] { Link(2, 10), Link(2, 20), Link(3, 20) };
        var relations = new[] { Relation(1, 2), Relation(1, 3) };

        var result = Resolve(roles, permissions, links, relations);
        var reversed = Resolve(roles.Reverse(), permissions.Reverse(), links.Reverse(), relations.Reverse());

        Assert.Equal(2, result.Targets.Count);
        var shared = Assert.Single(result.Targets.Where(target => target.TargetId == 20));
        Assert.Equal(2, shared.Paths.Count);
        Assert.Contains(shared.Paths, path => path.Select(step => step.TechnicalRoleId).SequenceEqual([1L, 2L]));
        Assert.Contains(shared.Paths, path => path.Select(step => step.TechnicalRoleId).SequenceEqual([1L, 3L]));
        Assert.Equal(result.ResolutionFingerprint, reversed.ResolutionFingerprint);
    }

    [Theory]
    [InlineData("RoleOnly")]
    [InlineData("ContentsOnly")]
    [InlineData("RoleAndContents")]
    public void PhysicalRoleRejectsRemoteCapabilitiesThroughNestedContainers(string targetScope)
    {
        var roles = new[] { Physical(1, 100, 1000, targetScope), Logical(2), Logical(3) };
        var permission = Permission(10, 200, 2000);

        var error = Assert.Throws<InvalidOperationException>(() => Resolve(
            roles, [permission], [Link(3, 10)], [Relation(1, 2), Relation(2, 3)]));

        Assert.Contains("Rol Técnico físico 1", error.Message);
        Assert.Contains("misma Aplicación y al mismo Conector", error.Message);
    }

    [Fact]
    public void ChangingSharedContainerCannotMakePhysicalParentRemote()
    {
        var roles = new[] { Physical(1, 100, 1000, TechnicalRoleOperationTargetScopes.RoleOnly), Logical(2) };
        var permission = Permission(10, 100, 1000);

        var before = Resolve(roles, [permission], [Link(2, 10)], [Relation(1, 2)]);
        Assert.Equal(1, Assert.Single(before.Targets).TargetId);

        permission.BusinessApplicationId = 200;
        var error = Assert.Throws<InvalidOperationException>(() => Resolve(roles, [permission], [Link(2, 10)], [Relation(1, 2)]));
        Assert.Contains("Rol Técnico físico 1", error.Message);
    }

    [Fact]
    public void PhysicalRoleRejectsRemotePhysicalChildHiddenBehindLogicalContainer()
    {
        var roles = new[] { Physical(1, 100, 1000, "RoleOnly"), Logical(2), Physical(3, 200, 2000, "RoleOnly") };
        Assert.Throws<InvalidOperationException>(() => Resolve(roles, [], [], [Relation(1, 2), Relation(2, 3)]));
    }

    [Theory]
    [InlineData(100, 2000)]
    [InlineData(200, 1000)]
    public void NestedLogicalCompositionAcceptsDifferentApplicationsAndConnectors(long applicationId, long connectorId)
    {
        var roles = new[] { Logical(1), Logical(2) };
        var permissions = new[] { Permission(10, 100, 1000), Permission(20, applicationId, connectorId) };
        var relation = Relation(1, 2);

        var result = Resolve(roles, permissions, [Link(1, 10), Link(2, 20)], [relation]);
        Assert.Equal(new long[] { 10, 20 }, result.Targets.Select(target => target.TargetId));
        Assert.Equal(2, result.EffectiveCapabilities.Count);
    }

    [Fact]
    public void PhysicalRoleStillAcceptsLocalLogicalContents()
    {
        var roles = new[] { Physical(1, 100, 1000, "RoleAndContents"), Logical(2) };
        var permission = Permission(10, 100, 1000);
        var result = Resolve(roles, [permission], [Link(2, 10)], [Relation(1, 2)]);

        Assert.Equal(2, result.Targets.Count);
        Assert.Equal(10, Assert.Single(result.EffectiveCapabilities).TechnicalPermissionId);
    }

    [Fact]
    public void CrossApplicationCompositionStillRejectsCycles()
    {
        var permissions = new[] { Permission(10, 100, 1000), Permission(20, 200, 2000) };
        var error = Assert.Throws<InvalidOperationException>(() => Resolve(
            [Logical(1), Logical(2)], permissions, [Link(1, 10), Link(2, 20)], [Relation(1, 2), Relation(2, 1)]));
        Assert.Contains("contiene un ciclo", error.Message);
    }

    private static TechnicalRoleResolution Resolve(
        IEnumerable<TechnicalRole> roles,
        IEnumerable<TechnicalPermission> permissions,
        IEnumerable<TechnicalRolePermission> links,
        IEnumerable<TechnicalRoleComposition> relations,
        string operation = "Grant") => new TechnicalRoleExecutionResolver().Resolve([1], operation, roles, permissions, links, relations, []);

    private static TechnicalRole Logical(long id) => new() { Id = id, MaterializationMode = TechnicalRoleMaterializationModes.LogicalContainer, Status = "Active" };

    private static TechnicalRole Physical(long id, long applicationId, long connectorId, string scope) => new()
    {
        Id = id, BusinessApplicationId = applicationId, ConnectorId = connectorId,
        MaterializationMode = TechnicalRoleMaterializationModes.PlatformEntitlement, DefaultTargetScope = scope, Status = "Active"
    };

    private static TechnicalPermission Permission(long id, long applicationId, long connectorId) => new()
    {
        Id = id, BusinessApplicationId = applicationId, ConnectorId = connectorId, Status = "Active"
    };

    private static TechnicalRolePermission Link(long roleId, long permissionId) => new() { TechnicalRoleId = roleId, TechnicalPermissionId = permissionId };

    private static TechnicalRoleComposition Relation(long receivingId, long contributingId) => new()
    {
        ReceivingTechnicalRoleId = receivingId, ContributingTechnicalRoleId = contributingId
    };
}
