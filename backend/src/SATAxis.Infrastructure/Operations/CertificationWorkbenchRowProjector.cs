using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class CertificationWorkbenchRowProjector
{
    internal static Dictionary<string, object?> ProjectConnector(
        Connector connector
    )
    {
        return new Dictionary<string, object?>
        {
            ["id"] = connector.PublicId,
            ["code"] = connector.Code,
            ["name"] = connector.Name,
            ["status"] = connector.Status,
            ["type"] = connector.TechnicalConnection.Type,
            ["supportsRemediation"] = connector.SupportsRemediation
        };
    }

    internal static Dictionary<string, object?> ProjectBusinessApplication(
        BusinessApplication application
    )
    {
        return new Dictionary<string, object?>
        {
            ["id"] = application.PublicId,
            ["code"] = application.Code,
            ["name"] = application.Name,
            ["status"] = application.Status,
            ["criticality"] = application.Criticality
        };
    }

    internal static Dictionary<string, object?> ProjectRole(
        TechnicalRole role
    )
    {
        return new Dictionary<string, object?>
        {
            ["id"] = role.PublicId,
            ["code"] = role.Code,
            ["name"] = role.Name,
            ["status"] = role.Status,
            ["criticality"] = role.Criticality
        };
    }

    internal static Dictionary<string, object?> ProjectPermission(
        TechnicalPermission permission
    )
    {
        return new Dictionary<string, object?>
        {
            ["id"] = permission.PublicId,
            ["code"] = permission.Code,
            ["name"] = permission.Name,
            ["status"] = permission.Status,
            ["criticality"] = permission.Criticality,
            ["isCritical"] = permission.Criticality == "Critical"
                             || permission.Criticality == "Crítico"
                             || permission.Criticality == "Critico"
        };
    }
}
