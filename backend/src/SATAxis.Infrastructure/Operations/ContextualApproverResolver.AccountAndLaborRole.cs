using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class ContextualApproverResolver
{
    private static readonly string[] ActiveRoleLinkStatuses = ["", "Active", "Activo"];
    private static readonly string[] ActiveRecipientStatuses = ["", "Active", "Activo", "Approved", "Aprobado"];

    private async Task ReadAccountContextAsync(Context context, string operation, JsonElement payload, CancellationToken ct)
    {
        if (operation == ExecutionOperationTypes.UpdateOwnership)
        {
            var previous = Read<AccountHolderSnapshot>(payload, "beforeJson");
            if (previous?.ConnectionTargets is { } connections)
            {
                context.AccountConnectorIds = connections.Select(link => link.ConnectorId).Distinct().ToArray();
                return;
            }
        }
        else if (operation is not (ExecutionOperationTypes.UpdateAttributes or ExecutionOperationTypes.Activate
                     or ExecutionOperationTypes.Deactivate or ExecutionOperationTypes.Delete))
        {
            return;
        }

        var connectionsQuery = db.AccountTechnicalConnections.AsNoTracking()
            .Where(link => link.AccountId == context.EntityId && !link.IsDeleted);
        var activeRecipientsOnly = operation is ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate;
        if (!activeRecipientsOnly)
            context.AccountConnectorIds = await connectionsQuery.Select(link => link.ConnectorId).Distinct().ToArrayAsync(ct);
        if (operation == ExecutionOperationTypes.UpdateOwnership) return;

        // La Cuenta puede tener conexiones propias además de las asignaciones receptoras.
        // Las Aplicaciones se identifican únicamente por los vínculos receptores de esta Cuenta.
        var selectableRecipients = db.ApplicationConnectorAccountRecipients.AsNoTracking().Where(link => !link.IsDeleted);
        if (activeRecipientsOnly)
            selectableRecipients = selectableRecipients.Where(link => ActiveRecipientStatuses.Contains(link.Status));
        var recipients = await (
            from link in selectableRecipients
            join identity in connectionsQuery on link.AccountTechnicalConnectionId equals identity.Id
            join relation in db.BusinessApplicationConnectors.AsNoTracking().IgnoreQueryFilters()
                on link.BusinessApplicationConnectorId equals relation.Id
            select new { relation.BusinessApplicationId, relation.ConnectorId, IdentityConnectorId = identity.ConnectorId })
            .Distinct().ToArrayAsync(ct);
        context.Targets = recipients.All(link => link.ConnectorId == link.IdentityConnectorId)
            ? recipients.Select(link => new Target(link.BusinessApplicationId, link.ConnectorId, null)).ToArray() : [];
    }

    private async Task<IReadOnlyList<Candidate>> FindLaborRolePositionOwnersAsync(long laborRoleId, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var direct = db.PositionLaborRoles.AsNoTracking()
            .Where(link => !link.IsDeleted && link.LaborRoleId == laborRoleId && ActiveRoleLinkStatuses.Contains(link.Status))
            .Select(link => link.PositionId);
        var contextual =
            from link in db.OrganizationUnitPositionLaborRoles.AsNoTracking()
            join pair in db.OrganizationUnitPositions.AsNoTracking() on link.OrganizationUnitPositionId equals pair.Id
            where !link.IsDeleted && !pair.IsDeleted && link.LaborRoleId == laborRoleId
                && ActiveRoleLinkStatuses.Contains(link.Status)
                && (link.ValidFrom == null || link.ValidFrom <= now) && (link.ValidTo == null || link.ValidTo > now)
            select pair.PositionId;
        var positionIds = await direct.Union(contextual).ToArrayAsync(ct);

        var positions = await db.Positions.AsNoTracking().Where(position => positionIds.Contains(position.Id)
                && !position.IsDeleted && ActiveRoleLinkStatuses.Contains(position.Status))
            .Select(position => new Candidate("Position.Responsible:" + position.Id, position.Name, position.ResponsiblePersonId))
            .ToArrayAsync(ct);
        return positions;
    }

    private sealed record AccountHolderSnapshot(Guid? PersonId, AccountOwnershipConnector[]? ConnectionTargets);
    private sealed record AccountOwnershipConnector(long ConnectorId);
}
