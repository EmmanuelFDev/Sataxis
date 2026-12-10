using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.AccountDiscovery;

internal sealed partial class MainAccountIdentityRevalidationService
{
    internal async Task<IReadOnlyDictionary<Guid, InitialMainAccountResolution>> ResolveRetryInitialIdentitiesAsync(
        IReadOnlyDictionary<Guid, MainAccountSource> frozenMains, long retryOfRunId,
        IReadOnlyDictionary<Guid, InitialMainAccountResolution> previousResolutions, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            throw new AccountNamePolicyException("La comprobación externa de las Cuentas principales debe completarse antes de abrir la transacción de descubrimiento.");
        var resolutions = new Dictionary<Guid, InitialMainAccountResolution>(previousResolutions);
        await ResolveInitialIdentitiesAsync(ct, frozenMains, resolutions, retryOfRunId);
        return resolutions;
    }

    private async Task<int> ResolveInitialIdentitiesAsync(CancellationToken ct,
        IReadOnlyDictionary<Guid, MainAccountSource>? frozenMains = null,
        IDictionary<Guid, InitialMainAccountResolution>? resolutions = null, long? retryOfRunId = null)
    {
        var candidates = await db.AccountTechnicalConnections.AsNoTracking()
            .Where(link => link.Account != null && link.Account.Person != null && link.Account.IsMainAccount
                && link.Account.AccountType == "Named"
                && link.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.PendingResolution
                && (link.ExternalAccountId == null || link.ExternalAccountId == ""))
            .OrderBy(link => link.ConnectorId).ThenBy(link => link.AccountId)
            .Select(link => new { link.Id, link.ConnectorId }).ToArrayAsync(ct);
        var initialized = 0;
        foreach (var group in candidates.GroupBy(link => link.ConnectorId))
        {
            AccountDiscoverySource source;
            Dictionary<string, List<EnumeratedAccountIdentity>> identities;
            try
            {
                source = await sources.LoadAsync(group.Key, ct);
                identities = await ReadInitialIdentitiesAsync(source, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { ReportUnavailable(group.Key); continue; }

            foreach (var candidate in group)
            {
                // Releer por vínculo: preparar otro Conector de la misma Cuenta pudo
                // renovar su revisión. La comprobación externa conserva esta fotografía.
                var snapshot = await db.AccountTechnicalConnections.AsNoTracking()
                    .Include(link => link.Account).ThenInclude(account => account!.Person)
                    .SingleOrDefaultAsync(link => link.Id == candidate.Id, ct);
                if (frozenMains is not null)
                {
                    if (snapshot?.Account?.Person is null
                        || !frozenMains.TryGetValue(snapshot.Account.PublicId, out var frozen)
                        || frozen.PersonId != snapshot.Account.Person.PublicId || !frozen.CanUse
                        || frozen.Username != snapshot.Account.Username || frozen.PendingTaskIds.Count > 0)
                        continue;
                    var expectedRevision = resolutions is not null
                        && resolutions.TryGetValue(snapshot.Account.PublicId, out var ownResolution)
                        ? ownResolution.IdentityRevision : frozen.IdentityRevision;
                    if (expectedRevision != snapshot.Account.IdentityRevision) continue;
                }
                if (snapshot?.Account?.Person is null || !IsInitialIdentity(snapshot)
                    || !snapshot.Account.IsMainAccount || snapshot.Account.AccountType != "Named"
                    || snapshot.Account.TechnicalPlatformId != source.Connector.TechnicalConnection.TechnicalPlatformId
                    || snapshot.TechnicalConnectionId != source.Connector.TechnicalConnectionId
                    || !identities.TryGetValue(snapshot.Account.Username, out var matches) || matches.Count != 1)
                    continue;
                var main = (await MainAccountService.ReadSourcesAsync(db, [snapshot.Account.Person], ct))
                    [snapshot.Account.Person.PublicId];
                if (!main.CanUse || main.AccountId != snapshot.Account.PublicId
                    || main.IdentityRevision != snapshot.Account.IdentityRevision) continue;
                var identity = matches[0];
                if (source.Identification.ExternalAccountIdType == "SID"
                    && AccountIdentityContinuity.VerificationProof(identity.ContinuityEvidenceJson, "SID") is null)
                    continue;
                AccountIdentityVerification verification;
                try { verification = await sources.VerifyWithEvidenceAsync(source, identity, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception) { ReportUnavailable(group.Key); break; }
                if (!verification.Verified) continue;
                var resolution = await PersistInitialIdentityAsync(snapshot, source, identity, verification, ct, retryOfRunId);
                if (resolution is not null)
                {
                    initialized++;
                    if (resolutions is not null)
                        resolutions[resolution.AccountId] = resolutions.TryGetValue(resolution.AccountId, out var previous)
                            ? resolution with { PreviousIdentityRevision = previous.PreviousIdentityRevision } : resolution;
                }
            }
        }
        if (initialized > 0) logger?.LogInformation(
            "Se identificaron {Count} vínculos iniciales de Cuentas principales antes de congelar el descubrimiento.", initialized);
        return initialized;
    }

    private async Task<Dictionary<string, List<EnumeratedAccountIdentity>>> ReadInitialIdentitiesAsync(
        AccountDiscoverySource source, CancellationToken ct)
    {
        var result = new Dictionary<string, List<EnumeratedAccountIdentity>>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        // Consumir toda la lectura antes de aceptar un nombre: un lote posterior
        // puede contener su duplicado o indicar que la enumeración quedó incompleta.
        await foreach (var identity in sources.EnumerateAsync(source, ct).WithCancellation(ct))
        {
            if (string.IsNullOrWhiteSpace(identity.ExternalId) || identity.ExternalId.Length > 512
                || string.IsNullOrWhiteSpace(identity.Name) || identity.Name.Length > AccountNamePolicyTemplate.MaximumValueLength
                || identity.Kind is not ("Account" or "Group" or "System") || !ids.Add(identity.ExternalId))
                throw new AccountNamePolicyException("El origen devolvió una identidad inválida o repetida al preparar las Cuentas principales.");
            if (identity.Kind != "Account") continue;
            if (!result.TryGetValue(identity.Name, out var matches)) result[identity.Name] = matches = [];
            matches.Add(identity);
        }
        return result;
    }

    private static bool IsInitialIdentity(AccountTechnicalConnection link) =>
        !link.IsDeleted && link.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.PendingResolution
        && string.IsNullOrWhiteSpace(link.ExternalAccountId) && string.IsNullOrWhiteSpace(link.ExternalAccountIdType)
        && string.IsNullOrWhiteSpace(link.ExternalScope) && string.IsNullOrWhiteSpace(link.ObservedAccountName);

    private Task<InitialMainAccountResolution?> PersistInitialIdentityAsync(AccountTechnicalConnection snapshot, AccountDiscoverySource source,
        EnumeratedAccountIdentity identity, AccountIdentityVerification verification, CancellationToken ct, long? retryOfRunId)
        => SataxisEfTransaction.ExecuteAsync(db, async token =>
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, token);
        if (db.ChangeTracker.Entries<Account>().Any(entry => entry.Entity.Id == snapshot.AccountId
            && entry.State != EntityState.Unchanged)) return null;
        var current = await db.AccountTechnicalConnections.SingleOrDefaultAsync(link => link.Id == snapshot.Id, token);
        if (current is null || db.Entry(current).State != EntityState.Unchanged) return null;
        await db.Entry(current).ReloadAsync(token);
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(value => value.Id == snapshot.AccountId, token);
        var before = snapshot.Account!;
        if (!IsInitialIdentity(current) || !current.RowVersion.SequenceEqual(snapshot.RowVersion)
            || current.AccountId != snapshot.AccountId || current.ConnectorId != snapshot.ConnectorId
            || current.TechnicalConnectionId != snapshot.TechnicalConnectionId
            || account is null || !account.IsMainAccount || account.AccountType != "Named"
            || account.TechnicalPlatformId != source.Connector.TechnicalConnection.TechnicalPlatformId
            || account.PersonId != before.PersonId || account.Username != before.Username
            || identity.Name != account.Username || account.Username != account.Username.Trim()
            || account.IdentityRevision != before.IdentityRevision || !account.RowVersion.SequenceEqual(before.RowVersion)
            || !await db.Persons.AnyAsync(person => person.Id == before.PersonId, token)
            || await db.Accounts.CountAsync(value => value.PersonId == before.PersonId && value.IsMainAccount, token) != 1
            || (await MainAccountService.FindBlockingTasksAsync(db, before.PersonId!.Value, before.Id, null, token)).Length > 0)
            return null;

        var actualSource = await sources.LoadAsync(snapshot.ConnectorId, token);
        if (actualSource.Revision != source.Revision
            || current.TechnicalConnectionId != actualSource.Connector.TechnicalConnectionId
            || await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking().AnyAsync(link =>
                !link.IsDeleted && link.Account != null && !link.Account.IsDeleted && link.Id != current.Id
                && link.ConnectorId == current.ConnectorId
                && (link.Account.Username == account.Username
                    || link.ExternalAccountId == identity.ExternalId
                        && link.ExternalAccountIdType == source.Identification.ExternalAccountIdType), token))
            return null;
        var main = (await MainAccountService.ReadSourcesAsync(db, [before.Person!], token))[before.Person!.PublicId];
        if (!main.CanUse || main.AccountId != account.PublicId || main.IdentityRevision != account.IdentityRevision)
            return null;

        var now = DateTimeOffset.UtcNow;
        var evidence = JsonNode.Parse(current.ResolutionEvidenceJson) as JsonObject ?? new JsonObject();
        evidence["executor"] = "MainAccountInitialIdentification";
        evidence["verifiedAt"] = JsonSerializer.SerializeToNode(now);
        evidence["sourceRevision"] = source.Revision;
        evidence["continuity"] = JsonNode.Parse(identity.ContinuityEvidenceJson);
        if (verification.DistinguishedName is not null) evidence["distinguishedName"] = verification.DistinguishedName;
        current.ExternalAccountId = identity.ExternalId;
        current.ExternalAccountIdType = source.Identification.ExternalAccountIdType;
        current.ExternalScope = source.Identification.ExternalAccountScope;
        current.ObservedAccountName = identity.Name;
        current.ResolutionStatus = actualSource.VerifiedResolutionStatus;
        current.ResolutionEvidenceJson = evidence.ToJsonString();
        current.LastReconciledAt = now;
        current.LastOperationStatus = "IdentityResolved";
        // La primera identidad sí renueva IdentityRevision. La fotografía se crea
        // después; nunca se exceptúan los cambios reales que ocurran durante la ejecución.
        await db.SaveChangesAsync(token);
        var revision = await db.Accounts.AsNoTracking().Where(value => value.Id == account.Id)
            .Select(value => value.IdentityRevision).SingleAsync(token);
        var resolution = new InitialMainAccountResolution(before.Person!.PublicId, account.PublicId, account.Username,
            before.IdentityRevision, revision);
        await audit.WriteAsync("ResolveInitialMainAccountIdentity", nameof(Account), account.PublicId,
            newValues: new { ConnectorId = source.Connector.PublicId, current.ExternalAccountId,
                current.ExternalAccountIdType, current.ExternalScope, current.ObservedAccountName, verifiedAt = now,
                RetryOfCertificationRunId = retryOfRunId, InitialResolution = resolution },
            cancellationToken: token,
            message: "Se identificó la Cuenta principal en su Conector antes de preparar el descubrimiento, sin modificar accesos ni titularidad.");
        return resolution;
    }, ct, IsolationLevel.Serializable);
}
