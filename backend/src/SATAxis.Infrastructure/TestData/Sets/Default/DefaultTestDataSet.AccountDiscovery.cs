using SATAxis.Infrastructure.Services;
using SATAxis.Application.TestData.Sets.Default;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.TestData.Sets.Default;

public sealed partial class DefaultTestDataSet
{
    private async Task CollectRuntimeDiscoveryDependenciesAsync(TestDataManifest manifest, CancellationToken ct)
    {
        var runs = manifest.Get<CertificationCampaignRun>();
        var executions = await _db.AccountDiscoveryExecutions.IgnoreQueryFilters()
            .Where(x => runs.Contains(x.CertificationCampaignRunId)).Select(x => x.Id).ToArrayAsync(ct);
        var observations = await _db.AccountDiscoveryObservations.IgnoreQueryFilters()
            .Where(x => executions.Contains(x.AccountDiscoveryExecutionId)).ToArrayAsync(ct);
        var observationIds = observations.Select(x => x.Id).ToArray();
        var decisions = await _db.AccountOwnershipResolutions.IgnoreQueryFilters()
            .Where(x => observationIds.Contains(x.AccountDiscoveryObservationId)).Select(x => x.Id).ToArrayAsync(ct);
        var connectors = manifest.Get<Connector>(); var people = manifest.Get<Person>(); var accounts = manifest.Get<Account>();
        if (await _db.AccountDiscoveryExecutions.IgnoreQueryFilters().AnyAsync(x => !executions.Contains(x.Id) && connectors.Contains(x.ConnectorId), ct)
            || await _db.AccountDiscoveryObservations.IgnoreQueryFilters().AnyAsync(x => !observationIds.Contains(x.Id)
                && (x.PersonId.HasValue && people.Contains(x.PersonId.Value) || x.AccountId.HasValue && accounts.Contains(x.AccountId.Value)
                    || x.AccountOwnershipResolutionId.HasValue && decisions.Contains(x.AccountOwnershipResolutionId.Value)), ct)
            || await _db.AccountOwnershipResolutions.IgnoreQueryFilters().AnyAsync(x => !decisions.Contains(x.Id) && people.Contains(x.PersonId), ct))
            throw new InvalidOperationException("El escenario conserva referencias desde una certificación o resolución de titularidad ajena. No se puede retirar sin perder esa historia.");
        // Sólo incorporar Cuentas creadas por este descubrimiento para Personas administradas por el escenario.
        var discoveredAccounts = await (from observation in _db.AccountDiscoveryObservations.IgnoreQueryFilters()
            join execution in _db.AccountDiscoveryExecutions.IgnoreQueryFilters() on observation.AccountDiscoveryExecutionId equals execution.Id
            join account in _db.Accounts.IgnoreQueryFilters() on observation.AccountId equals account.Id
            where executions.Contains(execution.Id) && account.CreatedAt >= execution.StartedAt
                && account.PersonId.HasValue && people.Contains(account.PersonId.Value)
            select account.Id).Distinct().ToArrayAsync(ct);
        manifest.AddIds<Account>(discoveredAccounts);
        manifest.AddIds<AccountDiscoveryExecution>(executions);
        manifest.AddIds<AccountDiscoveryObservation>(observationIds);
        manifest.AddIds<AccountOwnershipResolution>(decisions);
    }

    private async Task DeleteDiscoveryDependenciesAsync(TestDataManifest manifest, CancellationToken ct)
    {
        var observations = manifest.Get<AccountDiscoveryObservation>();
        var rows = await _db.AccountDiscoveryObservations.IgnoreQueryFilters().Where(x => observations.Contains(x.Id)).ToArrayAsync(ct);
        foreach (var row in rows) row.AccountOwnershipResolutionId = null;
        await _db.SaveChangesAsync(ct);
        await DeleteAsync<AccountOwnershipResolution>(manifest, ct);
        await DeleteAsync<AccountDiscoveryObservation>(manifest, ct);
        await DeleteAsync<AccountDiscoveryExecution>(manifest, ct);
    }
}
