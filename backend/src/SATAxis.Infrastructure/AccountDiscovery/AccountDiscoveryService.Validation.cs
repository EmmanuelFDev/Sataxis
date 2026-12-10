using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService
{
    // El llamador mantiene el bloqueo de registro hasta consumir o persistir el resultado.
    public async Task<AccountDiscoveryValidation> RevalidateAsync(long campaignRunId, bool persistChanges,
        CancellationToken cancellationToken = default)
    {
        var executions = await db.AccountDiscoveryExecutions.Where(x => x.CertificationCampaignRunId == campaignRunId)
            .ToArrayAsync(cancellationToken);
        var coverage = new List<AccountDiscoveryCoverage>();
        var invalidByConnector = new Dictionary<long, IReadOnlySet<long>>();
        var emptySources = new Dictionary<long, IReadOnlySet<Guid>>();
        var currentInputs = new Dictionary<string, IReadOnlyList<AccountDiscoveryPersonInput>>();
        foreach (var execution in executions)
        {
            var invalid = new HashSet<long>();
            invalidByConnector[execution.ConnectorId] = invalid;
            var policy = Deserialize<AccountPolicyView>(execution.PolicySnapshotJson);
            var frozenCoverage = Deserialize<AccountDiscoveryCoverage[]>(execution.PersonCoverageJson);
            var changed = frozenCoverage.Any(x => x.Status == "DependencyChanged");
            var authoritativeTable = false;
            if (policy.Policy is not null && !changed)
            {
                try
                {
                    var currentPolicy = await policies.ReadAsync(policy.ConnectorId, cancellationToken);
                    var source = await sources.LoadAsync(execution.ConnectorId, cancellationToken);
                    authoritativeTable = source.Connector.TechnicalConnection.Type is
                            (TechnicalConnectionTypes.SqlServer or TechnicalConnectionTypes.GenericOdbc)
                        && source.Identification.AccountSource is ("Custom" or "SqlTable");
                    var key = JsonSerializer.Serialize(policy.Policy);
                    if (!currentInputs.TryGetValue(key, out var values))
                        currentInputs[key] = values = await inputs.ReadAsync(policy.Policy, cancellationToken);
                    changed = currentPolicy.Revision != policy.Revision || source.Revision != execution.SourceRevision
                        || AccountDiscoveryInputReader.ChangedInputs(
                            Deserialize<AccountDiscoveryPersonInput[]>(execution.PersonInputsJson), values).Count > 0;
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                catch (Exception) { changed = true; }
            }
            if (changed)
            {
                const string message = "Cambió una dependencia de identificación o apareció una propuesta pendiente. No se reutilizó una Cuenta principal anterior. Inicie una nueva ejecución.";
                frozenCoverage = frozenCoverage.Select(x => x with { Status = "DependencyChanged", Message = message }).ToArray();
                invalid.UnionWith(await db.AccountDiscoveryObservations.AsNoTracking()
                    .Where(x => x.AccountDiscoveryExecutionId == execution.Id && x.AccountId.HasValue)
                    .Select(x => x.AccountId!.Value).ToArrayAsync(cancellationToken));
                if (persistChanges)
                {
                    execution.Status = "Incomplete"; execution.Error = message;
                    execution.PersonCoverageJson = JsonSerializer.Serialize(frozenCoverage);
                }
            }
            if (!changed)
            {
                // Las identidades sin Cuenta local también deben conservar la misma
                // identidad externa hasta cerrar la certificación. De otro modo un
                // renombre produciría un exceso atribuido al nombre anterior.
                var uncatalogued = await db.AccountDiscoveryObservations.AsNoTracking()
                    .Where(x => x.AccountDiscoveryExecutionId == execution.Id && x.Status == "Uncatalogued"
                        && !x.AccountId.HasValue).ToArrayAsync(cancellationToken);
                if (uncatalogued.Length > 0)
                {
                    var source = await sources.LoadAsync(execution.ConnectorId, cancellationToken);
                    var invalidExternal = new List<AccountDiscoveryObservation>();
                    foreach (var observation in uncatalogued)
                    {
                        bool verified;
                        try
                        {
                            verified = await sources.VerifyAsync(source,
                                new EnumeratedAccountIdentity(observation.ExternalAccountId, observation.AccountName),
                                cancellationToken);
                        }
                        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
                        catch (Exception) { verified = false; }
                        if (!verified) invalidExternal.Add(observation);
                    }
                    if (invalidExternal.Count > 0)
                    {
                        var affectedPeople = invalidExternal.SelectMany(x => Deserialize<Guid[]>(x.CandidatePersonIdsJson)).ToHashSet();
                        const string externalMessage = "La identidad externa inferida cambió antes de cerrar la certificación. Inicie una nueva ejecución.";
                        frozenCoverage = frozenCoverage.Select(x => affectedPeople.Contains(x.PersonId)
                            ? x with { Status = "ExternalIdentityChanged", Message = externalMessage } : x).ToArray();
                        if (persistChanges)
                        {
                            execution.Status = "Incomplete"; execution.Error = externalMessage;
                            execution.PersonCoverageJson = JsonSerializer.Serialize(frozenCoverage);
                        }
                    }
                }
                // La captura puede haber observado un renombre, una recreación o un cambio de titular.
                // El permiso capturado no acredita la atribución por el nombre congelado anterior.
                var observations = await db.AccountDiscoveryObservations.AsNoTracking()
                    .Where(x => x.AccountDiscoveryExecutionId == execution.Id && x.AccountId.HasValue)
                    .ToArrayAsync(cancellationToken);
                var accountIds = observations.Select(x => x.AccountId!.Value).ToArray();
                var identities = await db.AccountTechnicalConnections.AsNoTracking()
                    .Where(x => x.ConnectorId == execution.ConnectorId && accountIds.Contains(x.AccountId))
                    .Select(x => new { x.AccountId, x.Account!.PersonId, x.Account.IdentityRevision, x.ExternalAccountId, x.ExternalAccountIdType,
                        x.ExternalScope, x.ObservedAccountName, x.ResolutionStatus }).ToArrayAsync(cancellationToken);
                var invalidObservations = observations.Where(observation => !identities.Any(identity =>
                    identity.AccountId == observation.AccountId && identity.PersonId == observation.PersonId
                    && identity.IdentityRevision == observation.AccountIdentityRevision
                    && identity.ExternalAccountId == observation.ExternalAccountId
                    && identity.ExternalAccountIdType == execution.ExternalAccountIdType
                    && identity.ExternalScope == execution.ExternalScope
                    && identity.ObservedAccountName == observation.AccountName
                    && identity.ResolutionStatus == (execution.ExternalAccountIdType == "SapClientUserName"
                        ? AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified
                        : AccountTechnicalConnectionResolutionStatuses.Verified))).ToArray();
                var alreadyInvalidPeople = frozenCoverage.Where(x => x.Status == "ExternalIdentityChanged").Select(x => x.PersonId).ToHashSet();
                invalidObservations = invalidObservations.Concat(observations.Where(x =>
                    Deserialize<Guid[]>(x.CandidatePersonIdsJson).Any(alreadyInvalidPeople.Contains))).DistinctBy(x => x.Id).ToArray();
                invalid.UnionWith(invalidObservations.Select(x => x.AccountId!.Value));
                if (invalidObservations.Length > 0)
                {
                    var affectedPeople = invalidObservations.SelectMany(x => Deserialize<Guid[]>(x.CandidatePersonIdsJson)).ToHashSet();
                    const string message = "La identidad o el nombre observado durante la captura ya no coincide con la atribución congelada. Inicie una nueva ejecución.";
                    frozenCoverage = frozenCoverage.Select(x => affectedPeople.Contains(x.PersonId)
                        ? x with { Status = "ExternalIdentityChanged", Message = message } : x).ToArray();
                    if (persistChanges)
                    {
                        execution.Status = "Incomplete"; execution.Error = message;
                        execution.PersonCoverageJson = JsonSerializer.Serialize(frozenCoverage);
                    }
                }
            }
            if (!changed && authoritativeTable && invalid.Count == 0 && execution.EnumerationComplete
                && execution.EnumeratedCount == 0 && execution.FinishedAt.HasValue
                && string.IsNullOrEmpty(execution.Error))
                emptySources[execution.ConnectorId] = Deserialize<Guid[]>(execution.ApplicationIdsJson).ToHashSet();
            coverage.AddRange(frozenCoverage);
        }
        if (persistChanges) await db.SaveChangesAsync(cancellationToken);
        return new(coverage, invalidByConnector) { EmptyAuthoritativeAccountSources = emptySources };
    }
}
