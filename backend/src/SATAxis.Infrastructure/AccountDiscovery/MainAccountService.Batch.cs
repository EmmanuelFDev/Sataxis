using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class MainAccountService
{
    internal static async Task<IReadOnlyDictionary<Guid, MainAccountSource>> ReadSourcesAsync(SataxisDbContext context,
        IReadOnlyList<Person> people, CancellationToken cancellationToken)
    {
        var personIds = people.Select(x => x.Id).ToArray();
        var mains = await context.Accounts.AsNoTracking().Where(x => x.PersonId.HasValue && personIds.Contains(x.PersonId.Value) && x.IsMainAccount)
            .ToArrayAsync(cancellationToken);
        var mainIds = mains.Select(x => x.Id).ToArray();
        var identities = await context.AccountTechnicalConnections.AsNoTracking().Where(x => mainIds.Contains(x.AccountId))
            .ToArrayAsync(cancellationToken);
        var connectorIds = identities.Select(x => x.ConnectorId).Distinct().ToArray();
        var connectors = await context.Connectors.AsNoTracking().Where(x => connectorIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, cancellationToken);
        var conflicts = identities.Where(link => link.ResolutionStatus is AccountTechnicalConnectionResolutionStatuses.Conflict or AccountTechnicalConnectionResolutionStatuses.Recreated
            || !string.IsNullOrWhiteSpace(link.ExternalAccountId) && (!connectors.TryGetValue(link.ConnectorId, out var connector)
                || !CurrentIdentityScopeMatches(connector, link.ExternalScope))).Select(x => x.AccountId).ToHashSet();
        var requests = await ExecutionQueueDependencyQuery.ReadCommitted(context).AsNoTracking().Where(x => PendingStatuses.Contains(x.Status) && x.EntityId.HasValue
            && ((x.EntityType == nameof(Person) && personIds.Contains(x.EntityId.Value) && x.OperationType == ExecutionOperationTypes.Delete)
                || (x.EntityType == nameof(Account) && context.Accounts.IgnoreQueryFilters().Any(a => a.Id == x.EntityId && a.PersonId.HasValue && personIds.Contains(a.PersonId.Value)))))
            .Select(x => new { x.PublicId, x.EntityId, x.EntityType, x.OperationType, x.PayloadJson,
                PersonId = x.EntityType == nameof(Person) ? x.EntityId : context.Accounts.IgnoreQueryFilters().Where(a => a.Id == x.EntityId).Select(a => a.PersonId).FirstOrDefault(),
                Applied = context.AccessChangeEntitySnapshots.Any(s => s.ExecutionQueueItemId == x.Id && s.AppliedAt.HasValue) })
            .ToArrayAsync(cancellationToken);
        var byPerson = mains.ToLookup(x => x.PersonId!.Value);
        var requestsByPerson = requests.ToLookup(x => x.PersonId);
        var direct = await (from request in PendingLocalSelections(context)
            join account in context.Accounts.IgnoreQueryFilters().AsNoTracking() on request.EntityId equals account.Id
            where account.PersonId.HasValue && personIds.Contains(account.PersonId.Value)
            select new { PersonId = account.PersonId!.Value, request.PublicId }).ToArrayAsync(cancellationToken);
        var directByPerson = direct.ToLookup(x => x.PersonId, x => x.PublicId);
        var result = new Dictionary<Guid, MainAccountSource>();
        foreach (var person in people)
        {
            var current = byPerson[person.Id].ToArray();
            if (current.Length > 1)
            { result[person.PublicId] = new(person.PublicId, null, null, null, "AmbiguousMainAccount", "La Identidad tiene más de una Cuenta principal.", []); continue; }
            var account = current.SingleOrDefault();
            var pending = requestsByPerson[person.Id].Where(request =>
            {
                if (request.EntityType == nameof(Person)) return true;
                using var payload = JsonDocument.Parse(request.PayloadJson);
                if (payload.RootElement.TryGetProperty("operationVariant", out var variant) && variant.GetString() == OperationVariant) return !request.Applied;
                return request.EntityId == account?.Id && !request.Applied && (request.OperationType == ExecutionOperationTypes.Delete
                    || (request.OperationType is ExecutionOperationTypes.UpdateAttributes or ExecutionOperationTypes.UpdateOwnership or ExecutionOperationTypes.UpdateMainAccount)
                        && ChangesIdentity(payload.RootElement));
            }).Select(x => x.PublicId).Concat(directByPerson[person.Id]).ToArray();
            var status = pending.Length > 0 ? "PendingMainAccountChange" : account is null ? "MissingMainAccount"
                : account.AccountType != "Named" || conflicts.Contains(account.Id) ? "MainAccountIdentityConflict" : "Available";
            var error = status switch
            {
                "PendingMainAccountChange" => "Hay una solicitud pendiente que puede modificar la Cuenta principal. No se puede usar MainAccountName.",
                "MissingMainAccount" => "La Identidad no tiene una Cuenta principal definida.",
                "MainAccountIdentityConflict" => "La Cuenta principal tiene un conflicto de identidad. No se puede usar MainAccountName.",
                _ => null
            };
            result[person.PublicId] = new(person.PublicId, account?.PublicId, account?.Username, account?.IdentityRevision, status, error, pending, account?.Status);
        }
        return result;
    }

    private static bool CurrentIdentityScopeMatches(Connector connector, string? scope)
    {
        try { return scope == ConnectorAccountIdentification.From(connector, 0).ExternalAccountScope; }
        catch (Exception) { return false; }
    }
}
