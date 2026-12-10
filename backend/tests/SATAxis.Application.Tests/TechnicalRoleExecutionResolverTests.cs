using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using Xunit;

namespace SATAxis.Application.Tests;

public sealed class TechnicalRoleExecutionResolverTests
{
    private readonly TechnicalRoleExecutionResolver _resolver = new();

    [Fact]
    public void InactiveTargetsCanBeRevokedButCannotBeGrantedOrRestored()
    {
        var role = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);
        role.Status = "Inactive";
        var permission = Permission(10);
        permission.Status = "Inactive";
        var resolution = _resolver.Resolve([role.Id], TechnicalPermissionOperationTypes.Revoke,
            [role], [permission], [RolePermission(role.Id, permission.Id)], [], []);
        Assert.Equal(role.Id, Assert.Single(resolution.Targets).TargetId);
        Assert.Equal(permission.Id, Assert.Single(resolution.EffectiveCapabilities).TechnicalPermissionId);
        Assert.Throws<InvalidOperationException>(() => Resolve([role], [permission], [RolePermission(role.Id, permission.Id)]));
        role.IsDeleted = true;
        Assert.Throws<InvalidOperationException>(() => _resolver.Resolve([role.Id], TechnicalPermissionOperationTypes.Revoke,
            [role], [permission], [], [], []));
    }

    [Fact]
    public void LogicalContainerPreservesPermissionExecution()
    {
        var role = Role(1, TechnicalRoleMaterializationModes.LogicalContainer);
        var permission = Permission(10);

        var result = Resolve(
            [role],
            [permission],
            [RolePermission(1, 10)]);

        var target = Assert.Single(result.Targets);
        Assert.Equal(TechnicalRoleResolvedKinds.TechnicalPermission, target.TargetKind);
        Assert.Equal(10, target.TargetId);
        Assert.Equal(10, Assert.Single(result.EffectiveCapabilities).TechnicalPermissionId);
    }

    [Fact]
    public void PlatformEntitlementRoleOnlyEmitsRoleAndKeepsPermissionsAsCapabilities()
    {
        var role = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);
        var permission = Permission(10);

        var result = Resolve(
            [role],
            [permission],
            [RolePermission(1, 10)]);

        var target = Assert.Single(result.Targets);
        Assert.Equal(TechnicalRoleResolvedKinds.TechnicalRole, target.TargetKind);
        Assert.Equal(1, target.TargetId);
        Assert.Equal(10, Assert.Single(result.EffectiveCapabilities).TechnicalPermissionId);
    }

    [Fact]
    public void PhysicalRoleCompositionKeepsChildCapabilitiesWithoutAssigningChild()
    {
        var g1 = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);
        var parent = Role(2, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);
        var permission = Permission(10);

        var result = Resolve(
            [g1, parent],
            [permission],
            [RolePermission(2, 10)],
            [Relation(1, 2)],
            requestedRoleIds: [1]);

        var target = Assert.Single(result.Targets);
        Assert.Equal(1, target.TargetId);
        var capability = Assert.Single(result.EffectiveCapabilities);
        Assert.Equal(10, capability.TechnicalPermissionId);
        Assert.Equal("Contains", Assert.Single(capability.Paths)[0].RelationKindToNext);
    }

    [Fact]
    public void CompositeApplicationRoleKeepsChildrenAsDerivedCapabilities()
    {
        var parent = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);
        var g1 = Role(2, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);
        var g2 = Role(3, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);
        var permissions = new[] { Permission(20), Permission(30) };

        var result = Resolve(
            [parent, g1, g2],
            permissions,
            [RolePermission(2, 20), RolePermission(3, 30)],
            [
                Relation(1, 2),
                Relation(1, 3)
            ],
            requestedRoleIds: [1]);

        Assert.Equal(1, Assert.Single(result.Targets).TargetId);
        Assert.Collection(
            result.EffectiveCapabilities.OrderBy(x => x.TechnicalPermissionId),
            capability => Assert.Equal(20L, capability.TechnicalPermissionId),
            capability => Assert.Equal(30L, capability.TechnicalPermissionId));
    }

    [Fact]
    public void RoleAndContentsDeduplicatesSharedPermissionAndPreservesPaths()
    {
        var root = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleAndContents);
        var left = Role(2, TechnicalRoleMaterializationModes.LogicalContainer);
        var right = Role(3, TechnicalRoleMaterializationModes.LogicalContainer);
        var permission = Permission(50);

        var result = Resolve(
            [root, left, right],
            [permission],
            [RolePermission(2, 50), RolePermission(3, 50)],
            [
                Relation(1, 2),
                Relation(1, 3)
            ],
            requestedRoleIds: [1]);

        Assert.Equal(2, result.Targets.Count);
        var permissionTarget = Assert.Single(result.Targets.Where(x => x.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission));
        Assert.Equal(2, permissionTarget.Paths.Count);
        Assert.Equal(2, Assert.Single(result.EffectiveCapabilities).Paths.Count);
    }

    [Fact]
    public void OperationOverrideCanSelectContentsWithoutChangingRoleDefault()
    {
        var role = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);
        var permission = Permission(10);
        var operation = new TechnicalRoleOperation
        {
            Id = 100,
            TechnicalRoleId = 1,
            OperationType = TechnicalPermissionOperationTypes.Grant,
            TargetScope = TechnicalRoleOperationTargetScopes.ContentsOnly,
            Status = "Active"
        };

        var result = Resolve(
            [role],
            [permission],
            [RolePermission(1, 10)],
            operations: [operation]);

        Assert.Equal(10, Assert.Single(result.Targets).TargetId);
    }

    [Fact]
    public void RetiredModeCannotResolveAPlatformRoleOperation()
    {
        var role = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);
        var operation = new TechnicalRoleOperation
        {
            TechnicalRoleId = role.Id, OperationType = "Grant", ConfigurationSource = "Override", ExecutionMode = "TaskOnly"
        };
        var error = Assert.Throws<InvalidOperationException>(() => Resolve([role], [], [], operations: [operation]));
        Assert.Contains("requiere ejecución automática", error.Message);
    }

    [Fact]
    public void DisabledOperationDoesNotResolvePhysicalTargets()
    {
        var role = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);
        var operation = new TechnicalRoleOperation
        {
            Id = 100,
            TechnicalRoleId = 1,
            OperationType = TechnicalPermissionOperationTypes.Grant,
            ConfigurationSource = TechnicalRoleOperationConfigurationSources.Disabled,
            Status = "Active"
        };

        var result = Resolve([role], [], [], operations: [operation]);

        Assert.Empty(result.Targets);
        Assert.Contains(result.Warnings, x => x.Contains("deshabilitada", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void FingerprintIsDeterministicWhenInputOrderChanges()
    {
        var roles = new[]
        {
            Role(1, TechnicalRoleMaterializationModes.LogicalContainer),
            Role(2, TechnicalRoleMaterializationModes.LogicalContainer),
            Role(3, TechnicalRoleMaterializationModes.LogicalContainer)
        };
        var permissions = new[] { Permission(20), Permission(30) };
        var links = new[] { RolePermission(2, 20), RolePermission(3, 30) };
        var relations = new[]
        {
            Relation(1, 2),
            Relation(1, 3)
        };

        var forward = Resolve(roles, permissions, links, relations);
        var reverse = Resolve(roles.Reverse(), permissions.Reverse(), links.Reverse(), relations.Reverse());

        Assert.Equal(forward.ResolutionFingerprint, reverse.ResolutionFingerprint);
        Assert.Matches("^[0-9a-f]{64}$", forward.ResolutionFingerprint);
    }

    [Fact]
    public void ExecutableRoleWithoutPermissionsRemainsAValidTarget()
    {
        var role = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement, TechnicalRoleOperationTargetScopes.RoleOnly);

        var result = Resolve([role], [], []);

        Assert.Equal(1, Assert.Single(result.Targets).TargetId);
        Assert.Empty(result.EffectiveCapabilities);
        Assert.Empty(result.Warnings);
    }

    [Fact]
    public void EmptyLogicalRoleReturnsWarningWithoutCreatingTarget()
    {
        var role = Role(1, TechnicalRoleMaterializationModes.LogicalContainer);

        var result = Resolve([role], [], []);

        Assert.Empty(result.Targets);
        Assert.Single(result.Warnings);
    }

    [Fact]
    public void IndirectCycleFailsClosedInSpanish()
    {
        var roles = new[]
        {
            Role(1, TechnicalRoleMaterializationModes.LogicalContainer),
            Role(2, TechnicalRoleMaterializationModes.LogicalContainer)
        };

        var error = Assert.Throws<InvalidOperationException>(() => Resolve(
            roles,
            [],
            [],
            [
                Relation(1, 2),
                Relation(2, 1)
            ]));

        Assert.Contains("contiene un ciclo", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PhysicalRelationBetweenDifferentApplicationsFailsClosed()
    {
        var receiving = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement);
        receiving.BusinessApplicationId = 10;
        receiving.ConnectorId = 100;
        var contributing = Role(2, TechnicalRoleMaterializationModes.PlatformEntitlement);
        contributing.BusinessApplicationId = 20;
        contributing.ConnectorId = 100;

        var error = Assert.Throws<InvalidOperationException>(() => Resolve(
            [receiving, contributing],
            [],
            [],
            [Relation(1, 2)]));

        Assert.Contains("misma Aplicación", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PhysicalRolePermissionFromDifferentConnectorFailsClosed()
    {
        var role = Role(1, TechnicalRoleMaterializationModes.PlatformEntitlement);
        role.BusinessApplicationId = 10;
        role.ConnectorId = 100;
        var permission = Permission(20);
        permission.BusinessApplicationId = 10;
        permission.ConnectorId = 200;

        var error = Assert.Throws<InvalidOperationException>(() => Resolve(
            [role],
            [permission],
            [RolePermission(1, 20)]));

        Assert.Contains("mismo Conector", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void LogicalRoleRejectsAnyOwnOperation()
    {
        var role = Role(1, TechnicalRoleMaterializationModes.LogicalContainer);
        var operation = new TechnicalRoleOperation
        {
            Id = 100,
            TechnicalRoleId = 1,
            OperationType = TechnicalPermissionOperationTypes.Grant,
            ConfigurationSource = TechnicalRoleOperationConfigurationSources.Inherited,
            Status = "Active"
        };

        var error = Assert.Throws<InvalidOperationException>(() => Resolve(
            [role],
            [],
            [],
            operations: [operation]));

        Assert.Contains("no admite operaciones propias", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    private TechnicalRoleResolution Resolve(
        IEnumerable<TechnicalRole> roles,
        IEnumerable<TechnicalPermission> permissions,
        IEnumerable<TechnicalRolePermission> rolePermissions,
        IEnumerable<TechnicalRoleComposition>? relations = null,
        IEnumerable<TechnicalRoleOperation>? operations = null,
        IEnumerable<long>? requestedRoleIds = null
    )
    {
        return _resolver.Resolve(
            requestedRoleIds ?? [1],
            TechnicalPermissionOperationTypes.Grant,
            roles,
            permissions,
            rolePermissions,
            relations ?? [],
            operations ?? []);
    }

    private static TechnicalRole Role(
        long id,
        string materializationMode,
        string targetScope = TechnicalRoleOperationTargetScopes.ContentsOnly
    )
    {
        return new()
        {
            Id = id,
            MaterializationMode = materializationMode,
            BusinessApplicationId = materializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement ? 10 : null,
            ConnectorId = materializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement ? 100 : null,
            DefaultTargetScope = targetScope,
            Status = "Active"
        };
    }

    private static TechnicalPermission Permission(long id)
    {
        return new() { Id = id, Status = "Active", BusinessApplicationId = 10, ConnectorId = 100 };
    }

    private static TechnicalRolePermission RolePermission(
        long roleId,
        long permissionId
    )
    {
        return new() { TechnicalRoleId = roleId, TechnicalPermissionId = permissionId };
    }

    private static TechnicalRoleComposition Relation(
        long receivingRoleId,
        long contributingRoleId
    )
    {
        return new()
        {
            ReceivingTechnicalRoleId = receivingRoleId,
            ContributingTechnicalRoleId = contributingRoleId
        };
    }
}
