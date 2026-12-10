using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private static QueueResourceKey PhysicalIdentity(AccountTechnicalConnection link)
    {
        var identity = string.Join("|", CanonicalId(link.TechnicalConnectionId),
            NormalizeResourcePart(link.ExternalScope), NormalizeResourcePart(link.ExternalAccountIdType),
            NormalizeResourcePart(link.ExternalAccountId));
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));
        return new($"external-identity:{CanonicalId(link.TechnicalConnectionId)}:{hash}",
            $"la identidad externa resuelta de la Conexión Técnica #{link.TechnicalConnectionId}");
    }

    private async Task AddPhysicalAliasesAsync(IEnumerable<AccountTechnicalConnection> links,
        List<QueueResourceKey> resources, CancellationToken ct)
    {
        var candidates = links.Where(x => !string.IsNullOrWhiteSpace(x.ExternalAccountId)
            && x.ResolutionStatus is (AccountTechnicalConnectionResolutionStatuses.Verified
                or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
            && (x.ExternalAccountIdType == "SapClientUserName"
                || x.ExternalAccountIdType is ("SID" or "SqlDatabasePrincipal" or "SqlTableKey")
                    && !string.IsNullOrWhiteSpace(x.ResolutionEvidenceJson) && x.ResolutionEvidenceJson != "{}")).ToArray();
        if (candidates.Length == 0) return;
        var ids = candidates.Select(x => x.TechnicalConnectionId).Distinct().ToArray();
        var providers = await _db.TechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Type, ct);
        QueueResourceKey? Key(AccountTechnicalConnection link)
        {
            if (!providers.TryGetValue(link.TechnicalConnectionId, out var provider)) return null;
            if (link.ExternalAccountIdType == "SapClientUserName"
                && provider is (TechnicalConnectionTypes.SapRoles or TechnicalConnectionTypes.SapHana)
                && link.ResolutionStatus is AccountTechnicalConnectionResolutionStatuses.Verified
                    or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
            {
                var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(NormalizeResourcePart(link.ExternalAccountId))));
                return new($"sap-client-user:{CanonicalId(link.TechnicalConnectionId)}:{hash}",
                    $"la identidad SAP de la Conexión Técnica #{link.TechnicalConnectionId}");
            }
            return AccountIdentityContinuity.PhysicalObjectKey(link, provider) is { } proof
                ? new($"verified-object:{CanonicalId(link.TechnicalConnectionId)}:{proof}",
                    $"el objeto externo verificado de la Conexión Técnica #{link.TechnicalConnectionId}") : null;
        }

        var keys = candidates.Select(Key).OfType<QueueResourceKey>().DistinctBy(x => x.Key).ToArray();
        if (keys.Length == 0) return;
        resources.AddRange(keys);
        // El Worker anterior compara sólo la clave con revisión. Publicar también las de
        // los alias verificados permite que respete la reserva si reclama en segundo lugar.
        var externalIds = candidates.Select(x => x.ExternalAccountId).Distinct().ToArray();
        var aliases = await _db.AccountTechnicalConnections.AsNoTracking()
            .Where(x => ids.Contains(x.TechnicalConnectionId) && externalIds.Contains(x.ExternalAccountId)).ToArrayAsync(ct);
        var known = keys.Select(x => x.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var alias in aliases)
            if (Key(alias) is { } key && known.Contains(key.Key)) resources.Add(PhysicalIdentity(alias) with { Description = key.Description });
    }

    private async Task<QueueResourceKey?> FindRunningConflictAsync(ExecutionQueueItem item, HashSet<string> requested,
        ExecutionQueueItem running, Dictionary<long, IReadOnlyList<QueueResourceKey>> reconstructed, CancellationToken ct)
    {
        var held = ParseResourceKeys(running.ResourceKeysJson);
        var writingPerson = item.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation;
        var otherPerson = running.JobType == ExecutionQueueTypes.AccessModelPersonReconciliation;
        // Una versión antigua pudo guardar sólo la Persona o una clave ilegible.
        if (writingPerson && otherPerson && (requested.Contains(PersonReconciliationWriterResourceKey)
            || held.Any(x => x is null || string.IsNullOrWhiteSpace(x.Key) || x.Key == PersonReconciliationWriterResourceKey)
            || !held.Any(x => x.Key.StartsWith("external-identity:", StringComparison.Ordinal))))
            return new(PersonReconciliationWriterResourceKey, "la escritura del acceso técnico efectivo");
        bool Matches(QueueResourceKey key) => key is not null && !string.IsNullOrWhiteSpace(key.Key)
            && (requested.Contains(key.Key) || requested.Contains(NormalizeLinkKey(key.Key)));
        var collision = held.FirstOrDefault(Matches);
        if (collision is not null || !writingPerson && !IsAccessRemediationJob(item.JobType)
            || !otherPerson && !IsAccessRemediationJob(running.JobType)) return collision;

        // Un Worker anterior pudo capturar sólo el vínculo, o sólo la identidad con revisión.
        // Completar las claves una vez por reclamo, sin sustituir lo que guardó el escritor.
        bool Has(string prefix) => held.Any(x => x?.Key?.StartsWith(prefix, StringComparison.Ordinal) == true);
        bool Needs(string prefix) => !Has(prefix) && requested.Any(x => x.StartsWith(prefix, StringComparison.Ordinal));
        if (Has("external-identity:") && !Needs("sap-client-user:") && !Needs("verified-object:")) return null;
        if (!reconstructed.TryGetValue(running.Id, out var resolved))
            reconstructed[running.Id] = resolved = await ResolveResourceKeysAsync(running, ct);
        return resolved.FirstOrDefault(Matches);
    }

    internal static string NormalizeLinkKey(string key)
    {
        // El formato de dos identificadores representa Cuenta + Conector, no el Id del vínculo.
        var separator = key.IndexOf(':');
        if (separator < 1 || !long.TryParse(key.AsSpan(separator + 1), System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture, out var id) || id <= 0) return key;
        return key[..separator].ToLowerInvariant() switch
        {
            "accounttechnicalconnection" or "account-technical-connection" => $"account-technical-connection:{CanonicalId(id)}",
            "account" => $"account:{id}",
            _ => key
        };
    }

    private async Task<bool> TryReservePersonTargetsAsync(ExecutionQueueItem item, List<QueueResourceKey> resources,
        CancellationToken ct)
    {
        if (item.EntityType != nameof(Person) || item.EntityId is not > 0) return false;
        var person = item.EntityId.Value;
        resources.Add(new($"person-access:{CanonicalId(person)}", "el acceso efectivo de la Persona"));
        PolicyAccessReconciliationScope scope;
        try
        {
            var operation = JsonSerializer.Deserialize<AccessModelPersonReconciliationRequest>(item.PayloadJson);
            if (operation?.PersonId != person || operation.ReconciliationScope is not { } captured
                || captured.ReconcileAccountSelection || captured.TechnicalPermissionIds is null
                || captured.TechnicalRoleIds is null || !captured.HasTechnicalTargets) return false;
            scope = captured;
            if (item.ParentExecutionQueueItemId is long parent)
            {
                var snapshot = await _db.AccessChangeEntitySnapshots.AsNoTracking().SingleOrDefaultAsync(x =>
                    x.ExecutionQueueItemId == parent && !x.IsDeleted && x.AppliedAt != null && x.RevertedAt == null, ct);
                if (snapshot is null || PolicyAccessReconciliationCheckpoint.Read(snapshot.ApplicationCheckpointJson) is not { } checkpoint
                    || checkpoint.EntityType != snapshot.EntityType || checkpoint.EntityId != snapshot.EntityId
                    || !ModelChangeAdmissionGuard.MatchesContinuation(item, checkpoint)) return false;
            }
        }
        catch (JsonException) { return false; }
        catch (InvalidOperationException ex) when (ex.InnerException is JsonException) { return false; }
        // Una lista explícita limita las Cuentas. Las continuaciones con preparación dinámica
        // pueden incorporar receptoras después de la captura y necesitan la selección completa.
        var selected = scope.AccountIds?.Distinct().ToArray();
        if (selected is not null && item.ParentExecutionQueueItemId is long originId)
        {
            var origin = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
                .SingleOrDefaultAsync(x => x.Id == originId && !x.IsDeleted, ct);
            if (origin is null) return false;
            if (FormalLogicalAccountCause.ReadAssignmentType(origin) is not null
                || origin.RequestSource is FormalLogicalAccountCause.ContinuationSource or LogicalAccountPackageContinuation.Source)
                selected = null;
        }
        var query = _db.Accounts.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted && x.PersonId == person);
        if (selected is not null) query = query.Where(x => selected.Contains(x.Id));
        var accounts = await query.Select(x => x.Id).ToArrayAsync(ct);
        if (accounts.Length == 0 || selected is not null && selected.Length != accounts.Length) return false;
        var links = await _db.AccountTechnicalConnections.IgnoreQueryFilters().AsNoTracking()
            .Where(x => !x.IsDeleted && accounts.Contains(x.AccountId)).ToArrayAsync(ct);
        if (accounts.Except(links.Select(x => x.AccountId)).Any() || links.Any(link =>
                link.ResolutionStatus is not (AccountTechnicalConnectionResolutionStatuses.Verified
                    or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
                || string.IsNullOrWhiteSpace(link.ExternalAccountId) || link.TechnicalConnectionId <= 0)) return false;
        foreach (var account in accounts) resources.Add(new($"account:{account}", $"Cuenta #{account}"));
        foreach (var link in links)
        {
            resources.Add(new($"accounttechnicalconnection:{link.Id}", $"Cuenta-Conector #{link.Id}"));
            resources.Add(new($"account-technical-connection:{CanonicalId(link.Id)}", $"Cuenta-Conector #{link.Id}"));
            resources.Add(PhysicalIdentity(link));
        }
        await AddPhysicalAliasesAsync(links, resources, ct);
        return true;
    }
}
