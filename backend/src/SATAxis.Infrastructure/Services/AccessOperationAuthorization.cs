using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

/// <summary>La intención aprobada es independiente de los comandos y parámetros usados para cumplirla.</summary>
internal static class AccessOperationAuthorization
{
    internal static string RoleScopeFingerprint(TechnicalRoleResolution resolution)
    {
        static string[] Paths(IReadOnlyList<IReadOnlyList<TechnicalRoleResolutionStep>> paths) => paths
            .Select(path => string.Join("/", path.Select(step => $"{step.TechnicalRoleId}:{step.RelationKindToNext}")))
            .Order(StringComparer.Ordinal).ToArray();
        var scope = JsonSerializer.Serialize(new
        {
            resolution.OperationType,
            RequestedRoleIds = resolution.RequestedRoleIds.Order().ToArray(),
            Targets = resolution.Targets.OrderBy(x => x.TargetKind, StringComparer.Ordinal).ThenBy(x => x.TargetId)
                .Select(x => new { x.TargetKind, x.TargetId, Paths = Paths(x.Paths) }),
            Capabilities = resolution.EffectiveCapabilities.OrderBy(x => x.TechnicalPermissionId)
                .Select(x => new { x.TechnicalPermissionId, Paths = Paths(x.Paths) })
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scope)));
    }

    internal static string DefinitionFingerprint(Connector? connector, TechnicalPermission? permission, TechnicalRole? role)
    {
        var mechanismId = permission?.AccessMechanismId ?? role?.AccessMechanismId;
        var mechanism = connector is null ? null : ConnectorAccessMechanisms.Read(connector).SingleOrDefault(x => x.Id == mechanismId);
        var definition = JsonSerializer.Serialize(new
        {
            ResourceId = permission?.TechnicalAccessResourceId ?? role?.TechnicalAccessResourceId,
            Action = permission?.Action ?? role?.Action,
            AccessRight = permission?.AccessRight ?? role?.AccessRight,
            AccessMechanismId = mechanismId,
            MechanismKind = mechanism?.Kind,
            connector?.TechnicalConnectionId,
            ConnectionType = connector?.TechnicalConnection.Type,
            AccountIdType = connector is null ? null : ConnectorAccountIdentification.From(connector, 0).ExternalAccountIdType
        });
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(definition)));
    }

    internal static bool HasSameIntent(string previousJson, string currentJson)
    {
        try
        {
            var previous = Intent(JsonNode.Parse(previousJson) as JsonObject);
            var current = Intent(JsonNode.Parse(currentJson) as JsonObject);
            return previous is not null && current is not null && JsonNode.DeepEquals(previous, current);
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException) { return false; }
    }

    private static JsonObject? Intent(JsonObject? snapshot)
    {
        if (snapshot is null) return null;
        var operation = snapshot["EffectiveOperation"] as JsonObject ?? snapshot;
        if (operation["AuthorizationFingerprint"] is not JsonValue fingerprint
            || !fingerprint.TryGetValue<string>(out var value) || string.IsNullOrWhiteSpace(value)) return null;
        if (operation["Operation"] is not JsonValue action || !action.TryGetValue<string>(out var actionName)
            || string.IsNullOrWhiteSpace(actionName)
            || operation["TargetKind"] is not JsonValue kind || !kind.TryGetValue<string>(out var kindName)
            || kindName is not ("TechnicalRole" or "TechnicalPermission")
            || operation["TargetId"] is not JsonValue target || !target.TryGetValue<long>(out var targetId) || targetId <= 0
            || operation["ConnectorId"] is not JsonValue connector || !connector.TryGetValue<long>(out var connectorId) || connectorId <= 0)
            return null;
        var roleScope = snapshot["RoleResolution"]?["AuthorizationFingerprint"]?.GetValue<string>();
        if (snapshot.ContainsKey("RoleResolution") && string.IsNullOrWhiteSpace(roleScope)) return null;
        return new JsonObject
        {
            ["Operation"] = operation["Operation"]?.DeepClone(),
            ["TargetKind"] = operation["TargetKind"]?.DeepClone(),
            ["TargetId"] = operation["TargetId"]?.DeepClone(),
            ["ConnectorId"] = operation["ConnectorId"]?.DeepClone(),
            ["AuthorizationFingerprint"] = value,
            [OdbcOperationDestination.SnapshotProperty] = snapshot[OdbcOperationDestination.SnapshotProperty]?.DeepClone(),
            ["RoleScopeFingerprint"] = roleScope
        };
    }
}
