using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

/// <summary>
/// Aplica por Cuenta una captura ya persistida. Cada unidad relee el estado actual
/// bajo la misma reserva que usa la verificación de operaciones de plataforma.
/// </summary>
internal sealed class ConnectorObservationProjectionWriter
{
    private readonly SataxisDbContext _sourceDb;
    private readonly DbContextOptions<SataxisDbContext> _options;

    internal ConnectorObservationProjectionWriter(
        SataxisDbContext sourceDb,
        DbContextOptions<SataxisDbContext>? options)
    {
        _sourceDb = sourceDb;
        _options = options ?? new DbContextOptionsBuilder<SataxisDbContext>()
            .UseSqlServer(sourceDb.Database.GetConnectionString(), sql => sql.EnableRetryOnFailure()).Options;
    }

    internal async Task ApplyAsync(
        long technicalPlatformId,
        string connectorSource,
        Guid connectorRunPublicId,
        IReadOnlySet<string> currentKeys,
        DateTimeOffset observationStartedAt,
        IReadOnlyCollection<long>? retirementScope,
        CancellationToken cancellationToken)
    {
        var observed = currentKeys.Select(ParseKey).ToArray();
        var retirementAccounts = retirementScope is null
            ? new HashSet<long>()
            : await FindRetirementAccountsAsync(technicalPlatformId, connectorSource, retirementScope, cancellationToken);
        var accountIds = observed.Select(x => x.AccountId).Concat(retirementAccounts)
            .Distinct().OrderBy(x => x).ToArray();
        var observation = TechnicalAccessAssignmentSourceContext.Observation(
            TechnicalAccessAssignmentSourceTypes.Connector,
            connectorSource,
            connectorSource,
            "Acceso observado por sincronización del Conector.",
            evidenceReference: $"connector-run:{connectorRunPublicId:D}");

        foreach (var accountId in accountIds)
        {
            for (var attempt = 0; ; attempt++)
            {
                await using var db = new SataxisDbContext(_options);
                await using var accountLock = await AccountAccessProjectionLock.AcquireAsync(db, accountId, cancellationToken);
                try
                {
                    await SataxisEfTransaction.ExecuteAsync(db, async ct =>
                    {
                        var state = new TechnicalAccessAssignmentStateService(db);
                        foreach (var key in observed.Where(x => x.AccountId == accountId))
                        {
                            if (key.Kind == 'R')
                                await state.RecordObservedRoleAsync(accountId, key.AccessId, observation, ct, observationStartedAt);
                            else
                                await state.RecordObservedPermissionAsync(accountId, key.AccessId, observation, ct, observationStartedAt);
                        }
                        if (retirementAccounts.Contains(accountId))
                        {
                            await state.RetireMissingConnectorObservationsAsync(
                                technicalPlatformId, connectorSource, currentKeys, ct,
                                new[] { accountId }, observationStartedAt);
                        }
                        await db.SaveChangesAsync(ct);
                    }, cancellationToken, IsolationLevel.Serializable);
                    break;
                }
                catch (DbUpdateConcurrencyException) when (attempt < 2)
                {
                    // Sólo se reintenta la proyección SQL; la consulta externa no se repite.
                }
                catch (DbUpdateException exception) when (attempt < 2
                    && exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
                {
                    // Otro escritor ganó el alta única. Releer y aplicar las fuentes.
                }
            }
        }
    }

    private async Task<HashSet<long>> FindRetirementAccountsAsync(
        long technicalPlatformId, string connectorSource,
        IReadOnlyCollection<long> retirementScope, CancellationToken cancellationToken)
    {
        var scoped = retirementScope.Count > 0 ? retirementScope.ToHashSet() : null;
        var roleIds = await _sourceDb.AccountTechnicalRoleAssignmentSources.AsNoTracking()
            .Where(x => !x.IsDeleted
                && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation
                && x.SourceType == TechnicalAccessAssignmentSourceTypes.Connector
                && x.SourceReference == connectorSource
                && x.AccountTechnicalRoleAssignment.Account!.TechnicalPlatformId == technicalPlatformId)
            .Select(x => x.AccountTechnicalRoleAssignment.AccountId)
            .Distinct().ToArrayAsync(cancellationToken);
        var permissionIds = await _sourceDb.AccountTechnicalPermissionAssignmentSources.AsNoTracking()
            .Where(x => !x.IsDeleted
                && x.SourceCategory == TechnicalAccessAssignmentSourceCategories.Observation
                && x.SourceType == TechnicalAccessAssignmentSourceTypes.Connector
                && x.SourceReference == connectorSource
                && x.AccountTechnicalPermissionAssignment.Account!.TechnicalPlatformId == technicalPlatformId)
            .Select(x => x.AccountTechnicalPermissionAssignment.AccountId)
            .Distinct().ToArrayAsync(cancellationToken);
        return roleIds.Concat(permissionIds)
            .Where(accountId => scoped is null || scoped.Contains(accountId)).ToHashSet();
    }

    private static ObservedKey ParseKey(string value)
    {
        var parts = value.Split('|');
        if (parts.Length != 3 || parts[0] is not ("R" or "P")
            || !long.TryParse(parts[1], out var accountId) || accountId <= 0
            || !long.TryParse(parts[2], out var accessId) || accessId <= 0)
            throw new InvalidOperationException("La clave interna de una observación técnica es inválida.");
        return new ObservedKey(parts[0][0], accountId, accessId);
    }

    private sealed record ObservedKey(char Kind, long AccountId, long AccessId);
}
