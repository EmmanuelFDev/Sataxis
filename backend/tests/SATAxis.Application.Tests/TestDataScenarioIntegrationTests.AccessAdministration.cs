using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TestData;
using SATAxis.Application.TestData.Sets.Demo;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.TestData.Sets.Shared;

namespace SATAxis.Application.Tests;

public sealed partial class TestDataScenarioIntegrationTests
{
    private static void AssertChangeApproverPermissions(SysRole role)
    {
        Assert.Equal("Aprobador de cambios", role.Name);
        Assert.True(role.IsActive);
        Assert.True(SysMenuPermissionsDocument.IsValid(role.SysMenuPermissionsJson));
        using var document = JsonDocument.Parse(role.SysMenuPermissionsJson);
        Assert.Equal(SysMenuPermissionsDocument.ChangePermissionVersion, document.RootElement.GetProperty("version").GetInt32());
        Assert.Equal(2, document.RootElement.GetProperty("permissions").GetArrayLength());
        Assert.DoesNotContain(role.TaskPermissionKeys, key => key.StartsWith("Approval.Decide", StringComparison.Ordinal));
        Assert.True(NotificationAccessPolicy.CanView([role], SysMenuPermissionsDocument.ChangeTasks));
        Assert.All(new[] { "dispatch", "retryDispatch", "withdraw" }, action =>
            Assert.True(NotificationAccessPolicy.AllowsChangeTaskAction([role], action)));
    }

    private static async Task AssertChangeApproverGroupsAsync(SataxisDbContext db, SysRole role, bool isDemo)
    {
        var groups = new[]
        {
            (Code: "SATAXIS_TEST_CRITICAL_ACCESS_APPROVERS", Name: "Aprobadores Accesos Críticos"),
            (Code: "SATAXIS_TEST_TRANSFER_APPROVERS", Name: "Aprobadores Traslados")
        };
        foreach (var (code, name) in groups)
        {
            var group = await db.SysGroups.AsNoTracking().SingleAsync(x => x.Code == code);
            Assert.Equal(name, group.Name);
            Assert.Equal(SysGroupSources.Internal, group.GroupSource);
            Assert.True(group.IsActive);
            Assert.Equal(isDemo ? DemoTestDataPublicIds.For<SysGroup>(code)
                : TestDataPublicIds.For<SysGroup>(code), group.PublicId);

            var roleAssignment = await db.SysGroupRoles.AsNoTracking().SingleAsync(x => x.SysGroupId == group.Id);
            Assert.Equal(role.Id, roleAssignment.SysRoleId);
            Assert.False(roleAssignment.IsSystemAssignment);

            var members = await db.SysUserGroups.AsNoTracking()
                .Where(x => x.SysGroupId == group.Id)
                .OrderBy(x => x.SysUser!.Username)
                .Select(x => new { x.SysUser!.Username, x.Source })
                .ToArrayAsync();
            Assert.Equal(new[] { "jgarcia", "macosta" }, members.Select(x => x.Username));
            Assert.All(members, member => Assert.Equal(SysGroupSources.Internal, member.Source));
        }
    }

