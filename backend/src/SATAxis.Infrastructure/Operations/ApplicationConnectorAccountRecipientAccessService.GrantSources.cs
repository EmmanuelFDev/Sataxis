using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    internal async Task<IReadOnlyCollection<TechnicalAccessAssignmentSourceContext>> LoadCurrentModelGrantSourcesAsync(
        AccessRemediationTask task, CancellationToken cancellationToken)
    {
        if (task.PersonId is not long personId || task.AccountId is not long accountId
            || task.BusinessApplicationId is not long applicationId || task.ConnectorId is not long connectorId)
            return [];

        // La autoridad pertenece a la Identidad y a este receptor exacto, no a la
        // Plataforma ni a la fotografía histórica de la certificación.
        var platformId = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.PersonId == personId && ActiveEntityStatuses.Contains(x.Status)
                && !x.AccountTechnicalConnection.IsDeleted
                && x.AccountTechnicalConnection.AccountId == accountId
                && x.AccountTechnicalConnection.ConnectorId == connectorId
                && !x.AccountTechnicalConnection.Account!.IsDeleted
                && x.AccountTechnicalConnection.Account.PersonId == personId
                && ActiveEntityStatuses.Contains(x.AccountTechnicalConnection.Account.Status)
                && !x.BusinessApplicationConnector.IsDeleted
                && x.BusinessApplicationConnector.BusinessApplicationId == applicationId
                && x.BusinessApplicationConnector.ConnectorId == connectorId
                && !x.BusinessApplicationConnector.BusinessApplication!.IsDeleted
                && ActiveEntityStatuses.Contains(x.BusinessApplicationConnector.BusinessApplication.Status)
                && !x.BusinessApplicationConnector.Connector!.IsDeleted
                && ActiveEntityStatuses.Contains(x.BusinessApplicationConnector.Connector.Status)
                && x.AccountTechnicalConnection.TechnicalConnectionId
                    == x.BusinessApplicationConnector.Connector.TechnicalConnectionId)
            .Select(x => (long?)x.BusinessApplicationConnector.Connector!.TechnicalConnection.TechnicalPlatformId)
            .FirstOrDefaultAsync(cancellationToken);
        if (!platformId.HasValue)
            return [];

        var calculation = await _effectiveAccess.CalculateAsync(personId, DateTimeOffset.UtcNow, cancellationToken);
        if (calculation is null)
            return [];

        if (task.TechnicalRoleId is long requestedRole && calculation.Roles.Any(x =>
            x.ExpectedOrigins.Any(o => o.ExcludedPermissions is { Count: > 0 })))
        {
            var issues = await ExclusionImpact.ResolveAsync(_db, calculation, cancellationToken);
            if (issues.IncompatibleRoles.Contains(requestedRole)) return [];
        }

        // Reutilizar la misma expansión física que sincroniza los receptores:
        // conserva las raíces y nunca convierte la herencia SAP en un grant del hijo.
        // Sólo lee el modelo; no persiste asignaciones ni consulta la cola operativa.
        var plan = await ResolveExpectedPhysicalAccessForConnectorAsync(calculation, applicationId,
            platformId.Value, connectorId, accountId, TechnicalPermissionOperationTypes.Grant, cancellationToken);
        var target = task.TechnicalRoleId is long roleId
            ? plan.Roles.GetValueOrDefault(roleId)
            : task.TechnicalPermissionId is long permissionId
                ? plan.Permissions.GetValueOrDefault(permissionId) : null;
        return target?.AssignmentSources
            .Where(x => TechnicalAccessAssignmentStateService.IsModelManagedSourceType(x.SourceType)).ToArray() ?? [];
    }
}
