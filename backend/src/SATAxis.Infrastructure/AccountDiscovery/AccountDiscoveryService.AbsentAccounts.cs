using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    private async Task<Dictionary<string, AccountDiscoveryObservation>> ReadHistoricalAccountsAsync(Plan plan, CancellationToken ct)
    {
        var selected = plan.SelectedPeople.ToArray();
        var previous = await (from observation in db.AccountDiscoveryObservations.AsNoTracking()
            join execution in db.AccountDiscoveryExecutions.AsNoTracking() on observation.AccountDiscoveryExecutionId equals execution.Id
            join person in db.Persons.AsNoTracking() on observation.PersonId equals person.Id
            where observation.Status == "Uncatalogued" && observation.AccountId == null
                && selected.Contains(person.PublicId) && execution.Id != plan.Execution.Id
                && execution.ConnectorId == plan.Execution.ConnectorId && execution.ExternalScope == plan.Execution.ExternalScope
                && execution.ExternalAccountIdType == plan.Execution.ExternalAccountIdType
            select observation).ToArrayAsync(ct);
        return previous.Where(x => !string.IsNullOrWhiteSpace(x.ExternalAccountId))
            .GroupBy(x => x.ExternalAccountId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.MaxBy(x => x.Id)!, StringComparer.Ordinal);
    }

    private void RecordAbsentAccounts(Plan plan, AccountDiscoveryComparison result,
        IReadOnlyDictionary<string, AccountDiscoveryObservation> previous)
    {
        foreach (var externalId in result.AbsentTrackedAccountIds)
            db.AccountDiscoveryObservations.Add(new AccountDiscoveryObservation
            {
                AccountDiscoveryExecutionId = plan.Execution.Id, ExternalAccountId = externalId,
                AccountName = previous[externalId].AccountName,
                Status = AccountDiscoveryEvidenceStatuses.HistoricalAccountAbsent,
                Message = "La enumeración completa no encontró el identificador externo de la Cuenta detectada anteriormente."
                // Sin candidatos ni titularidad: es una prueba de ausencia, no una Cuenta observada.
            });
    }
}