    private static async Task AssertCriticalGroupCatalogAsync(SataxisDbContext db, bool isDemo)
    {
        var permission = await db.TechnicalPermissions.AsNoTracking()
            .Include(x => x.BusinessApplication).Include(x => x.Connector)
            .Include(x => x.TechnicalAccessResource).ThenInclude(x => x!.TechnicalConnection)
            .SingleAsync(x => x.Code == AccessAdministrationTestData.CriticalGroupPermissionCode);
        Assert.Equal("AD - GrupoCritico", permission.Name);
        Assert.Equal("AD_EMPRESARIAL", permission.BusinessApplication!.Code);
        Assert.Equal("AD_NOVA", permission.Connector!.Code);
        Assert.Equal("Critical", permission.Criticality);
        Assert.Equal("Active", permission.Status);
        Assert.Equal("AdGroupMembership", permission.Action);
        Assert.Empty(permission.AccessRight);
        Assert.Empty(permission.Description);
        Assert.Null(permission.AccessMechanismId);
        var resource = Assert.IsType<TechnicalAccessResource>(permission.TechnicalAccessResource);
        Assert.Equal("RES-GrupoCritico", resource.Code);
        Assert.Equal(isDemo ? "GrupoCritico" : "GrupoCritico_PR1", resource.ExternalReference);
        Assert.Equal("SamAccountName", resource.ExternalReferenceType);
        Assert.Equal(TechnicalAccessResourceTypes.ActiveDirectoryGroup, resource.ResourceType);
        Assert.Equal("AD_NOVA_CONNECTION", resource.TechnicalConnection!.Code);
        Assert.Equal(isDemo ? DemoTestDataPublicIds.For<TechnicalPermission>("AD_EMPRESARIAL", "GrupoCritico")
            : TestDataPublicIds.For<TechnicalPermission>("AD_EMPRESARIAL", "PR1_GrupoCritico"), permission.PublicId);
        Assert.Equal(isDemo ? DemoTestDataPublicIds.For<TechnicalAccessResource>("AD_EMPRESARIAL", "RES-GrupoCritico")
            : TestDataPublicIds.For<TechnicalAccessResource>("AD_EMPRESARIAL", "RES-PR1_GrupoCritico"), resource.PublicId);
        Assert.Null(resource.BusinessApplicationId);
        Assert.Null(resource.ParentTechnicalAccessResourceId);
        Assert.Null(resource.ExternalScope);
        Assert.Null(resource.ResourcePath);
        var operations = await db.TechnicalPermissionOperations.AsNoTracking()
            .Where(x => x.TechnicalPermissionId == permission.Id).ToArrayAsync();
        Assert.Equal(new[] { "Grant", "Query", "Revoke", "Rollback", "Verify" },
            operations.Select(x => x.OperationType).Order().ToArray());
        Assert.All(operations, operation =>
        {
            Assert.Equal(TechnicalPermissionExecutionModes.InheritConnector, operation.ExecutionMode);
            Assert.Equal("Active", operation.Status);
            Assert.Null(operation.CommandTemplate);
            Assert.Null(operation.TimeoutSeconds);
            Assert.Null(operation.MaxRetries);
            Assert.Null(operation.IdempotencyMode);
        });

        var laborRole = await db.LaborRoles.AsNoTracking()
            .SingleAsync(x => x.Code == "RLAB_CRITICO_PRUEBA");
        Assert.Equal("Rol Crítico Prueba", laborRole.Name);
        Assert.Equal("Critical", laborRole.Criticality);
        var requirement = await db.LaborRoleTechnicalPermissionRequirements.AsNoTracking()
            .SingleAsync(x => x.LaborRoleId == laborRole.Id || x.TechnicalPermissionId == permission.Id);
        Assert.Equal(laborRole.Id, requirement.LaborRoleId);
        Assert.Equal(permission.Id, requirement.TechnicalPermissionId);
        Assert.False(await db.LaborRoleTechnicalRoleRequirements.AnyAsync(x => x.LaborRoleId == laborRole.Id));
        Assert.False(await db.PersonAdditionalLaborRoleAssignments.AnyAsync(x => x.LaborRoleId == laborRole.Id));
        Assert.False(await db.PositionLaborRoles.AnyAsync(x => x.LaborRoleId == laborRole.Id));
        Assert.False(await db.OrganizationUnitPositionLaborRoles.AnyAsync(x => x.LaborRoleId == laborRole.Id));
        Assert.False(await db.TechnicalRolePermissions.AnyAsync(x => x.TechnicalPermissionId == permission.Id));
        Assert.False(await db.AgileStructureRoleTechnicalPermissions.AnyAsync(x => x.TechnicalPermissionId == permission.Id));
        Assert.False(await db.AccountTechnicalPermissionAssignments.AnyAsync(x => x.TechnicalPermissionId == permission.Id));
    }
}
