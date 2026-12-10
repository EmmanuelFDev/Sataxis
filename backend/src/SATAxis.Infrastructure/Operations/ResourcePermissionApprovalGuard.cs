using System.Text.Json;
using SATAxis.Application.Auth;
using SATAxis.Application.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class ResourcePermissionApprovalGuard
{
    internal const string PayloadProperty = "requiredResourcePermissionKeys";

    internal static async Task RequireRequesterAsync(SataxisDbContext db, string payload, long? requesterId, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(payload);
        var required = ReadRequirements(document.RootElement);
        if (required is not null)
            await RequireCurrentAsync(db, requesterId, required, ct);
    }

    // El llamador ya verificó que los flujos aprobados corresponden a este payload.
    internal static async Task RequireExecutionWithoutApprovalAsync(SataxisDbContext db, string payload,
        long? requesterId, CancellationToken ct)
    {
        using var document = JsonDocument.Parse(payload);
        var hasApproval = RequiresApproval(document.RootElement);
        var required = ReadRequirements(document.RootElement, hasApproval);
        if (required is not null && !hasApproval)
            await RequireCurrentAsync(db, requesterId, required, ct);
    }

    private static bool RequiresApproval(JsonElement payload) =>
        payload.TryGetProperty("requiredApprovalCount", out var count)
        && count.TryGetInt32(out var value) && value > 0;

    private static string[]? ReadRequirements(JsonElement payload, bool allowRetiredReconciliation = false)
    {
        if (!payload.TryGetProperty(PayloadProperty, out var property) || property.ValueKind == JsonValueKind.Null) return null;
        var keys = property.ValueKind == JsonValueKind.Array ? property.Deserialize<string[]>() : null;
        if (keys is null || keys.Length == 0 || keys.Distinct(StringComparer.Ordinal).Count() != keys.Length)
            throw InvalidRequirements();
        if (keys.Contains(LegacySecurityPermissions.RetiredKey, StringComparer.Ordinal))
        {
            if (!keys.Any(LegacySecurityPermissions.IsSpecificSecurityWrite))
                throw InvalidRequirements();
            keys = keys.Where(key => key != LegacySecurityPermissions.RetiredKey).ToArray();
        }
        // Las reconciliaciones manuales retiradas pueden conservar una autorización ya aprobada.
        if (keys.Any(key => !ResourcePermissionCatalog.IsAssignable(key) &&
            !(allowRetiredReconciliation && key is ("Position.SynchronizeAccess" or "TechnicalRole.SynchronizeAccess"))))
            throw InvalidRequirements();
        return keys;
    }

    private static ResourceVersionConflictException InvalidRequirements() =>
        new("La propuesta no conserva permisos por recurso válidos. Revisá la solicitud.");

    private static async Task RequireCurrentAsync(SataxisDbContext db, long? requesterId, string[] required, CancellationToken ct)
    {
        var granted = requesterId.HasValue ? await ResourcePermissionEvaluator.ReadForRequesterAsync(db, requesterId.Value, ct) : [];
        if (required.Any(key => !granted.Contains(key, StringComparer.Ordinal)))
            throw new ResourceVersionConflictException("La persona solicitante ya no tiene todos los permisos para este cambio. Revisá la solicitud antes de continuar.");
    }
}
