using Microsoft.EntityFrameworkCore;
using System.Globalization;
using SATAxis.Application.Access;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private async Task<FormalLogicalAccountCause?> ReadFormalLogicalAccountCauseAsync(
        ExecutionQueueItem? origin, long evaluationTaskId, long personId, BusinessApplicationConnector relationship, Connector connector,
        ExpectedPhysicalAccessPlan expected, ResolvedReconciliationScope? scope, ResolvedReconciliationScope? removals,
        PolicyAccessReconciliationScope? validityTargets, DateTimeOffset evaluatedAt, bool canContinueWholeScope, CancellationToken ct)
    {
        if (origin is null || FormalLogicalAccountCause.ReadAssignmentType(origin) is not { } assignmentType || scope is null)
            return null;
        var grants = scope.GrantRoleIds ?? scope.RoleIds;
        var permissionGrants = scope.GrantPermissionIds ?? scope.PermissionIds;
        var assignmentId = origin.EntityId!.Value;
        var reference = assignmentId.ToString(CultureInfo.InvariantCulture);
        bool IsFromAssignment(ExpectedPhysicalTarget? target) => target?.AssignmentSources.Any(source =>
            source.SourceType == assignmentType
            && source.SourceReference == reference) == true;
        var roles = grants.Where(id => validityTargets is null ? IsFromAssignment(expected.Roles.GetValueOrDefault(id))
            : expected.Roles.ContainsKey(id) && validityTargets.TechnicalRoleIds.Contains(id)).Order().ToArray();
        var permissions = permissionGrants.Where(id => validityTargets is null ? IsFromAssignment(expected.Permissions.GetValueOrDefault(id))
            : expected.Permissions.ContainsKey(id) && validityTargets.TechnicalPermissionIds.Contains(id)).Order().ToArray();
        if (roles.Length + permissions.Length == 0) return null;
        var wholeScope = removals?.RoleIds.Length > 0 || removals?.PermissionIds.Length > 0
            || !scope.RoleIds.ToHashSet().SetEquals(roles) || !scope.PermissionIds.ToHashSet().SetEquals(permissions);
        // Sin prueba de independencia se conserva la unidad autorizada completa, también si
        // combina bajas con altas directas y no tiene una raíz de Rol Técnico.
        // Una unidad ya separada no puede ampliar su continuación al resto de la operación.
        if (wholeScope && !canContinueWholeScope) return null;
        var effectiveAt = assignmentType == nameof(PersonOrganizationalAssignment)
            ? await _db.PersonOrganizationalAssignments.AsNoTracking().IgnoreQueryFilters()
                .OperationallyEffectiveAt(_db, evaluatedAt).Where(assignment => assignment.Id == assignmentId && assignment.PersonId == personId)
                .Select(assignment => (DateTimeOffset?)assignment.ValidFrom).SingleOrDefaultAsync(ct)
            : evaluatedAt;
        return effectiveAt.HasValue ? new(personId, assignmentId, evaluationTaskId, relationship.Id, connector.Id,
            connector.TechnicalConnectionId, effectiveAt.Value, roles, permissions,
            AssignmentType: assignmentType, RequiresPackage: wholeScope) : null;
    }

    private async Task<LogicalAccountRequirementEvidence?> ReadLogicalAccountRequirementEvidenceAsync(
        Guid? originId, BusinessApplication application, Connector connector, LogicalAccountRequirementStatus status,
        ExpectedPhysicalAccessPlan expected, ResolvedReconciliationScope? scope, DateTimeOffset evaluatedAt, CancellationToken ct)
    {
        if (originId is not Guid origin || scope is null) return null;
        var roles = expected.Roles.Keys.Intersect(scope.GrantRoleIds ?? scope.RoleIds).ToArray();
        var permissions = expected.Permissions.Keys.Intersect(scope.GrantPermissionIds ?? scope.PermissionIds).ToArray();
        var publicRoles = roles.Length == 0 ? [] : await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => roles.Contains(role.Id)).Select(role => role.PublicId).OrderBy(id => id).ToArrayAsync(ct);
        var publicPermissions = permissions.Length == 0 ? [] : await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(permission => permissions.Contains(permission.Id)).Select(permission => permission.PublicId).OrderBy(id => id).ToArrayAsync(ct);
        return new(origin, application.PublicId, connector.PublicId, evaluatedAt, status, publicRoles, publicPermissions);
    }
}
