using Microsoft.EntityFrameworkCore;
using SATAxis.Application.LaborRoles;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    public async Task<IReadOnlyList<TechnicalAccessResourceDefinitionModel>> GetEligibleResourcesAsync(
        Guid connectorId, Guid? businessApplicationId, string action, CancellationToken cancellationToken = default)
    {
        var connector = await _db.Connectors.AsNoTracking().Include(x => x.TechnicalConnection)
            .SingleOrDefaultAsync(x => x.PublicId == connectorId && !x.IsDeleted, cancellationToken)
            ?? throw new InvalidOperationException("No se encontró el Conector seleccionado.");
        if (connector.TechnicalConnection.IsDeleted)
            throw new InvalidOperationException("La Conexión del Conector está eliminada.");
        long? applicationId = null;
        if (businessApplicationId.HasValue)
        {
            applicationId = await _db.BusinessApplications.AsNoTracking()
                .Where(x => x.PublicId == businessApplicationId && !x.IsDeleted)
                .Select(x => (long?)x.Id).SingleOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException("No se encontró la Aplicación seleccionada.");
        }
        var normalizedAction = ConnectorOperationConfigurationService.NormalizePermissionAction(connector.TechnicalConnection.Type, action);
        var resourceType = TechnicalAccessResourceTypes.DefaultForAction(normalizedAction);
        var referenceType = ResourceReferenceType(normalizedAction);
        var ad = connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap;
        string? tableScope = null;
        if (normalizedAction == "SqlEntitlementTable" && applicationId.HasValue)
        {
            var mechanism = ConnectorAccessMechanisms.Read(connector).SingleOrDefault(x => x.Kind == normalizedAction && x.Enabled);
            if (mechanism is not null)
            {
                var context = await SqlTableApplicationContext.ResolveAsync(_db, connector.Id, applicationId.Value, mechanism, cancellationToken);
                tableScope = NullIfEmpty(context.Scope);
            }
        }
        var resources = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalConnectionId == connector.TechnicalConnectionId
                && (x.BusinessApplicationId == null || (applicationId.HasValue && x.BusinessApplicationId == applicationId))
                && x.ResourceType == resourceType
                && (ad || x.ExternalReferenceType == referenceType)
                && (normalizedAction == "SqlCustomCommand" || x.ExternalScope == tableScope))
            .OrderBy(x => x.ExternalReference).ThenBy(x => x.ExternalScope).ToListAsync(cancellationToken);
        return resources.Select(x => ToResourceModel(x, true)).ToArray();
    }

    private async Task ValidateResourceScopeAsync(TechnicalAccessResource resource, TechnicalAccessScope scope,
        CancellationToken cancellationToken)
    {
        if (resource.TechnicalConnectionId != scope.TechnicalConnectionId)
            throw new InvalidOperationException("El recurso técnico no pertenece a la Conexión Técnica del Conector.");
        if (!resource.BusinessApplicationId.HasValue || resource.BusinessApplicationId == scope.BusinessApplicationId)
            return;
        var application = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == resource.BusinessApplicationId).Select(x => x.Name).SingleAsync(cancellationToken);
        var connection = await _db.TechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.Id == resource.TechnicalConnectionId).Select(x => x.Name).SingleAsync(cancellationToken);
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalAccessResourceId == resource.Id)
            .OrderBy(x => x.Code).Select(x => "Rol Técnico «" + x.Name + "» (" + x.Code + ")")
            .Take(6).ToListAsync(cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.TechnicalAccessResourceId == resource.Id)
            .OrderBy(x => x.Code).Select(x => "Permiso Técnico «" + x.Name + "» (" + x.Code + ")")
            .Take(6).ToListAsync(cancellationToken);
        var references = roles.Concat(permissions).Take(5).ToArray();
        var detail = references.Length == 0 ? "" : " Lo utilizan: " + string.Join(", ", references)
            + (roles.Count + permissions.Count > 5 ? " y otros accesos." : ".");
        throw new InvalidOperationException($"El recurso «{resource.ExternalReference}» ya existe en la Conexión «{connection}» y no está compartido. "
            + $"Pertenece a la Aplicación «{application}».{detail} No puede utilizarse desde la Aplicación del acceso. "
            + "Seleccione otro recurso o revise el alcance del existente.");
    }

    private Task<TechnicalAccessResource?> FindResourceByExternalIdentityAsync(TechnicalAccessScope scope,
        bool activeDirectory, string reference, string referenceType, string? externalScope, CancellationToken cancellationToken)
        => _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters().FirstOrDefaultAsync(x => !x.IsDeleted
            && x.TechnicalConnectionId == scope.TechnicalConnectionId && x.ExternalReference == reference
            && (activeDirectory || (x.ExternalReferenceType == referenceType && x.ExternalScope == externalScope)), cancellationToken);

    private async Task RejectDuplicateResourceAsync(TechnicalAccessResourceDefinitionModel definition, TechnicalAccessScope scope,
        bool activeDirectory, string reference, string referenceType, string? externalScope, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(reference)) return;
        var duplicate = await FindResourceByExternalIdentityAsync(scope, activeDirectory, reference, referenceType, externalScope, cancellationToken);
        if (duplicate is null || duplicate.Id == definition.InternalId) return;
        await ValidateResourceScopeAsync(duplicate, scope, cancellationToken);
        throw new InvalidOperationException($"El recurso «{duplicate.ExternalReference}» ya existe en esta Conexión. "
            + "Seleccione Reutilizar recurso existente para utilizarlo; no se creó otro recurso.");
    }
}
