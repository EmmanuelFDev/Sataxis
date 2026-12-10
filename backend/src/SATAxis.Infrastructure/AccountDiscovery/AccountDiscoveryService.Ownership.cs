using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    private async Task<Guid?> FindResolvableOwnerAsync(long connectorId, string externalScope, string externalAccountIdType,
        EnumeratedAccountIdentity identity, bool caseSensitive, CancellationToken cancellationToken)
    {
        var verified = await FindVerifiedOwnerAsync(connectorId, externalScope, externalAccountIdType,
            identity, caseSensitive, cancellationToken);
        if (verified.HasValue) return verified;

        // Un identificador externo ya registrado, incluso en conflicto, no se reemplaza por
        // una coincidencia de nombre. La Cuenta pendiente sólo sirve para este primer vínculo.
        if (await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            .AnyAsync(link => link.ConnectorId == connectorId && !link.IsDeleted
                && link.Account != null && !link.Account.IsDeleted
                && link.ExternalScope == externalScope && link.ExternalAccountIdType == externalAccountIdType
                && link.ExternalAccountId == identity.ExternalId, cancellationToken))
            return null;

        var links = await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            .Include(link => link.Account).ThenInclude(account => account!.Person)
            .Include(link => link.Connector).ThenInclude(connector => connector!.TechnicalConnection)
            .Where(link => link.ConnectorId == connectorId && !link.IsDeleted
                && link.Account != null && !link.Account.IsDeleted && link.Account.Username == identity.Name)
            .ToArrayAsync(cancellationToken);
        var sameName = links.Where(link => string.Equals(link.Account!.Username, identity.Name, StringComparison.Ordinal)).ToArray();
        if (sameName.Length != 1) return null;
        var pending = sameName[0];
        var account = pending.Account!;
        if (pending.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.PendingResolution
            || !string.IsNullOrEmpty(pending.ExternalAccountId)
            || !string.IsNullOrEmpty(pending.ExternalScope) && pending.ExternalScope != externalScope
            || !string.IsNullOrEmpty(pending.ExternalAccountIdType) && pending.ExternalAccountIdType != externalAccountIdType
            || account.Status != "Active" || account.AccountType != "Named" || account.Person is null
            || account.TechnicalPlatformId != pending.Connector!.TechnicalConnection.TechnicalPlatformId)
            return null;
        return account.Person.PublicId;
    }

    private async Task<Guid?> FindVerifiedOwnerAsync(long connectorId, string externalScope, string externalAccountIdType,
        EnumeratedAccountIdentity identity, bool caseSensitive, CancellationToken cancellationToken)
    {
        var links = await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            .Include(link => link.Account).ThenInclude(account => account!.Person)
            .Include(link => link.Connector).ThenInclude(connector => connector!.TechnicalConnection)
            .Where(link => link.ConnectorId == connectorId && link.ExternalScope == externalScope
                && link.ExternalAccountIdType == externalAccountIdType && link.ExternalAccountId == identity.ExternalId)
            .ToArrayAsync(cancellationToken);
        var active = links.Where(link => !link.IsDeleted && link.Account is { IsDeleted: false }).ToArray();
        if (active.Length != 1) return null;
        var verified = active[0];
        var account = verified.Account!;
        var comparison = caseSensitive ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
        // La clave natural SAP acredita el titular dentro del ámbito ya confirmado.
        // No prueba continuidad ante un cambio de destino ni una recreación de la Cuenta.
        var identityVerified = verified.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Verified
            || verified.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                && verified.ExternalAccountIdType == "SapClientUserName"
                && verified.Connector?.TechnicalConnection.Type is TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana;
        if (!identityVerified
            || account.AccountType != "Named" || account.Person is null
            || !string.Equals(account.Username, identity.Name, comparison)
            || !string.Equals(verified.ObservedAccountName, identity.Name, comparison)
            || links.Any(link => link.Account?.PersonId.HasValue == true && link.Account.PersonId != account.PersonId))
            return null;
        return account.Person.PublicId;
    }
}
