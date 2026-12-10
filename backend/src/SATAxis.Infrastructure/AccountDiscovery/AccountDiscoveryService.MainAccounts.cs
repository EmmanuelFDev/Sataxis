using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    private async Task PrepareMainAccountsAsync(long runId, IReadOnlyCollection<long> personIds,
        IReadOnlyDictionary<long, IReadOnlyList<long>> destinations, CancellationToken ct)
    {
        if (personIds.Count == 0 || destinations.Count == 0) return;
        if (await db.AccountDiscoveryExecutions.AsNoTracking().AnyAsync(x => x.CertificationCampaignRunId == runId, ct)) return;
        if (!await db.CertificationCampaignRuns.AsNoTracking().AnyAsync(x => x.Id == runId, ct)
            || await db.Persons.AsNoTracking().CountAsync(x => personIds.Contains(x.Id), ct) != personIds.Count)
            throw new AccountNamePolicyException("La ejecución o la población solicitada ya no está disponible para preparar el descubrimiento.");
        var ids = destinations.Keys.ToArray();
        var connectors = await db.Connectors.AsNoTracking().Where(x => ids.Contains(x.Id)).ToArrayAsync(ct);
        if (connectors.Length != ids.Length) throw new AccountNamePolicyException("Un Conector solicitado ya no está disponible.");
        var bindings = await db.BusinessApplicationConnectors.AsNoTracking().Where(x => ids.Contains(x.ConnectorId))
            .Select(x => new { x.ConnectorId, x.BusinessApplicationId }).ToArrayAsync(ct);
        if (destinations.Any(destination => destination.Value.Distinct().Any(applicationId =>
            !bindings.Any(x => x.ConnectorId == destination.Key && x.BusinessApplicationId == applicationId))))
            throw new AccountNamePolicyException("El destino de descubrimiento no tiene una vinculación vigente Aplicación–Conector.");
        foreach (var connector in connectors)
        {
            AccountPolicyView policy;
            try { policy = await policies.ReadAsync(connector.PublicId, ct); }
            catch (Exception error) when (error is AccountNamePolicyException or JsonException) { continue; }
            if (!policy.RequiredVariables.Contains("MainAccountName")) continue;
            await new MainAccountIdentityRevalidationService(db, sources, audit, logger).RevalidateAsync(ct);
            return;
        }
    }
}
