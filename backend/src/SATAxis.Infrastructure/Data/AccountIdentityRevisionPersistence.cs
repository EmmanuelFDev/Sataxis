using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using SATAxis.Domain.Entities;
using SATAxis.Domain.Common;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Data;

internal static class AccountIdentityRevisionPersistence
{
    internal static async Task TouchConnectionIdentitiesAsync(SataxisDbContext db, CancellationToken cancellationToken)
    {
        var ids = new HashSet<long>();
        foreach (var entry in db.ChangeTracker.Entries<AccountTechnicalConnection>())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            var status = entry.Property(x => x.ResolutionStatus);
            var conflictChanged = !Equals(status.OriginalValue, status.CurrentValue)
                && (IsConflict(status.OriginalValue) || IsConflict(status.CurrentValue));
            var identityChanged = entry.State is EntityState.Added or EntityState.Deleted || new[]
            {
                nameof(AccountTechnicalConnection.AccountId), nameof(AccountTechnicalConnection.ConnectorId),
                nameof(AccountTechnicalConnection.TechnicalConnectionId), nameof(AccountTechnicalConnection.ExternalAccountId),
                nameof(AccountTechnicalConnection.ExternalAccountIdType), nameof(AccountTechnicalConnection.ObservedAccountName),
                nameof(AccountTechnicalConnection.IsDeleted)
            }.Any(name => !Equals(entry.Property(name).OriginalValue, entry.Property(name).CurrentValue));
            var previousProof = AccountIdentityContinuity.ObjectProofRevision(
                entry.Property(x => x.ResolutionEvidenceJson).OriginalValue,
                entry.Property(x => x.ExternalAccountIdType).OriginalValue);
            var proofChanged = previousProof is not null && previousProof != AccountIdentityContinuity.ObjectProofRevision(
                entry.Entity.ResolutionEvidenceJson, entry.Entity.ExternalAccountIdType);
            var scopeChanged = !Equals(entry.Property(x => x.ExternalScope).OriginalValue, entry.Entity.ExternalScope);
            identityChanged |= proofChanged || (scopeChanged && !IsVerifiedScopeMaintenance(entry));
            if (!identityChanged && !conflictChanged) continue;
            ids.Add(entry.Entity.AccountId);
            if (entry.State != EntityState.Added) ids.Add(entry.Property(x => x.AccountId).OriginalValue);
        }
        ids.RemoveWhere(id => id <= 0);
        if (ids.Count == 0) return;
        foreach (var account in await db.Accounts.IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToArrayAsync(cancellationToken))
        {
            var accountEntry = db.Entry(account);
            // Una captura extensa pudo cargar este padre antes de que otro Conector
            // cambiara una relación distinta. Sólo refrescar si la Cuenta no tiene
            // cambios propios pendientes; nunca descartar una edición de negocio.
            if (accountEntry.State == EntityState.Unchanged)
                await accountEntry.ReloadAsync(cancellationToken);
            account.IdentityRevision = Guid.NewGuid();
        }
    }

    internal static async Task<bool> RebaseIdentityOnlyConflictAsync(
        DbUpdateConcurrencyException exception,
        CancellationToken cancellationToken)
    {
        if (exception.Entries.Count == 0 || exception.Entries.Any(entry => entry.Entity is not Account))
            return false;
        foreach (var entry in exception.Entries)
        {
            if (entry.State != EntityState.Modified
                || !entry.Property(nameof(Account.IdentityRevision)).IsModified
                || entry.Properties.Any(property => property.IsModified && property.Metadata.Name is not
                    (nameof(Account.IdentityRevision) or nameof(BaseEntity.UpdatedAt) or nameof(BaseEntity.UpdatedBySysUserId))))
                return false;
        }
        foreach (var entry in exception.Entries)
        {
            await entry.ReloadAsync(cancellationToken);
            ((Account)entry.Entity).IdentityRevision = Guid.NewGuid();
        }
        return true;
    }

    private static bool IsConflict(string status) => status is AccountTechnicalConnectionResolutionStatuses.Conflict
        or AccountTechnicalConnectionResolutionStatuses.Recreated;

    private static bool IsVerifiedScopeMaintenance(EntityEntry<AccountTechnicalConnection> entry)
    {
        if (entry.State != EntityState.Modified
            || entry.Property(x => x.IsDeleted).OriginalValue || entry.Entity.IsDeleted
            || entry.Entity.ResolutionStatus is not (AccountTechnicalConnectionResolutionStatuses.Verified
                or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
            || entry.Property(x => x.ResolutionStatus).OriginalValue != entry.Entity.ResolutionStatus
            || string.IsNullOrWhiteSpace(entry.Property(x => x.ObservedAccountName).OriginalValue)
            || entry.Property(x => x.ObservedAccountName).OriginalValue != entry.Entity.ObservedAccountName)
            return false;
        var previous = new AccountTechnicalConnection
        {
            ResolutionStatus = entry.Property(x => x.ResolutionStatus).OriginalValue,
            ExternalAccountId = entry.Property(x => x.ExternalAccountId).OriginalValue,
            ExternalAccountIdType = entry.Property(x => x.ExternalAccountIdType).OriginalValue,
            ResolutionEvidenceJson = entry.Property(x => x.ResolutionEvidenceJson).OriginalValue
        };
        return AccountIdentityContinuity.CanRevalidate(previous, entry.Entity.ExternalAccountId ?? "",
            entry.Entity.ExternalAccountIdType ?? "", entry.Entity.ResolutionEvidenceJson);
    }

    internal static void Apply(EntityEntry<BaseEntity> entry, Account account)
    {
        var identityChanged = entry.State == EntityState.Added || new[]
        {
            nameof(Account.PersonId), nameof(Account.Username), nameof(Account.Domain),
            nameof(Account.AccountType), nameof(Account.IsMainAccount), nameof(Account.IsDeleted)
        }.Any(name => !Equals(entry.Property(name).OriginalValue, entry.Property(name).CurrentValue));

        // Una transferencia o baja no transfiere ni promociona la selección principal.
        if (account.IsDeleted || !account.PersonId.HasValue || account.AccountType != "Named"
            || (entry.State != EntityState.Added
                && !Equals(entry.Property(nameof(Account.PersonId)).OriginalValue, account.PersonId)))
            account.IsMainAccount = false;

        if (identityChanged) account.IdentityRevision = Guid.NewGuid();
    }
}
