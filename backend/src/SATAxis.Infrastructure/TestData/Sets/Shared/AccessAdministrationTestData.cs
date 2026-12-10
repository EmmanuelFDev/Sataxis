using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.TestData.Sets.Shared;

internal static class AccessAdministrationTestData
{
    internal const string CriticalGroup = "GrupoCritico";
    internal const string CriticalGroupPermissionCode = "AD - " + CriticalGroup;
    internal const string CriticalGroupResourceCode = "RES-" + CriticalGroup;
    internal const string CriticalTestRoleCode = "RLAB_CRITICO_PRUEBA";
    private const string ChangeApproverMenuPermissions =
        """
        {"version":3,"permissions":[{"menuKey":"access-change-approve","view":false,"create":false,"edit":false,"delete":false,"decide":true},{"menuKey":"access-change-tasks","view":true,"create":false,"edit":false,"delete":false,"dispatch":true,"retryDispatch":true,"withdraw":true}]}
        """;
    private static readonly string[] ChangeApproverPermissionKeys =
    [
        ChangeTaskPermissions.Read,
        ChangeTaskPermissions.Dispatch,
        ChangeTaskPermissions.RetryDispatch,
        ChangeTaskPermissions.Withdraw
    ];

    internal static IReadOnlyList<SystemRoleTestUser> BuiltInRoleUsers { get; } =
    [
        new("administrador", "Administrador IAM / Seguridad", SysRoleCodes.IamAdministrator),
        new("responsableaplicacion", "Responsable de aplicación", SysRoleCodes.ApplicationOwner),
        new("responsablearea", "Responsable de área", SysRoleCodes.AreaManager),
        new("certificador", "Certificador", SysRoleCodes.Certifier),
        new("remediador", "Remediador", SysRoleCodes.Remediator),
        new("auditor", "Auditor", SysRoleCodes.Auditor),
        new("operadorconectores", "Operador de Conectores", SysRoleCodes.ConnectorOperator),
        new("usuario", "Usuario de consulta", SysRoleCodes.ReadOnlyUser)
    ];

    internal static SystemRoleTestUser CreateChangeApproverUser(string roleCode) =>
        new("aprobadorcambios", "Aprobador de cambios", roleCode);

    internal static bool SynchronizeChangeApprover(SysRole role)
    {
        var changed = role.Name != "Aprobador de cambios"
            || role.Description != "Permite decidir aprobaciones y consultar, despachar, reintentar el despacho y retirar tareas de cambio."
            || role.SysMenuPermissionsJson != ChangeApproverMenuPermissions
            || role.IsSystemRole
            || !role.IsActive;
        role.Name = "Aprobador de cambios";
        role.Description = "Permite decidir aprobaciones y consultar, despachar, reintentar el despacho y retirar tareas de cambio.";
        role.SysMenuPermissionsJson = ChangeApproverMenuPermissions;
        role.TaskPermissionKeys = ChangeApproverPermissionKeys;
        role.IsSystemRole = false;
        role.IsActive = true;
        return changed;
    }

    internal static SysRole CreateChangeApprover(Guid publicId, string code)
    {
        var role = new SysRole { PublicId = publicId, Code = code };
        SynchronizeChangeApprover(role);
        return role;
    }

    internal static IEnumerable<SysRoleResourcePermission> ChangeApproverGrants(SysRole role)
    {
        return ChangeApproverPermissionKeys.Select(key => new SysRoleResourcePermission
        {
            SysRoleId = role.Id,
            PermissionKey = key
        });
    }

    internal static SysGroup[] CreateChangeApproverGroups(Func<string, Guid> publicIdFor)
    {
        return
        [
            CreateGroup("SATAXIS_TEST_CRITICAL_ACCESS_APPROVERS", "Aprobadores Accesos Críticos"),
            CreateGroup("SATAXIS_TEST_TRANSFER_APPROVERS", "Aprobadores Traslados")
        ];

        SysGroup CreateGroup(string code, string name) => new()
        {
            PublicId = publicIdFor(code),
            Code = code,
            Name = name,
            GroupSource = SysGroupSources.Internal,
            IsActive = true
        };
    }

    internal static LaborRole CreateCriticalTestRole(Guid publicId) => new()
    {
        PublicId = publicId,
        Code = CriticalTestRoleCode,
        Name = "Rol Crítico Prueba",
        Criticality = "Critical",
        Status = "Active"
    };
}

internal sealed record SystemRoleTestUser(string Username, string DisplayName, string RoleCode)
{
    internal string Email => $"{Username}@sataxis.test";
}
