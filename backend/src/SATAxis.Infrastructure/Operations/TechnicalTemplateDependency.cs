using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class TechnicalTemplateDependency
{
    private static readonly Regex TemplateInput = new(
        @"\{\{\s*(?<input>[A-Za-z0-9_.-]+)\s*\}\}|(?<![A-Za-z0-9_])[@$](?<input>[A-Za-z_][A-Za-z0-9_]*)",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    internal static Task<bool> UsesAsync(SataxisDbContext db, long? connectorId, string input, CancellationToken ct)
        => connectorId.HasValue
            ? UsesAsync(db, db.Connectors.Where(x => x.Id == connectorId), new HashSet<string>(StringComparer.OrdinalIgnoreCase) { input }, ct)
            : Task.FromResult(false);

    internal static async Task<bool> UsesAsync(SataxisDbContext db, IQueryable<Connector> scope,
        IReadOnlySet<string> inputs, CancellationToken ct, long? applicationId = null, AccessRemediationTask? destination = null)
    {
        if (inputs.Count == 0) return false;
        var connectors = await scope.AsNoTracking()
            .Select(x => new { x.Id, x.OperationalConfigurationJson, Type = x.TechnicalConnection!.Type })
            .ToArrayAsync(ct);
        if (connectors.Length == 0) return destination is not null;
        if (destination is not null && UsesInput(destination.EffectiveOperationSnapshotJson)) return true;
        // Un proceso externo recibe el contexto completo.
        if (connectors.Any(x => UsesInput(x.OperationalConfigurationJson)
            || x.Type is TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine))
            return true;

        var ids = connectors.Select(x => x.Id).ToArray();
        // Durante una escritura cuentan la operación y su verificación. La operación
        // opuesta y los permisos o roles vecinos no consumen este cambio.
        var opposite = destination?.RemediationType switch
        {
            "GovernedPermissionRevoke" or "GovernedRoleRevoke" => "Grant",
            "GovernedPermissionGrant" or "GovernedRoleGrant" => "Revoke",
            _ => null
        };
        var roleId = destination?.TechnicalRoleId;
        var permissionId = destination?.TechnicalPermissionId;
        var targeted = destination is not null;
        var connectorTemplates = db.ConnectorOperationConfigurations.Where(x => ids.Contains(x.ConnectorId)
                && (opposite == null || x.OperationType != opposite))
            .Select(x => x.CommandTemplate);
        var roleTemplates = from operation in db.TechnicalRoleOperations
                            join role in db.TechnicalRoles on operation.TechnicalRoleId equals role.Id
                            where role.ConnectorId.HasValue && ids.Contains(role.ConnectorId.Value)
                                && (!targeted || role.Id == roleId)
                                && (opposite == null || operation.OperationType != opposite)
                                && (!applicationId.HasValue || role.BusinessApplicationId == applicationId)
                            select operation.CommandTemplate;
        var permissionTemplates = from operation in db.TechnicalPermissionOperations
                                  join permission in db.TechnicalPermissions on operation.TechnicalPermissionId equals permission.Id
                                  where ids.Contains(permission.ConnectorId)
                                      && (!targeted || permission.Id == permissionId)
                                      && (opposite == null || operation.OperationType != opposite)
                                      && (!applicationId.HasValue || permission.BusinessApplicationId == applicationId)
                                  select operation.CommandTemplate;
        var templates = await connectorTemplates.Concat(roleTemplates).Concat(permissionTemplates)
            .Where(x => x != null && x != "").ToListAsync(ct);
        return templates.Any(UsesInput);

        bool UsesInput(string? value) => value is not null && TemplateInput.Matches(value)
            .Any(match => inputs.Contains(match.Groups["input"].Value));
    }
}
