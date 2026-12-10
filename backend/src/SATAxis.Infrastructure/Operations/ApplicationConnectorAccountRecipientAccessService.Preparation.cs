using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class ApplicationConnectorAccountRecipientAccessService
{
    private IQueryable<BusinessApplicationConnector> AccountPreparationTargets(long personId)
        => _db.BusinessApplicationConnectors.AsNoTracking()
            .Where(target => !target.IsDeleted
                && !target.BusinessApplication.IsDeleted && target.BusinessApplication.Status == "Active"
                && !target.Connector.IsDeleted && ActiveEntityStatuses.Contains(target.Connector.Status)
                && !target.Connector.TechnicalConnection.IsDeleted
                && ActiveEntityStatuses.Contains(target.Connector.TechnicalConnection.Status)
                && target.Connector.TechnicalConnection.TechnicalPlatform != null
                && !target.Connector.TechnicalConnection.TechnicalPlatform.IsDeleted
                && ActiveEntityStatuses.Contains(target.Connector.TechnicalConnection.TechnicalPlatform.Status)
                && !_db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().Any(link => !link.IsDeleted
                    && link.PersonId == personId && link.BusinessApplicationConnectorId == target.Id));

    private Task<AccountRecipientPreparationTarget[]> ReadAccountPreparationTargetsAsync(long personId, CancellationToken ct)
        => AccountPreparationTargets(personId)
            .OrderBy(target => target.Connector.TechnicalConnection.TechnicalPlatform!.Name)
            .ThenBy(target => target.Connector.Name)
            .ThenBy(target => target.BusinessApplication.Name)
            .ThenBy(target => target.Id)
            .Select(target => new AccountRecipientPreparationTarget(
                target.Connector.TechnicalConnection.TechnicalPlatform!.PublicId,
                target.Connector.TechnicalConnection.TechnicalPlatform!.Name,
                target.BusinessApplication.PublicId,
                target.BusinessApplication.Name,
                target.Connector.PublicId,
                target.Connector.Code,
                target.Connector.Name))
            .ToArrayAsync(ct);

    private async Task<AccountRecipientModelTarget[]> ResolvePreparationTargetsAsync(
        Account account, PrepareAccountRecipientsRequest request, CancellationToken ct)
    {
        if (request.ConnectorId == Guid.Empty || request.ApplicationIds is not { Count: > 0 }
            || request.ApplicationIds.Contains(Guid.Empty) || request.ApplicationIds.Distinct().Count() != request.ApplicationIds.Count)
            throw new InvalidOperationException("Seleccione un Conector y Aplicaciones válidas y distintas para preparar los destinatarios.");

        var targets = await AccountPreparationTargets(account.PersonId!.Value)
            .Where(target => target.Connector.PublicId == request.ConnectorId
                && target.Connector.TechnicalConnection.TechnicalPlatformId == account.TechnicalPlatformId
                && request.ApplicationIds.Contains(target.BusinessApplication.PublicId))
            .Select(target => new AccountRecipientModelTarget(0, "", target.Id, 0, target.BusinessApplication.PublicId,
                target.Connector.PublicId, "Active", ApplicationConnectorAccountRecipientSelectionSources.Manual, true,
                new RecipientPreparationVersions(Convert.ToBase64String(target.RowVersion),
                    Convert.ToBase64String(target.BusinessApplication.RowVersion), Convert.ToBase64String(target.Connector.RowVersion),
                    Convert.ToBase64String(target.Connector.TechnicalConnection.RowVersion))))
            .ToArrayAsync(ct);
        if (targets.Length != request.ApplicationIds.Count)
            throw new InvalidOperationException("Una de las vinculaciones Aplicación-Conector elegidas ya no está disponible para esta Cuenta.");
        return targets;
    }
}
