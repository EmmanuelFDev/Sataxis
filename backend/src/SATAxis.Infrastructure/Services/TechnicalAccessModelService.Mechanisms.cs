using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    private async Task<TechnicalAccessResourceDefinitionModel?> NormalizeMechanismResourceAsync(Connector connector, Guid businessApplicationId,
        Guid? mechanismId, string? action, TechnicalAccessResourceDefinitionModel? resource, long? selectedResourceId,
        string accessCode, string accessName, CancellationToken token)
    {
        var mechanism = ConnectorAccessMechanisms.Resolve(connector, mechanismId, action);
        var kind = mechanism?.Kind ?? action ?? resource?.ExternalReferenceType;
        var sqlCommands = connector.TechnicalConnection.Type is TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc;
        if (mechanism is null && (kind is "SqlEntitlementTable" or "SqlCustomCommand"
            || connector.TechnicalConnection.Type is TechnicalConnectionTypes.PowerShell or TechnicalConnectionTypes.CommandLine))
            throw new InvalidOperationException("Seleccione la configuración del mecanismo definida en el Conector.");
        if (connector.TechnicalConnection.Type == TechnicalConnectionTypes.SqlServer && kind is "SqlDatabaseRole" or "SqlObjectGrant")
        {
            using var configuration = JsonDocument.Parse(connector.OperationalConfigurationJson);
            if (configuration.RootElement.TryGetProperty("accountSource", out var source) && source.GetString() != "Native")
                throw new InvalidOperationException("Los roles de base y GRANT requieren usuarios nativos de SQL Server. Usá un Conector separado para cuentas de una tabla.");
        }
        string? tableScope = null;
        if (kind == "SqlEntitlementTable" && mechanism is not null)
        {
            var applicationId = await _db.BusinessApplications.Where(x => x.PublicId == businessApplicationId && !x.IsDeleted)
                .Select(x => x.Id).SingleAsync(token);
            var context = await SqlTableApplicationContext.ResolveAsync(_db, connector.Id, applicationId, mechanism, token);
            tableScope = NullIfEmpty(context.Scope);
        }
        if (resource?.InternalId is > 0)
        {
            var current = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.Id == resource.InternalId && !x.IsDeleted, token)
                ?? throw new InvalidOperationException("El recurso técnico indicado está eliminado o no existe y no puede reutilizarse.");
            if (kind == "SqlEntitlementTable" && !SqlCustomAccessIdentity.ScopeEquals(current.ExternalScope, tableScope))
                throw new InvalidOperationException("El Recurso Técnico seleccionado pertenece a otro identificador externo de Aplicación.");
            // La selección no cambia el alcance del recurso; una omisión no lo vuelve exclusivo.
            resource = resource with { Shared = current.BusinessApplicationId is null };
        }
        if (resource is null && selectedResourceId.HasValue)
        {
            var selected = await _db.TechnicalAccessResources.AsNoTracking().SingleAsync(x => x.Id == selectedResourceId, token);
            if (connector.TechnicalConnection.Type == TechnicalConnectionTypes.SqlServer && kind != "SqlCustomCommand"
                && !SqlCustomAccessIdentity.ScopeEquals(selected.ExternalScope, tableScope))
                throw new InvalidOperationException("El ámbito del Recurso Técnico no coincide con el destino SQL de la Aplicación.");
            if (sqlCommands && selected.ExternalReferenceType != kind)
                throw new InvalidOperationException("El tipo del Recurso Técnico seleccionado no coincide con el acceso SQL.");
        }
        if (!string.IsNullOrWhiteSpace(resource?.ExternalScope) && kind is not ("SqlCustomCommand" or "SqlEntitlementTable")
            && connector.TechnicalConnection.Type == TechnicalConnectionTypes.SqlServer)
            throw new InvalidOperationException("El ámbito del Recurso Técnico no coincide con el destino SQL de la Aplicación.");
        if (resource is not null && sqlCommands)
            return resource with
            {
                ExternalScope = kind == "SqlEntitlementTable" ? tableScope : NullIfEmpty(resource.ExternalScope), ExternalReferenceType = kind ?? string.Empty,
                ResourceType = TechnicalAccessResourceTypes.DefaultForAction(kind)
            };
        return resource is null ? null : resource with
        {
            ResourceType = TechnicalAccessResourceTypes.DefaultForAction(kind),
            ExternalReferenceType = connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap
                ? "SamAccountName" : ResourceReferenceType(kind)
        };
    }

    // El mecanismo describe la operación; SapRole identifica el rol PFCG en SAP.
    private static string ResourceReferenceType(string? action) => action == "SapRoleProfile" ? "SapRole" : action ?? string.Empty;

    private static string NormalizeAccessRight(string action, string? value)
    {
        var right = (value ?? string.Empty).Trim().ToUpperInvariant();
        if (action != "SqlObjectGrant")
        {
            if (right.Length != 0)
                throw new InvalidOperationException("El derecho SQL sólo corresponde a permisos sobre tablas.");
            return string.Empty;
        }
        return right is "SELECT" or "INSERT" or "UPDATE" or "DELETE" or "REFERENCES"
            ? right
            : throw new InvalidOperationException("Seleccione SELECT, INSERT, UPDATE, DELETE o REFERENCES sobre la tabla completa.");
    }
}
