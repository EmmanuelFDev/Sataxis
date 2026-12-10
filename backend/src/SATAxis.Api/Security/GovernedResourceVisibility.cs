using SATAxis.Application.Auth;
using SATAxis.Domain.Entities;

namespace SATAxis.Api.Security;

internal static class GovernedResourceVisibility
{
    internal static string? ReadPermission(string canonicalType) => canonicalType switch
    {
        "Tribe" => AgileTribePermissions.Read,
        "Squad" => AgileSquadPermissions.Read,
        "Chapter" => AgileChapterPermissions.Read,
        "Guild" => AgileGuildPermissions.Read,
        "AgileStructureRoleConfiguration" => AgileRolePermissions.Read,
        "PersonOrganizationalAssignment" or "PersonAdditionalLaborRoleAssignment" or "PersonAgileRoleAssignment" => PersonPermissions.Read,
        "OrganizationUnitPosition" or "OrganizationUnitPositionLaborRole" => OrganizationUnitPermissions.Read,
        "PositionLaborRole" => PositionPermissions.Read,
        "AccountTechnicalConnection" => AccountPermissions.Read,
        "ApplicationConnectorAccountRecipient" or "AccountRecipientRetentionPolicy" => AccountPermissions.ReadRecipients,
        "BusinessApplicationConnector" => BusinessApplicationPermissions.Read,
        "CertificationCampaignRun" => CertificationCampaignRunPermissions.Read,
        "AccessChangeTask" or "AccessRemediationTask" => ChangeTaskPermissions.Read,
        _ => ResourcePermissionCatalog.Assignable.FirstOrDefault(permission =>
            permission.Key.Equals(ResourcePermissionCatalog.Key(canonicalType, "Read"), StringComparison.OrdinalIgnoreCase))?.Key
    };

    internal static bool CanRead(string canonicalType, IEnumerable<string> grants, IReadOnlyList<string> roles)
    {
        if (ReadPermission(canonicalType) is { } permission) return grants.Contains(permission, StringComparer.Ordinal);

        return false;
    }
}
