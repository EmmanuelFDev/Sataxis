using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    private async Task<SATAxis.Application.LaborRoles.TechnicalAccessScope?> ResolveRoleScopeAsync(
        SaveTechnicalRoleModelRequest request, CancellationToken cancellationToken)
    {
        if (TechnicalRoleMaterializationModes.Normalize(request.MaterializationMode) == TechnicalRoleMaterializationModes.LogicalContainer)
        {
            if (request.BusinessApplicationId.HasValue || request.ConnectorId.HasValue
                || request.InternalBusinessApplicationId.HasValue || request.InternalConnectorId.HasValue)
                throw new InvalidOperationException("Un contenedor lógico no define una Aplicación ni un Conector propios.");
            if (request.TechnicalAccessResourceId.HasValue || request.Resource is not null
                || request.InternalTechnicalAccessResourceId.HasValue || request.ResolvedResource is not null
                || request.AccessMechanismId.HasValue || !string.IsNullOrWhiteSpace(request.Action) || !string.IsNullOrWhiteSpace(request.AccessRight))
                throw new InvalidOperationException("Un contenedor lógico no define recurso, mecanismo ni operación física propios.");
            return null;
        }
        return await ResolveTechnicalAccessScopeAsync(
            request.InternalBusinessApplicationId ?? throw new InvalidOperationException("El Rol Técnico físico requiere Aplicación."),
            request.InternalConnectorId ?? throw new InvalidOperationException("El Rol Técnico físico requiere Conector."),
            cancellationToken);
    }

    private async Task<IReadOnlySet<(long ApplicationId, long ConnectorId)>> ValidateRoleCompositionAsync(long? roleId, SaveTechnicalRoleModelRequest request, CancellationToken cancellationToken)
    {
        var proposed = new TechnicalRole
        {
            Id = roleId ?? -1,
            BusinessApplicationId = request.InternalBusinessApplicationId,
            ConnectorId = request.InternalConnectorId,
            MaterializationMode = TechnicalRoleMaterializationModes.Normalize(request.MaterializationMode),
            DefaultTargetScope = request.DefaultTargetScope ?? TechnicalRoleOperationTargetScopes.ContentsOnly,
            Status = Clean(request.Status, "Active")
        };
        var relations = ResolveRoleRelations(request).Select(relation => new TechnicalRoleComposition
        {
            ReceivingTechnicalRoleId = proposed.Id,
            ContributingTechnicalRoleId = relation.InternalContributingTechnicalRoleId
        }).ToArray();
        var permissionIds = request.InternalTechnicalPermissionIds ?? [];
        if (!IsConfiguredActive(proposed.Status))
        {
            // La vista previa, la propuesta y su aplicación deben validar las mismas altas.
            // Conservar o retirar composición existente no exige activar el receptor.
            if (permissionIds.Count > 0)
            {
                var retainedPermissions = roleId.HasValue
                    ? await _db.TechnicalRolePermissions.AsNoTracking()
                        .Where(x => x.TechnicalRoleId == roleId.Value)
                        .Select(x => x.TechnicalPermissionId).ToArrayAsync(cancellationToken)
                    : [];
                if (permissionIds.Except(retainedPermissions).Any())
                    throw new InvalidOperationException("Un Rol Técnico receptor debe estar activo para agregar Permisos Técnicos.");
            }
            if (relations.Length > 0)
            {
                var retainedRoles = roleId.HasValue
                    ? await _db.TechnicalRoleCompositions.AsNoTracking()
                        .Where(x => x.ReceivingTechnicalRoleId == roleId.Value)
                        .Select(x => x.ContributingTechnicalRoleId).ToArrayAsync(cancellationToken)
                    : [];
                if (relations.Select(x => x.ContributingTechnicalRoleId).Except(retainedRoles).Any())
                    throw new InvalidOperationException("Un Rol Técnico receptor debe estar activo para agregar Roles Técnicos incluidos.");
            }
        }
        return await new TechnicalRoleGraphResolutionService(_db).ValidateCompositionAsync(proposed,
            permissionIds, relations, cancellationToken);
    }
}
