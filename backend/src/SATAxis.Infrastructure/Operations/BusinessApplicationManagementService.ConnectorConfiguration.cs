using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class BusinessApplicationManagementService
{
    public Task ConfigureConnectorAsync(Guid id, ApplicationConnectorConfigurationChange change,
        bool newAssociation, CancellationToken cancellationToken = default)
        => _db.ApplicationDefinitionExecution is null ? ConfigureConnectorModelAsync(id, change, cancellationToken)
        : SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            var link = await _db.BusinessApplicationConnectors.IgnoreQueryFilters()
                .Include(x => x.BusinessApplication).Include(x => x.Connector).ThenInclude(x => x.TechnicalConnection)
                .SingleOrDefaultAsync(x => !x.IsDeleted && !x.BusinessApplication.IsDeleted && !x.Connector.IsDeleted
                    && x.BusinessApplication.PublicId == id && x.Connector.PublicId == change.ConnectorId, ct)
                ?? throw new InvalidOperationException("No se encontró la asociación Aplicación–Conector.");
            if (!newAssociation && (change.RowVersion is null
                || change.RowVersion != Convert.ToBase64String(link.RowVersion)))
                throw new ResourceVersionConflictException("La configuración de la asociación cambió. Recargue y revise la edición.");
            var mechanism = ConnectorAccessMechanisms.Read(link.Connector)
                .SingleOrDefault(x => x.Kind == "SqlEntitlementTable" && !string.IsNullOrWhiteSpace(x.ApplicationColumn));
            var value = SqlTableApplicationIdentifier.Normalize(change.ExternalApplicationIdentifier,
                mechanism?.ApplicationIdentifierType ?? "Text", required: false);
            if (value == link.ExternalApplicationIdentifier) return;
            if (link.Connector.TechnicalConnection.Type != TechnicalConnectionTypes.SqlServer || mechanism is null)
                throw new InvalidOperationException("El Conector no utiliza un identificador de Aplicación en una tabla SQL.");
            if (await _db.TechnicalRoles.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                    && x.BusinessApplicationId == link.BusinessApplicationId && x.ConnectorId == link.ConnectorId, ct)
                || await _db.TechnicalPermissions.IgnoreQueryFilters().AnyAsync(x => !x.IsDeleted
                    && x.BusinessApplicationId == link.BusinessApplicationId && x.ConnectorId == link.ConnectorId, ct))
                throw new InvalidOperationException("No se puede cambiar el identificador externo mientras la asociación tenga Roles o Permisos Técnicos.");
            var operations = await GetConnectorResponseAsync(link.BusinessApplicationId, link.ConnectorId, ct);
            if (operations?.GovernedOperations.Any(x => x.IsPending || x.ChildSummary.Active > 0) == true)
                throw new ResourceVersionConflictException("La asociación tiene un cambio gobernado en curso.");
            if (value.Length > 0 && await _db.BusinessApplicationConnectors.IgnoreQueryFilters()
                .AnyAsync(x => !x.IsDeleted && x.ConnectorId == link.ConnectorId && x.Id != link.Id
                    && x.ExternalApplicationIdentifier == value, ct))
                throw new InvalidOperationException(DuplicateConnectorIdentifierMessage);
            var previous = link.ExternalApplicationIdentifier;
            link.ExternalApplicationIdentifier = value;
            try { await _db.SaveChangesAsync(ct); }
            catch (DbUpdateException error) when (IsUniqueIndexViolation(error,
                "IX_BusinessApplicationConnector_ConnectorId_ExternalApplicationIdentifier"))
            {
                throw new InvalidOperationException(DuplicateConnectorIdentifierMessage);
            }
            await _audit.WriteAsync("BusinessApplicationConnectorConfigured", nameof(BusinessApplicationConnector), id,
                oldValues: new { change.ConnectorId, ExternalApplicationIdentifier = previous },
                newValues: new { change.ConnectorId, ExternalApplicationIdentifier = value }, cancellationToken: ct,
                module: "IAM", category: "Aplicaciones", message: "Configuración de la asociación Aplicación–Conector guardada");
        }, cancellationToken, IsolationLevel.Serializable);
}
