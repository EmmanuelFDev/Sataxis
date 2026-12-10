using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

internal static class AccessImpactPayloadBuilder
{
    internal static Dictionary<string, string> Build(
        Person? person,
        Account account,
        TechnicalRole? role,
        TechnicalPermission? permission,
        Connector connector,
        BusinessApplication? application,
        TechnicalAccessResource? resource,
        IReadOnlyDictionary<string, string> configuration,
        string operation,
        string approvalId,
        string correlationId
    )
    {
        var executor = AccessImpactExecutorSelector.ResolveTechnicalPermission(connector.TechnicalConnection?.Type ?? string.Empty);
        var configuredApplicationCode = executor is AccessImpactExecutorKind.SqlServer or AccessImpactExecutorKind.PowerShell or AccessImpactExecutorKind.CommandLine
            ? configuration.GetValueOrDefault("applicationCode") ?? string.Empty
            : string.Empty;
        var targetCode = permission?.Code ?? role?.Code ?? string.Empty;
        var groupName = resource is not null
            ? ExtractAdGroup(
                resource,
                targetCode
            )
            : string.Empty;
        var sqlRole = resource is not null
            ? ExtractSqlRole(
                resource,
                targetCode
            )
            : string.Empty;
        var payload = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["operation"] = operation,
            ["username"] = account.Username,
            ["accountName"] = account.Username,
            ["samAccountName"] = account.Username,
            ["domain"] = account.Domain ?? configuration.GetValueOrDefault("domainNetbios") ?? configuration.GetValueOrDefault("domain") ?? string.Empty,
            ["employeeNumber"] = person?.EmployeeNumber ?? string.Empty,
            ["displayName"] = person?.FullName ?? string.Empty,
            ["mail"] = person?.Email ?? string.Empty,
            ["email"] = person?.Email ?? string.Empty,
            ["roleCode"] = role?.Code ?? string.Empty,
            ["roleName"] = role?.Name ?? string.Empty,
            ["roleExternalReference"] = role is null ? string.Empty : resource?.ExternalReference ?? string.Empty,
            ["roleObjectPath"] = role is null ? string.Empty : resource?.ResourcePath ?? string.Empty,
            ["permissionCode"] = permission?.Code ?? string.Empty,
            ["permissionName"] = permission?.Name ?? string.Empty,
            ["permissionExternalReference"] = resource?.ExternalReference ?? string.Empty,
            ["permissionObjectPath"] = resource?.ResourcePath ?? string.Empty,
            ["remediationKey"] = resource?.ExternalReference ?? string.Empty,
            ["technicalAccessResourceId"] = resource?.Id.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty,
            ["resourceExternalReference"] = resource?.ExternalReference ?? string.Empty,
            ["resourceExternalReferenceType"] = resource?.ExternalReferenceType ?? string.Empty,
            ["resourceExternalScope"] = resource?.ExternalScope ?? string.Empty,
            ["resourcePath"] = resource?.ResourcePath ?? string.Empty,
            ["resolvedResourceExternalReference"] = resource?.ResolvedExternalReference ?? string.Empty,
            ["resolvedResourceExternalReferenceType"] = resource?.ResolvedExternalReferenceType ?? string.Empty,
            ["resolvedResourcePath"] = resource?.ResolvedResourcePath ?? string.Empty,
            ["groupName"] = groupName,
            ["adGroup"] = groupName,
            ["sqlRole"] = sqlRole,
            ["applicationCode"] = application?.Code ?? configuredApplicationCode,
            ["applicationName"] = application?.Name ?? string.Empty,
            ["ldapServer"] = configuration.GetValueOrDefault("ldapServer") ?? configuration.GetValueOrDefault("host") ?? string.Empty,
            ["baseDn"] = configuration.GetValueOrDefault("baseDn") ?? string.Empty,
            ["connectorCode"] = connector.Code,
            ["approvalId"] = approvalId,
            ["correlationId"] = correlationId,
            ["previousStatus"] = "Unknown",
            ["previousEmployeeNumber"] = string.Empty,
            ["previousValidFrom"] = string.Empty,
            ["previousValidTo"] = string.Empty
        };

        foreach (var parameter in configuration)
        {
            payload.TryAdd(
                parameter.Key,
                parameter.Value
            );
        }

        return payload;
    }

    private static string ExtractAdGroup(
        TechnicalAccessResource resource,
        string fallbackCode
    )
    {
        var source = !string.IsNullOrWhiteSpace(resource.ExternalReference)
            ? resource.ExternalReference
            : resource.ResourcePath;

        if (string.IsNullOrWhiteSpace(source))
        {
            return fallbackCode;
        }

        source = source.Replace(
            "AD:GROUPS:",
            string.Empty,
            StringComparison.OrdinalIgnoreCase
        );
        source = source.Replace(
            "AD:",
            string.Empty,
            StringComparison.OrdinalIgnoreCase
        );

        char[] separators =
        [
            '|',
            ';',
            ',',
            '\n'
        ];
        var separator = source.IndexOfAny(separators);

        return separator > 0
            ? source[..separator].Trim()
            : source.Trim();
    }

    private static string ExtractSqlRole(
        TechnicalAccessResource resource,
        string fallbackCode
    )
    {
        var source = resource.ExternalReference ?? string.Empty;
        var marker = source.IndexOf(
            "SQL:",
            StringComparison.OrdinalIgnoreCase
        );

        if (marker >= 0)
        {
            return source[(marker + 4)..].Trim();
        }

        if (!string.IsNullOrWhiteSpace(resource.ExternalReference))
        {
            return resource.ExternalReference.Trim();
        }

        if (!string.IsNullOrWhiteSpace(resource.ResourcePath))
        {
            return resource.ResourcePath.Trim();
        }

        return fallbackCode;
    }
}
