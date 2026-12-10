using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<IReadOnlyList<TechnicalRolePackageIssue>> PreflightRolePackagesAsync(long personId,
        ResolvedReconciliationScope? affected, CancellationToken cancellationToken)
    {
        var calculation = await _effectiveAccess.CalculateAsync(personId, DateTimeOffset.UtcNow, cancellationToken)
            ?? throw new InvalidOperationException("No se pudo calcular el acceso esperado de la Persona.");
        var roots = calculation.Roles.Where(access => PolicyOrigins(access, null, directOnly: true).Any())
            .Select(access => access.AccessId).Distinct().ToArray();
        var logicalRoots = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => roots.Contains(role.Id) && !role.IsDeleted
                && role.MaterializationMode == TechnicalRoleMaterializationModes.LogicalContainer)
            .Select(role => role.Id).ToArrayAsync(cancellationToken);
        if (logicalRoots.Length == 0) return [];
        var graph = new TechnicalRoleGraphResolutionService(_db);
        if (affected is not null)
            logicalRoots = await graph.FindContributingRootsAsync(logicalRoots,
                affected.GrantRoleIds ?? affected.RoleIds, affected.GrantPermissionIds ?? affected.PermissionIds, cancellationToken);
        if (logicalRoots.Length == 0) return [];
        var resolution = await graph.ResolveAsync(logicalRoots, TechnicalPermissionOperationTypes.Grant, cancellationToken);
        if (affected is not null)
        {
            var grantRoles = affected.GrantRoleIds ?? affected.RoleIds;
            var grantPermissions = affected.GrantPermissionIds ?? affected.PermissionIds;
            var relevantRoots = resolution.Targets.Where(target => target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                    ? grantRoles.Contains(target.TargetId) : grantPermissions.Contains(target.TargetId))
                .SelectMany(target => target.Paths).Where(path => path.Count > 0).Select(path => path[0].TechnicalRoleId)
                .Distinct().ToArray();
            if (relevantRoots.Length == 0) return [];
            resolution = await graph.ResolveAsync(relevantRoots, TechnicalPermissionOperationTypes.Grant, cancellationToken);
        }
        return await new TechnicalRolePackagePreflightService(_db).ValidateAsync(personId, resolution,
            requireVerifiedIdentity: false, cancellationToken);
    }
}
