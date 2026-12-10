using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.AccountDiscovery;

/// <summary>Prepara identidades principales iniciales y conocidas antes de congelar las entradas de descubrimiento.</summary>
internal sealed partial class MainAccountIdentityRevalidationService(SataxisDbContext db,
    AccountDiscoverySourceReader sources, IAuditWriter audit, ILogger? logger = null)
{
    internal async Task<int> RevalidateAsync(CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            throw new AccountNamePolicyException("La comprobación externa de las Cuentas principales debe completarse antes de abrir la transacción de descubrimiento.");
        var links = await db.AccountTechnicalConnections.AsNoTracking()
            .Include(x => x.Account).ThenInclude(x => x!.Person)
            .Where(x => x.Account != null && x.Account.Person != null && x.Account.IsMainAccount
                && x.Account.AccountType == "Named" && x.ResolutionStatus == AccountTechnicalConnectionResolutionStatuses.Verified
                && x.ExternalAccountId != null && x.ExternalAccountId != "")
            .OrderBy(x => x.ConnectorId).ThenBy(x => x.AccountId).ToArrayAsync(ct);
        if (links.Length == 0) return await ResolveInitialIdentitiesAsync(ct);
        var people = links.Select(x => x.Account!.Person!).DistinctBy(x => x.Id).ToArray();
        var mains = await MainAccountService.ReadSourcesAsync(db, people, ct);
        var updated = 0;
        foreach (var group in links.GroupBy(x => x.ConnectorId))
        {
            AccountDiscoverySource source;
            try { source = await sources.LoadAsync(group.Key, ct); }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception) { ReportUnavailable(group.Key); continue; }
            foreach (var snapshot in group)
            {
                ct.ThrowIfCancellationRequested();
                var account = snapshot.Account!;
                if (!mains.TryGetValue(account.Person!.PublicId, out var main)
                    || main.AccountId != account.PublicId || main.IdentityRevision != account.IdentityRevision
                    || main.Status is not ("Available" or "MainAccountIdentityConflict") || main.PendingTaskIds.Count > 0
                    || !AccountIdentityContinuity.RequiresRevalidation(snapshot, source.Identification.ExternalAccountScope)
                    || snapshot.TechnicalConnectionId != source.Connector.TechnicalConnectionId
                    || snapshot.ExternalAccountIdType != source.Identification.ExternalAccountIdType
                    || snapshot.ObservedAccountName != account.Username)
                    continue;
                var proof = AccountIdentityContinuity.VerificationProof(snapshot.ResolutionEvidenceJson, snapshot.ExternalAccountIdType);
                if (proof is null) continue;
                var identity = new EnumeratedAccountIdentity(snapshot.ExternalAccountId!, account.Username)
                    { ContinuityEvidenceJson = proof };
                AccountIdentityVerification verification;
                // Sólo ID, nombre y prueba física. No se enumeran ni capturan permisos ajenos.
                try { verification = await sources.VerifyWithEvidenceAsync(source, identity, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception) { ReportUnavailable(group.Key); break; }
                if (!verification.Verified) continue;
                if (await PersistAsync(snapshot, source, proof, verification, ct)) updated++;
            }
        }
        if (updated > 0) logger?.LogInformation("Se revalidaron {Count} vínculos de Cuentas principales antes de congelar el descubrimiento.", updated);
        // Un vínculo conocido con ámbito anterior puede bloquear una inicialización
        // de la misma principal en otro Conector. Acreditar primero su continuidad.
        return updated + await ResolveInitialIdentitiesAsync(ct);
    }

    private async Task<bool> PersistAsync(AccountTechnicalConnection snapshot, AccountDiscoverySource source,
        string proof, AccountIdentityVerification verification, CancellationToken ct) => await SataxisEfTransaction.ExecuteAsync(db, async token =>
    {
        await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, token);
        if (db.ChangeTracker.Entries<Account>().Any(x => x.Entity.Id == snapshot.AccountId && x.State != EntityState.Unchanged))
            return false;
        var current = await db.AccountTechnicalConnections.SingleOrDefaultAsync(x => x.Id == snapshot.Id, token);
        if (current is null || db.Entry(current).State != EntityState.Unchanged) return false;
        await db.Entry(current).ReloadAsync(token);
        var account = await db.Accounts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == snapshot.AccountId, token);
        var before = snapshot.Account!;
        if (current.IsDeleted || !current.RowVersion.SequenceEqual(snapshot.RowVersion)
            || current.AccountId != snapshot.AccountId || current.ConnectorId != snapshot.ConnectorId
            || current.TechnicalConnectionId != snapshot.TechnicalConnectionId
            || account is null || !account.IsMainAccount || account.AccountType != "Named"
            || !await db.Persons.AnyAsync(x => x.Id == before.PersonId, token)
            || account.PersonId != before.PersonId || account.Username != before.Username
            || account.IdentityRevision != before.IdentityRevision || !account.RowVersion.SequenceEqual(before.RowVersion)
            || await db.Accounts.CountAsync(x => x.PersonId == before.PersonId && x.IsMainAccount, token) != 1
            || (await MainAccountService.FindBlockingTasksAsync(db, before.PersonId!.Value, before.Id, null, token)).Length > 0)
            return false;
        var actualSource = await sources.LoadAsync(snapshot.ConnectorId, token);
        if (actualSource.Revision != source.Revision
            || current.TechnicalConnectionId != actualSource.Connector.TechnicalConnectionId
            || actualSource.Identification.ExternalAccountScope != source.Identification.ExternalAccountScope
            || !AccountIdentityContinuity.CanRevalidate(current, snapshot.ExternalAccountId!,
                source.Identification.ExternalAccountIdType, proof)
            || await db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking().AnyAsync(x => !x.IsDeleted
                && x.Account != null && !x.Account.IsDeleted && x.AccountId != snapshot.AccountId
                && x.ConnectorId == snapshot.ConnectorId && x.ExternalAccountId == snapshot.ExternalAccountId
                && x.ExternalAccountIdType == source.Identification.ExternalAccountIdType, token))
            return false;
        var now = DateTimeOffset.UtcNow;
        var evidence = JsonNode.Parse(current.ResolutionEvidenceJson) as JsonObject ?? new JsonObject();
        evidence["mainAccountRevalidation"] = JsonSerializer.SerializeToNode(new { executor = "MainAccountDiscoveryPrerequisite",
            verifiedAt = now, sourceRevision = source.Revision, continuity = JsonSerializer.Deserialize<JsonElement>(proof) });
        if (source.Connector.TechnicalConnection.Type == TechnicalConnectionTypes.ActiveDirectoryLdap)
            evidence["distinguishedName"] = verification.DistinguishedName;
        current.ResolutionEvidenceJson = AccountIdentityContinuity.PreserveEvidence(current, evidence.ToJsonString(),
            source.Identification.ExternalAccountScope);
        current.ExternalScope = source.Identification.ExternalAccountScope;
        current.LastReconciledAt = now;
        current.LastOperationStatus = "IdentityResolved";
        await db.SaveChangesAsync(token);
        await audit.WriteAsync("RevalidateMainAccountIdentity", nameof(Account), account.PublicId,
            oldValues: new { ConnectorId = source.Connector.PublicId, snapshot.ExternalScope },
            newValues: new { ConnectorId = source.Connector.PublicId, current.ExternalScope, verifiedAt = now },
            cancellationToken: token, message: "Se confirmó el mismo objeto y nombre de la Cuenta principal antes de preparar el descubrimiento, sin modificar accesos ni titularidad.");
        return true;
    }, ct, IsolationLevel.Serializable);

    private void ReportUnavailable(long connectorId) => logger?.LogWarning(
        "No se pudo completar la comprobación de identidades principales del Conector {ConnectorId}; se conservaron los vínculos y sus incidencias.", connectorId);
}
