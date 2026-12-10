using System.Data;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;
using SATAxis.Infrastructure.Diagnostics;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    private async Task<ExternalAccountContext> PersistExternalAccountResolutionAsync(
        AccountTechnicalConnection relation, ExternalAccountObservation observation,
        ConnectorAccountIdentification definition, Account account, Connector connector, CancellationToken cancellationToken)
    {
        using var performance = IdentityPersistencePerformanceScope.Begin(_db, connector.PublicId);
        if (!AccountIdentityContinuity.RequiresRevalidation(relation, definition.ExternalAccountScope))
            return await PersistExternalAccountResolutionCoreAsync(relation, observation, definition, account, connector, cancellationToken);
        if (observation.MatchCount != 1 || !AccountIdentityContinuity.CanRevalidate(relation,
            observation.ExternalAccountId, observation.ExternalAccountIdType, observation.EvidenceJson))
            return ExternalAccountContext.Pending(AccountIdentityContinuity.UnverifiedMessage);

        var expectedVersion = relation.RowVersion.ToArray();
        using var transactionMeasurement = IdentityPersistencePerformanceScope.Measure(_db, "revalidacion");
        var result = await SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            // La lectura externa ya terminó. Un reintento sólo repite persistencia interna.
            using (var registration = IdentityPersistencePerformanceScope.Measure(_db, "revalidacion.registro"))
            {
                await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
                registration?.Complete();
            }
            using var validation = IdentityPersistencePerformanceScope.Measure(_db, "revalidacion.lecturas");
            var current = await _db.AccountTechnicalConnections.IgnoreQueryFilters().SingleAsync(x => x.Id == relation.Id, token);
            await _db.Entry(current).ReloadAsync(token);
            var currentConnector = await _db.Connectors.AsNoTracking().Include(x => x.TechnicalConnection)
                .SingleOrDefaultAsync(x => x.Id == connector.Id && !x.TechnicalConnection.IsDeleted, token);
            validation?.Complete();
            validation?.Dispose();
            if (current.IsDeleted || !current.RowVersion.SequenceEqual(expectedVersion) || currentConnector is null
                || ConnectorAccountIdentification.From(currentConnector, definition.BusinessApplicationId).ExternalAccountScope != definition.ExternalAccountScope)
                return ExternalAccountContext.Pending("La identidad o la configuración cambió durante su revalidación. Vuelva a consultar antes de operar.");
            return await PersistExternalAccountResolutionCoreAsync(current, observation, definition, account, currentConnector, token);
        }, cancellationToken, IsolationLevel.Serializable);
        transactionMeasurement?.Complete();
        return result;
    }
}
