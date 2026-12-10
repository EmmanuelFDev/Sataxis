using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    private async Task<IReadOnlyDictionary<Guid, InitialMainAccountResolution>> PrepareRetryInitialPrincipalsAsync(
        long previousRunId, IReadOnlyDictionary<long, IReadOnlyList<long>> destinations, CancellationToken ct)
    {
        var mains = new Dictionary<Guid, MainAccountSource>();
        var recovered = new Dictionary<Guid, InitialMainAccountResolution>();
        foreach (var connectorId in destinations.Keys)
        {
            var previous = await db.AccountDiscoveryExecutions.AsNoTracking().SingleOrDefaultAsync(
                value => value.CertificationCampaignRunId == previousRunId && value.ConnectorId == connectorId, ct);
            if (previous is not { EnumerationComplete: false, FinishedAt: not null }) continue;
            var policy = Deserialize<AccountPolicyView>(previous.PolicySnapshotJson);
            if (policy.Policy is null || !policy.RequiredVariables.Contains("MainAccountName")) continue;
            var frozen = Deserialize<AccountDiscoveryPersonInput[]>(previous.PersonInputsJson);
            var accountIds = frozen.Where(input => input.MainAccount?.AccountId is not null)
                .Select(input => input.MainAccount!.AccountId!.Value).ToArray();
            var proofs = await db.AuditLogs.AsNoTracking().Where(log => log.Action == "ResolveInitialMainAccountIdentity"
                    && log.TargetEntityType == nameof(Account) && log.TargetEntityPublicId.HasValue
                    && accountIds.Contains(log.TargetEntityPublicId.Value))
                .OrderBy(log => log.Id).Select(log => log.NewValuesJson).ToArrayAsync(ct);
            foreach (var json in proofs)
            {
                var evidence = JsonSerializer.Deserialize<InitialMainAccountRetryEvidence>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
                if (evidence?.RetryOfCertificationRunId != previousRunId || evidence.InitialResolution is not { } proof) continue;
                recovered[proof.AccountId] = recovered.TryGetValue(proof.AccountId, out var earlier)
                    && earlier.IdentityRevision == proof.PreviousIdentityRevision
                    && earlier.PersonId == proof.PersonId && earlier.Username == proof.Username
                    ? proof with { PreviousIdentityRevision = earlier.PreviousIdentityRevision } : proof;
            }
            var current = recovered.Count > 0
                ? await inputs.ReadRetryBaselineAsync(policy.Policy, recovered, ct) : await inputs.ReadAsync(policy.Policy, ct);
            if ((await policies.ReadAsync(policy.ConnectorId, ct)).Revision != policy.Revision
                || PopulationRevision(current) != PopulationRevision(frozen))
                throw new AccountNamePolicyException("Cambió una dependencia de descubrimiento desde la ejecución original. El reintento no puede reemplazarla; inicie una nueva ejecución.");
            var source = await sources.LoadAsync(connectorId, ct);
            if (!string.IsNullOrWhiteSpace(previous.SourceRevision) && source.Revision != previous.SourceRevision)
                throw new AccountNamePolicyException("Cambió el origen de descubrimiento desde la ejecución original. Inicie una nueva ejecución.");
            foreach (var input in frozen)
                if (input.MainAccount is { CanUse: true, AccountId: not null } main)
                    mains.TryAdd(main.AccountId.Value, main);
        }
        if (mains.Count == 0) return new Dictionary<Guid, InitialMainAccountResolution>();
        // Sólo completar vínculos que seguían vacíos y con la revisión original.
        // La prueba se obtiene y confirma antes de abrir la transacción del plan.
        return await new MainAccountIdentityRevalidationService(db, sources, audit, logger)
            .ResolveRetryInitialIdentitiesAsync(mains, previousRunId, recovered, ct);
    }

    private sealed record InitialMainAccountRetryEvidence(long? RetryOfCertificationRunId,
        InitialMainAccountResolution? InitialResolution);
}
