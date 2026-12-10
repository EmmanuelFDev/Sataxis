using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class BusinessApplicationManagementService
{
    private static readonly IReadOnlySet<string> ApplicationCodeInput =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "applicationCode" };

    internal async Task RequireStableApplicationCodeAsync(BusinessApplication application, string code, CancellationToken ct,
        SaveBusinessApplicationDefinitionRequest? definition = null)
    {
        if (application.CreationPending || application.Code == code.Trim()) return;

        var links = await _db.BusinessApplicationConnectors.AsNoTracking()
            .Where(link => link.BusinessApplicationId == application.Id)
            .Select(link => new { link.Connector.PublicId, link.ExternalApplicationIdentifier }).ToArrayAsync(ct);
        var currentIdentifiers = links.ToDictionary(link => link.PublicId, link => link.ExternalApplicationIdentifier);
        var proposedIdentifiers = (definition?.ConnectorConfigurations ?? [])
            .ToDictionary(link => link.ConnectorId, link => link.ExternalApplicationIdentifier);
        var selected = currentIdentifiers.Keys.Concat(definition?.Application.ConnectorIds ?? []).Distinct().ToArray();
        var scope = _db.Connectors.Where(connector => selected.Contains(connector.PublicId));
        if (await TechnicalTemplateDependency.UsesAsync(_db, scope, ApplicationCodeInput, ct, application.Id))
            throw new ResourceVersionConflictException("Una configuración técnica usa el código de la Aplicación. Configure y verifique un identificador externo independiente antes de cambiarlo.");

        var sqlConnectors = await scope.AsNoTracking().Include(connector => connector.TechnicalConnection)
            .Where(connector => connector.TechnicalConnection.Type == TechnicalConnectionTypes.SqlServer
                || connector.TechnicalConnection.Type == TechnicalConnectionTypes.GenericOdbc).ToArrayAsync(ct);
        if (sqlConnectors.Length == 0) return;
        var ids = sqlConnectors.Select(connector => connector.Id).ToArray();
        var permissions = _db.TechnicalPermissions.AsNoTracking()
            .Where(x => x.BusinessApplicationId == application.Id && ids.Contains(x.ConnectorId))
            .Select(x => new { x.ConnectorId, x.Action, x.AccessMechanismId, x.TechnicalAccessResource!.ExternalScope });
        var roles = _db.TechnicalRoles.AsNoTracking()
            .Where(x => x.BusinessApplicationId == application.Id && x.ConnectorId.HasValue && ids.Contains(x.ConnectorId.Value))
            .Select(x => new { ConnectorId = x.ConnectorId!.Value, x.Action, x.AccessMechanismId, x.TechnicalAccessResource!.ExternalScope });
        var destinations = (await permissions.Concat(roles).ToArrayAsync(ct)).ToLookup(row => row.ConnectorId,
            row => new SqlAccessDestination(row.Action, row.AccessMechanismId, row.ExternalScope));
        foreach (var connector in sqlConnectors)
        {
            var saved = destinations[connector.Id].ToArray();
            var proposedPermissions = (definition?.Permissions ?? []).Select(change => change.Definition)
                .Where(row => row?.ConnectorId == connector.PublicId)
                .Select(row => new SqlAccessDestination(row!.Action, row.AccessMechanismId, row.Resource?.ExternalScope));
            var proposedRoles = (definition?.Roles ?? []).Select(change => change.Definition)
                .Where(row => row?.ConnectorId == connector.PublicId)
                .Select(row => new SqlAccessDestination(row!.Action, row.AccessMechanismId, row.Resource?.ExternalScope));
            var proposed = proposedPermissions.Concat(proposedRoles).ToArray();
            var before = currentIdentifiers.GetValueOrDefault(connector.PublicId);
            var after = proposedIdentifiers.TryGetValue(connector.PublicId, out var identifier) ? identifier : before;
            if (!HasStableSqlApplicationDestination(connector, before, after, saved, proposed))
                throw new ResourceVersionConflictException($"El código de la Aplicación sólo se puede cambiar si el Conector «{connector.Name}» conserva su identificador externo. Revise la configuración del vínculo y sus destinos.");
        }
    }

    private static bool HasStableSqlApplicationDestination(Connector connector, string? before, string? after,
        IReadOnlyCollection<SqlAccessDestination> saved, IReadOnlyCollection<SqlAccessDestination> proposed)
    {
        if (connector.TechnicalConnection.Type != TechnicalConnectionTypes.SqlServer) return false;
        var destinations = saved.Concat(proposed).ToArray();
        if (destinations.Length > 0 && destinations.All(row => row.Action is "SqlDatabaseRole" or "SqlObjectGrant"))
            return true;
        try
        {
            var mechanism = ConnectorAccessMechanisms.Read(connector)
                .SingleOrDefault(row => row.Enabled && row.Kind == "SqlEntitlementTable" && !string.IsNullOrWhiteSpace(row.ApplicationColumn));
            if (mechanism is null || string.IsNullOrWhiteSpace(after)) return false;
            var identifier = SqlTableApplicationIdentifier.Normalize(after, mechanism.ApplicationIdentifierType);
            if (before is not null && SqlTableApplicationIdentifier.Normalize(before, mechanism.ApplicationIdentifierType) != identifier)
                return false;
            var scope = SqlTableApplicationIdentifier.Scope(mechanism, identifier);
            bool IsKnown(SqlAccessDestination row) => (row.Action is "SqlDatabaseRole" or "SqlObjectGrant")
                || row.Action == mechanism.Kind && row.MechanismId == mechanism.Id;
            return saved.All(row => IsKnown(row) && (row.Action != mechanism.Kind || row.ExternalScope == scope))
                && proposed.All(row => IsKnown(row) && (row.Action != mechanism.Kind || string.IsNullOrWhiteSpace(row.ExternalScope) || row.ExternalScope == scope));
        }
        catch (Exception error) when (error is InvalidOperationException or System.Text.Json.JsonException)
        {
            return false;
        }
    }

    private sealed record SqlAccessDestination(string Action, Guid? MechanismId, string? ExternalScope);
}
