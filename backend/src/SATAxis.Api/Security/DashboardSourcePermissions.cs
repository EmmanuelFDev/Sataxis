using SATAxis.Application.Auth;

namespace SATAxis.Api.Security;

internal static class DashboardSourcePermissions
{
    internal static readonly string[] Inventory = [
        PersonPermissions.Read, AccountPermissions.Read, TechnicalPlatformPermissions.Read, BusinessApplicationPermissions.Read,
        TechnicalRolePermissions.Read, TechnicalPermissionPermissions.Read, WorkerPermissions.ReadSettings
    ];

    internal static readonly string[] Advanced = [
        PersonPermissions.Read, AccountPermissions.Read, TechnicalPlatformPermissions.Read, BusinessApplicationPermissions.Read,
        CertificationCampaignPermissions.ReadRawCatalog, AccessDeviationPermissions.Read, ChangeTaskPermissions.Read
    ];

    internal static readonly string[] Executive = [
        PersonPermissions.Read, AccountPermissions.Read, TechnicalPlatformPermissions.Read, BusinessApplicationPermissions.Read,
        TechnicalRolePermissions.Read, TechnicalPermissionPermissions.Read,
        CertificationCampaignPermissions.Read, CertificationCampaignRunPermissions.Read, AccessDeviationPermissions.Read,
        ChangeTaskPermissions.Read, ConnectorPermissions.Read, ScheduledJobPermissions.Read,
        AgileTribePermissions.Read, AgileSquadPermissions.Read
    ];
}
