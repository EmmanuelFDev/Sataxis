using SATAxis.Application.Auth;

namespace SATAxis.Infrastructure.Operations;

// Traduce concesiones y requisitos capturados antes de retirar la autorización común.
internal static class LegacySecurityPermissions
{
    internal const string RetiredKey = "SecurityAdministration.ManagePrivilegedAccess";

    private static readonly HashSet<string> FormerlyGated =
    [
        SysUserPermissions.Create, SysUserPermissions.UpdateAttributes, SysUserPermissions.Activate,
        SysUserPermissions.Deactivate, SysUserPermissions.Delete, SysUserPermissions.UpdateAuthentication,
        SysUserPermissions.UpdateSystemAssignments,
        SysGroupPermissions.Create, SysGroupPermissions.UpdateAttributes, SysGroupPermissions.Activate,
        SysGroupPermissions.Deactivate, SysGroupPermissions.Delete, SysGroupPermissions.UpdateSystemRoles,
        SysRolePermissions.Create, SysRolePermissions.UpdateAttributes, SysRolePermissions.Activate,
        SysRolePermissions.Deactivate, SysRolePermissions.Delete, SysRolePermissions.UpdateSystemPermissions
    ];

    // La actualización 012 agregó estas concesiones sin cambiar la versión de las fichas.
    private static readonly HashSet<string> AddedByAuthorizationMigration =
    [
        CertificationCampaignPermissions.ReadAcrossCompanies, CertificationCampaignPermissions.ManageWithinCompany,
        CertificationCampaignPermissions.ManageAcrossCompanies, CertificationCampaignRunPermissions.AnnotateOtherVerifiers,
        CertificationCampaignRunPermissions.VerifyOtherVerifiers, TechnicalConnectionPermissions.UpdateAuthenticationConnection,
        AccessOperationPermissions.ReceiveMissingReasonAlerts, ConfigurationPermissions.VerifyInstallerConnectivity,
        SysRolePermissions.Create, SysRolePermissions.Activate, SysGroupPermissions.Create, SysGroupPermissions.Activate
    ];

    internal static bool IsSpecificSecurityWrite(string key) => FormerlyGated.Contains(key);

    internal static string[] ProjectRoleGrants(IReadOnlyCollection<string> keys)
    {
        var hadAuthority = keys.Contains(RetiredKey, StringComparer.Ordinal);
        return keys.Where(key => key != RetiredKey && (hadAuthority || !FormerlyGated.Contains(key))).ToArray();
    }

    internal static bool WasAddedByAuthorizationMigration(string key) => AddedByAuthorizationMigration.Contains(key);
}
