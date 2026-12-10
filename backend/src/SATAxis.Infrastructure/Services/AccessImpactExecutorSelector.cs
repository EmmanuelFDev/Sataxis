using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class AccessImpactExecutorSelector
{
    private static readonly IReadOnlyDictionary<string, AccessImpactExecutorKind> TechnicalPermissionExecutors =
        new Dictionary<string, AccessImpactExecutorKind>(StringComparer.OrdinalIgnoreCase)
        {
            [TechnicalConnectionTypes.ActiveDirectoryLdap] = AccessImpactExecutorKind.ActiveDirectoryLdap,
            [TechnicalConnectionTypes.SqlServer] = AccessImpactExecutorKind.SqlServer,
            [TechnicalConnectionTypes.GenericOdbc] = AccessImpactExecutorKind.Odbc,
            [TechnicalConnectionTypes.SapRoles] = AccessImpactExecutorKind.SapRoles,
            [TechnicalConnectionTypes.SapHana] = AccessImpactExecutorKind.SapRoles,
            [TechnicalConnectionTypes.PowerShell] = AccessImpactExecutorKind.PowerShell,
            [TechnicalConnectionTypes.CommandLine] = AccessImpactExecutorKind.CommandLine
        };

    private static readonly IReadOnlyDictionary<string, AccessImpactExecutorKind> ExternalAccountResolutionExecutors =
        new Dictionary<string, AccessImpactExecutorKind>(StringComparer.OrdinalIgnoreCase)
        {
            ["ActiveDirectory"] = AccessImpactExecutorKind.ActiveDirectoryLdap,
            ["Sql"] = AccessImpactExecutorKind.SqlServer,
            ["PowerShell"] = AccessImpactExecutorKind.PowerShell,
            ["CommandLine"] = AccessImpactExecutorKind.CommandLine
        };

    internal static AccessImpactExecutorKind ResolveTechnicalPermission(
        string connectorType
    )
    {
        return TechnicalPermissionExecutors.TryGetValue(
            connectorType,
            out var executor
        )
            ? executor
            : AccessImpactExecutorKind.Unavailable;
    }

    internal static AccessImpactExecutorKind ResolveExternalAccount(
        string? configuredExecutorType,
        string connectorType
    )
    {
        if (!TechnicalPermissionExecutors.ContainsKey(connectorType))
        {
            return AccessImpactExecutorKind.Unavailable;
        }

        var configured = configuredExecutorType?.Trim() ?? string.Empty;
        if (connectorType == TechnicalConnectionTypes.GenericOdbc)
            return configured.Length == 0 || configured.Equals("Connector", StringComparison.OrdinalIgnoreCase)
                ? AccessImpactExecutorKind.Odbc : AccessImpactExecutorKind.Unavailable;
        if (configured.Length > 0
            && !configured.Equals("Connector", StringComparison.OrdinalIgnoreCase))
        {
            return ExternalAccountResolutionExecutors.TryGetValue(
                configured,
                out var configuredExecutor
            )
                ? configuredExecutor
                : AccessImpactExecutorKind.Unavailable;
        }

        return connectorType switch
        {
            TechnicalConnectionTypes.ActiveDirectoryLdap => AccessImpactExecutorKind.ActiveDirectoryLdap,
            TechnicalConnectionTypes.SqlServer => AccessImpactExecutorKind.SqlServer,
            TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana => AccessImpactExecutorKind.SapRoles,
            TechnicalConnectionTypes.PowerShell => AccessImpactExecutorKind.PowerShell,
            TechnicalConnectionTypes.CommandLine => AccessImpactExecutorKind.CommandLine,
            _ => AccessImpactExecutorKind.Unavailable
        };
    }
}
