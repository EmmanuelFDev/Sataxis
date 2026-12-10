using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Conserva la fotografía de destinos programados como evidencia de la intención original.</summary>
internal sealed record TemporalAccessDestinationBinding(long? RoleId, long? PermissionId, long? ApplicationId,
    long? ConnectorId, long? ConnectionId, long? PlatformId, long? ResourceId, long? ResourceConnectionId,
    string? ExternalReference, string? ExternalReferenceType, string Action, Guid? MechanismId, string RoleScope)
{
    internal const string ResultProperty = "temporalDestinationBindings";

    internal static async Task CaptureAsync(SataxisDbContext db, ExecutionQueueItem root, CancellationToken ct)
    {
        var result = await BindAsync(db, root.ResultJson, append: false, ct);
        if (result is null) return;
        root.ResultJson = result;
        await db.SaveChangesAsync(ct);
    }

    internal static async Task<string> CaptureResultAsync(SataxisDbContext db, string resultJson, CancellationToken ct)
        => await BindAsync(db, resultJson, append: false, ct) ?? resultJson;

    internal static async Task<string> AppendMissingAsync(SataxisDbContext db, string resultJson, CancellationToken ct)
        => (await BindAsync(db, resultJson, append: true, ct))!;

    private static async Task<string?> BindAsync(SataxisDbContext db, string resultJson, bool append, CancellationToken ct)
    {
        var result = JsonNode.Parse(resultJson)!.AsObject();
        if (!append && result.ContainsKey(ResultProperty)) return null;
        var bindings = append
            ? result[ResultProperty]?.DeepClone() as JsonArray
                ?? throw new InvalidOperationException("La programación no conserva sus destinos físicos originales.")
            : new JsonArray();
        var existing = bindings.Deserialize<TemporalAccessDestinationBinding[]>() ?? [];
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(resultJson)
            ?? throw new InvalidOperationException("La vigencia no conserva su alcance físico original.");
        var scopes = new Dictionary<long, PolicyAccessReconciliationScope>();
        foreach (var (personId, scope) in checkpoint.PersonScopes)
            scopes[personId] = scope.AccountIds is not null ? scope : scope with
            {
                AccountIds = await db.Accounts.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => x.PersonId == personId && !x.IsDeleted).Select(x => x.Id)
                    .Union(from recipient in db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                        join identity in db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
                            on recipient.AccountTechnicalConnectionId equals identity.Id
                        where !recipient.IsDeleted && !identity.IsDeleted && recipient.PersonId == personId
                        select identity.AccountId).Distinct().ToArrayAsync(ct)
            };
        checkpoint = checkpoint with { PersonScopes = scopes };
        if (!append)
        {
            var independent = await FormalDirectPermissionPartition.CaptureAsync(db, checkpoint, ct);
            if (independent.Length > 0)
                checkpoint = checkpoint with { IndependentFormalPermissionIds = independent };
        }
        result = JsonNode.Parse(checkpoint.Write(resultJson))!.AsObject();
        var roleIds = scopes.Values.SelectMany(x => x.TechnicalRoleIds)
            .Except(existing.Where(x => x.RoleId.HasValue).Select(x => x.RoleId!.Value)).ToArray();
        var permissionIds = scopes.Values.SelectMany(x => x.TechnicalPermissionIds)
            .Except(existing.Where(x => x.PermissionId.HasValue).Select(x => x.PermissionId!.Value)).ToArray();
        if (roleIds.Length > 0 || permissionIds.Length > 0)
        {
            foreach (var binding in await ReadAsync(db, roleIds, permissionIds, ct))
                bindings.Add(JsonSerializer.SerializeToNode(binding));
        }
        result[ResultProperty] = bindings;
        return result.ToJsonString();
    }

    internal static void Copy(ExecutionQueueItem from, ExecutionQueueItem to, bool required = false)
    {
        var original = JsonNode.Parse(from.ResultJson)!.AsObject();
        var result = JsonNode.Parse(to.ResultJson)!.AsObject();
        if (original.TryGetPropertyValue(ResultProperty, out var bindings))
        {
            if (required && bindings is not JsonArray)
                throw new InvalidOperationException("La programación no conserva una definición válida de sus destinos físicos.");
            result[ResultProperty] = bindings?.DeepClone();
        }
        else if (required)
            throw new InvalidOperationException("La programación no conserva la identidad física de sus destinos; no puede reconstruirse al ejecutarla.");
        to.ResultJson = result.ToJsonString();
        if (PolicyAccessReconciliationCheckpoint.Read(to.ResultJson) is { EntityType: nameof(PersonOrganizationalAssignment) } target)
        {
            var independence = PolicyAccessReconciliationCheckpoint.Read(from.ResultJson)?.IndependentFormalPermissionIds;
            if (target.IndependentFormalPermissionIds is not null || independence is not null)
                to.ResultJson = (target with { IndependentFormalPermissionIds = independence }).Write(to.ResultJson);
        }
    }

    internal static async Task RequireUnchangedAsync(SataxisDbContext db, string resultJson,
        PolicyAccessReconciliationScope scope, CancellationToken ct, string operation = "corrección de vigencia Agile")
    {
        var bindings = JsonNode.Parse(resultJson)?[ResultProperty]?.Deserialize<TemporalAccessDestinationBinding[]>()
            ?? throw new InvalidOperationException($"La {operation} no conserva sus destinos físicos originales.");
        var roles = scope.TechnicalRoleIds.ToHashSet();
        var permissions = scope.TechnicalPermissionIds.ToHashSet();
        var authorized = bindings.Where(x => x.RoleId is long role && roles.Contains(role)
            || x.PermissionId is long permission && permissions.Contains(permission)).ToHashSet();
        var current = await ReadAsync(db, roles.ToArray(), permissions.ToArray(), ct);
        if (authorized.Count != roles.Count + permissions.Count || !authorized.SetEquals(current))
            throw new InvalidOperationException($"Cambió un destino físico de la {operation}. Revise el destino antes de ejecutar la reconciliación.");
    }

    private static async Task<List<TemporalAccessDestinationBinding>> ReadAsync(SataxisDbContext db,
        long[] roleIds, long[] permissionIds, CancellationToken ct)
    {
        var targets = db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters().Where(x => roleIds.Contains(x.Id) && !x.IsDeleted)
            .Select(x => new { RoleId = (long?)x.Id, PermissionId = (long?)null, ApplicationId = x.BusinessApplicationId,
                ConnectorId = x.ConnectorId, ResourceId = (long?)x.TechnicalAccessResourceId, x.Action, MechanismId = (Guid?)x.AccessMechanismId, RoleScope = x.DefaultTargetScope })
            .Concat(db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters().Where(x => permissionIds.Contains(x.Id) && !x.IsDeleted)
                .Select(x => new { RoleId = (long?)null, PermissionId = (long?)x.Id, ApplicationId = (long?)x.BusinessApplicationId,
                    ConnectorId = (long?)x.ConnectorId, ResourceId = (long?)x.TechnicalAccessResourceId, x.Action, MechanismId = (Guid?)x.AccessMechanismId, RoleScope = string.Empty }));
        return await (from target in targets
            join resource in db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters() on target.ResourceId equals resource.Id into resources
            from resource in resources.DefaultIfEmpty()
            join connector in db.Connectors.AsNoTracking().IgnoreQueryFilters() on target.ConnectorId equals connector.Id into connectors
            from connector in connectors.DefaultIfEmpty()
            join connection in db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters() on (connector == null ? (long?)null : connector.TechnicalConnectionId) equals connection.Id into connections
            from connection in connections.DefaultIfEmpty()
            select new TemporalAccessDestinationBinding(target.RoleId, target.PermissionId, target.ApplicationId, target.ConnectorId,
                connector == null ? null : connector.TechnicalConnectionId, connection == null ? null : connection.TechnicalPlatformId,
                target.ResourceId, resource == null ? null : resource.TechnicalConnectionId,
                resource == null ? null : resource.ExternalReference, resource == null ? null : resource.ExternalReferenceType,
                target.Action, target.MechanismId, target.RoleScope)).ToListAsync(ct);
    }
}
