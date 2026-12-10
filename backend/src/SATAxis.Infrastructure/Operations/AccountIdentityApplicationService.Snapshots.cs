using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class AccountIdentityApplicationService
{
    private async Task<OwnershipSnapshot> ReadSnapshotAsync(long accountId, long? targetPersonId, CancellationToken ct)
    {
        var account = await db.Accounts.AsNoTracking().SingleAsync(x => x.Id == accountId, ct);
        async Task<OwnershipPerson?> PersonAsync(long? id)
        {
            if (!id.HasValue) return null;
            var person = await db.Persons.IgnoreQueryFilters().AsNoTracking().SingleAsync(x => x.Id == id, ct);
            return new(person.Id, person.PublicId, Convert.ToBase64String(person.RowVersion), person.IsDeleted);
        }
        var previous = await PersonAsync(account.PersonId); var target = await PersonAsync(targetPersonId);
        var connections = await (from link in db.AccountTechnicalConnections.AsNoTracking()
            join connector in db.Connectors.IgnoreQueryFilters().AsNoTracking() on link.ConnectorId equals connector.Id
            join connection in db.TechnicalConnections.IgnoreQueryFilters().AsNoTracking() on link.TechnicalConnectionId equals connection.Id
            where link.AccountId == account.Id
            orderby link.Id
            select new { Link = link, connection.TechnicalPlatformId }).ToArrayAsync(ct);
        return new(account.PublicId, account.Username, previous?.Id, account.IsMainAccount, Convert.ToBase64String(account.RowVersion),
            account.IdentityRevision, previous, target, connections.Select(x => new OwnershipConnection(x.Link.Id,
                x.Link.ConnectorId, x.TechnicalPlatformId, x.Link.ExternalAccountId, x.Link.ExternalAccountIdType,
                x.Link.ExternalScope, x.Link.ResolutionStatus)).ToArray());
    }

    private static OwnershipSnapshot ReadSnapshot(string json)
        => JsonSerializer.Deserialize<OwnershipSnapshot>(json) ?? throw new InvalidOperationException("La fotografía de titularidad no es válida.");

    private static long[] AffectedPeople(OwnershipSnapshot snapshot)
        => new[] { snapshot.PreviousPerson?.InternalId, snapshot.TargetPerson?.InternalId }
            .Where(x => x.HasValue).Select(x => x!.Value).Distinct().Order().ToArray();

    private static bool SameJson(string left, string right)
        => ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(left) == ExecutionQueueModelRegistration.ComputeCanonicalJsonHash(right);

    private sealed record OwnershipSnapshot(Guid Id, string Username, Guid? PersonId, bool IsMainAccount, string RowVersion,
        Guid IdentityRevision, OwnershipPerson? PreviousPerson, OwnershipPerson? TargetPerson, OwnershipConnection[] ConnectionTargets);
    private sealed record OwnershipPerson(long InternalId, Guid Id, string RowVersion, bool IsDeleted);
    private sealed record OwnershipConnection(long Id, long ConnectorId, long PlatformInternalId,
        string? ExternalAccountId, string? ExternalAccountIdType, string? ExternalScope, string ResolutionStatus);
}
