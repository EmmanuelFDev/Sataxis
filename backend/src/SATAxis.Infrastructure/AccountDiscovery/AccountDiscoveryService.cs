using System.Data;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SATAxis.Application.Abstractions;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.AccountDiscovery;

public sealed partial class AccountDiscoveryService(SataxisDbContext db, IAccountPolicyService policies,
    AccountDiscoveryInputReader inputs, AccountDiscoverySourceReader sources,
    AccountDiscoveryComparisonService comparison, IAuditWriter audit, ICurrentSysUserService? currentUser = null,
    ILogger<AccountDiscoveryService>? logger = null, IAccessChangeTaskApplicationService? modelTasks = null)
    : IAccountDiscoveryReviewService, IAccountDiscoveryOwnershipApplicationService
{
    public async Task<AccountDiscoveryPreparation> PrepareAsync(long campaignRunId, IReadOnlyCollection<long> personIds,
        IReadOnlyDictionary<long, IReadOnlyList<long>> destinations, CancellationToken cancellationToken = default,
        long? retryOfRunId = null,
        Func<int, int, CancellationToken, Task>? progressCallback = null)
    {
        // Las principales son dependencias globales: renovar su continuidad antes
        // de congelar patrones. Nunca sustituir la fotografía de un reintento.
        if (!retryOfRunId.HasValue)
        {
            using var principalTiming = CertificationPerformanceSession.Measure("descubrimiento.principales");
            await PrepareMainAccountsAsync(campaignRunId, personIds, destinations, cancellationToken);
            principalTiming?.Complete();
        }
        var initialResolutions = retryOfRunId.HasValue
            ? await PrepareRetryInitialPrincipalsAsync(retryOfRunId.Value, destinations, cancellationToken)
            : new Dictionary<Guid, InitialMainAccountResolution>();
        using var preparationTiming = CertificationPerformanceSession.Measure("descubrimiento.preparacion");
        var plans = await SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(db, ct);
            var selectedPeople = await db.Persons.AsNoTracking().Where(x => personIds.Contains(x.Id))
                .Select(x => new { x.PublicId, Name = x.FirstName + " " + x.LastName }).ToArrayAsync(ct);
            var people = selectedPeople.Select(x => x.PublicId).ToArray();
            if (people.Length != personIds.Count) throw new AccountNamePolicyException("La población congelada contiene Identidades que ya no están disponibles.");
            var result = new List<Plan>();
            var sharedInputs = new Dictionary<string, IReadOnlyList<AccountDiscoveryPersonInput>>();
            foreach (var destination in destinations.OrderBy(x => x.Key))
            {
                var connector = await db.Connectors.AsNoTracking().SingleAsync(x => x.Id == destination.Key, ct);
                var applications = await db.BusinessApplications.AsNoTracking().Where(x => destination.Value.Contains(x.Id)).Select(x => x.PublicId).ToArrayAsync(ct);
                var boundApplications = await db.BusinessApplicationConnectors.AsNoTracking()
                    .Where(x => x.ConnectorId == connector.Id && destination.Value.Contains(x.BusinessApplicationId))
                    .Select(x => x.BusinessApplicationId).Distinct().ToArrayAsync(ct);
                if (boundApplications.Length != destination.Value.Distinct().Count())
                    throw new AccountNamePolicyException("El destino de descubrimiento no tiene una vinculación vigente Aplicación–Conector.");
                var execution = await db.AccountDiscoveryExecutions.SingleOrDefaultAsync(x => x.CertificationCampaignRunId == campaignRunId && x.ConnectorId == connector.Id, ct);
                if (execution is not null)
                {
                    if (!execution.FinishedAt.HasValue)
                        throw new AccountNamePolicyException("La lectura de este Conector ya comenzó y quedó interrumpida. No se repite dentro de la misma ejecución; inicie una nueva ejecución.");
                    // Un reintento de la misma preparación conserva su fotografía, nunca reconstruye otra política.
                    var frozenPolicy = Deserialize<AccountPolicyView>(execution.PolicySnapshotJson);
                    var frozenInputs = Deserialize<AccountDiscoveryPersonInput[]>(execution.PersonInputsJson);
                    result.Add(new(execution, frozenPolicy, frozenInputs, people.ToHashSet(), applications, null));
                    continue;
                }
                AccountPolicyView policy;
                try { policy = await policies.ReadAsync(connector.PublicId, ct); }
                catch (Exception error) when (error is AccountNamePolicyException or JsonException)
                {
                    policy = new(connector.PublicId, "Invalid", "Invalid", null, "", [],
                        "La política guardada no es válida. Revise su configuración; sólo se conservan las Cuentas locales conocidas.");
                }
                IReadOnlyList<AccountDiscoveryPersonInput> personInputs = [];
                AccountDiscoverySource? source = null;
                string? failure = null;
                var prior = retryOfRunId.HasValue ? await db.AccountDiscoveryExecutions.AsNoTracking()
                    .SingleOrDefaultAsync(x => x.CertificationCampaignRunId == retryOfRunId && x.ConnectorId == connector.Id, ct) : null;
                if (retryOfRunId.HasValue && prior is null)
                    throw new AccountNamePolicyException("El reintento no tiene una política de descubrimiento congelada para este Conector. Inicie una nueva ejecución.");
                if (prior is not null)
                {
                    if (!prior.FinishedAt.HasValue || !applications.ToHashSet().SetEquals(Deserialize<Guid[]>(prior.ApplicationIdsJson)))
                        throw new AccountNamePolicyException("El descubrimiento previo quedó interrumpido o cambiaron sus Aplicaciones. Inicie una nueva ejecución.");
                    policy = Deserialize<AccountPolicyView>(prior.PolicySnapshotJson);
                    if (policy.Revision != (await policies.ReadAsync(connector.PublicId, ct)).Revision)
                        throw new AccountNamePolicyException("La política cambió desde la ejecución original. Inicie una nueva ejecución.");
                }
                // Una lectura incompleta no es una fotografía reutilizable: el reintento debe
                // volver a enumerar ese Conector para poder reparar su cobertura.
                var refreshIncompleteDiscovery = prior is { EnumerationComplete: false } && policy.Policy is not null;
                if (policy.Policy is not null)
                {
                    var key = JsonSerializer.Serialize(policy.Policy);
                    if (!sharedInputs.TryGetValue(key, out var cachedInputs))
                        sharedInputs[key] = cachedInputs = await inputs.ReadAsync(policy.Policy, ct);
                    personInputs = cachedInputs;
                    try { source = await sources.LoadAsync(connector.Id, ct); }
                    catch (Exception error) when (error is not OperationCanceledException)
                    { failure = error is AccountNamePolicyException ? error.Message
                        : "No se pudo preparar el origen de identidades del Conector; sólo se conservan las cuentas locales conocidas."; }
                    if (prior is not null)
                    {
                        var frozenInputs = Deserialize<AccountDiscoveryPersonInput[]>(prior.PersonInputsJson);
                        var sourceChanged = refreshIncompleteDiscovery
                            ? source is not null && !string.IsNullOrWhiteSpace(prior.SourceRevision)
                                && source.Revision != prior.SourceRevision
                            : source?.Revision != prior.SourceRevision;
                        var baselineInputs = refreshIncompleteDiscovery && initialResolutions.Count > 0
                            ? await inputs.ReadRetryBaselineAsync(policy.Policy, initialResolutions, ct) : personInputs;
                        if (policy.Revision != (await policies.ReadAsync(connector.PublicId, ct)).Revision
                            || sourceChanged || PopulationRevision(baselineInputs) != PopulationRevision(frozenInputs))
                            throw new AccountNamePolicyException("Cambió una dependencia de descubrimiento desde la ejecución original. El reintento no puede reemplazarla; inicie una nueva ejecución.");
                        // El original permanece intacto. Sólo el nuevo intento congela
                        // la identificación inicial que acaba de verificarse con prueba.
                        personInputs = refreshIncompleteDiscovery && initialResolutions.Count > 0 ? personInputs : frozenInputs;
                    }
                }
                execution = new AccountDiscoveryExecution
                {
                    CertificationCampaignRunId = campaignRunId, ConnectorId = connector.Id,
                    PolicySnapshotJson = JsonSerializer.Serialize(policy), PersonInputsJson = JsonSerializer.Serialize(personInputs),
                    ApplicationIdsJson = JsonSerializer.Serialize(applications), SourceRevision = source?.Revision ?? "",
                    ExternalScope = source?.Identification.ExternalAccountScope ?? "", ExternalAccountIdType = source?.Identification.ExternalAccountIdType ?? "",
                    Status = policy.Policy is null ? "KnownAccountsOnly" : failure is null ? "Preparing" : "Unavailable", Error = failure ?? "",
                    PersonCoverageJson = JsonSerializer.Serialize(people.Select(id => new AccountDiscoveryCoverage(id, connector.PublicId, applications,
                        policy.Policy is null ? "KnownAccountsOnly" : "Preparing", policy.CoverageMessage, policy.Source, 0, 0,
                        selectedPeople.Single(x => x.PublicId == id).Name)))
                };
                db.AccountDiscoveryExecutions.Add(execution);
                if (prior is not null && !refreshIncompleteDiscovery)
                {
                    // La lectura completa conserva su fotografía; sólo las lecturas incompletas
                    // vuelven a enumerarse en esta nueva ejecución.
                    execution.InheritedExecutionId = prior.PublicId;
                    execution.SourceRevision = prior.SourceRevision; execution.ExternalScope = prior.ExternalScope;
                    execution.ExternalAccountIdType = prior.ExternalAccountIdType;
                    execution.PersonInputsJson = prior.PersonInputsJson; execution.PersonCoverageJson = prior.PersonCoverageJson;
                    execution.Status = prior.Status; execution.Error = prior.Error;
                    execution.EnumeratedCount = prior.EnumeratedCount; execution.ComparedCount = prior.ComparedCount;
                    execution.BatchCount = prior.BatchCount; execution.ElapsedMilliseconds = prior.ElapsedMilliseconds;
                    execution.EnumerationComplete = prior.EnumerationComplete;
                    execution.StartedAt = prior.StartedAt; execution.FinishedAt = prior.FinishedAt;
                    await db.SaveChangesAsync(ct);
                    var previousObservations = await db.AccountDiscoveryObservations.AsNoTracking()
                        .Where(x => x.AccountDiscoveryExecutionId == prior.Id).ToArrayAsync(ct);
                    db.AccountDiscoveryObservations.AddRange(previousObservations.Select(previous => new AccountDiscoveryObservation
                    {
                        AccountDiscoveryExecutionId = execution.Id, ExternalAccountId = previous.ExternalAccountId,
                        AccountName = previous.AccountName, CandidatePersonIdsJson = previous.CandidatePersonIdsJson,
                        DependencyRevision = previous.DependencyRevision, Status = previous.Status, Message = previous.Message,
                        PersonId = previous.PersonId, AccountId = previous.AccountId, AccountIdentityRevision = previous.AccountIdentityRevision,
                        AccountOwnershipResolutionId = previous.AccountOwnershipResolutionId
                    }));
                }
                result.Add(new(execution, policy, personInputs, people.ToHashSet(), applications, source,
                    refreshIncompleteDiscovery ? null : prior?.StartedAt));
            }
            await db.SaveChangesAsync(ct);
            return result;
        }, cancellationToken, IsolationLevel.Serializable);
        preparationTiming?.Complete(plans.Count);
        preparationTiming?.Dispose();

        var processedSources = 0;
        async Task SourceCompletedAsync()
        {
            cancellationToken.ThrowIfCancellationRequested();
            processedSources++;
            if (progressCallback is not null)
                await progressCallback(processedSources, plans.Count, cancellationToken);
        }
        if (progressCallback is not null) await progressCallback(0, plans.Count, cancellationToken);
        foreach (var plan in plans)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var sourceTiming = CertificationPerformanceSession.Measure("descubrimiento.fuente", plan.Policy.ConnectorId);
            if (plan.Execution.FinishedAt.HasValue)
            {
                await SourceCompletedAsync();
                sourceTiming?.Complete();
                continue;
            }
            var totalWatch = Stopwatch.StartNew();
            if (plan.Policy.Policy is null || plan.Execution.Status == "Unavailable")
            {
                await FinishAsync(plan, null, cancellationToken);
                LogTiming(plan, totalWatch.ElapsedMilliseconds);
                await SourceCompletedAsync();
                sourceTiming?.Complete();
                continue;
            }
            AccountDiscoveryComparison result;
            Dictionary<string, AccountDiscoveryObservation> historicalAccounts;
            try
            {
                using var readTiming = CertificationPerformanceSession.Measure("descubrimiento.lecturaycomparacion", plan.Policy.ConnectorId);
                var source = plan.Source ?? await sources.LoadAsync(plan.Execution.ConnectorId, cancellationToken);
                if (source.Revision != plan.Execution.SourceRevision || (await policies.ReadAsync(plan.Policy.ConnectorId, cancellationToken)).Revision != plan.Policy.Revision)
                    throw new AccountNamePolicyException("La política o el origen cambió desde la preparación. Inicie una nueva ejecución.");
                plan.Source = source;
                plan.Execution.Status = "Reading";
                await db.SaveChangesAsync(cancellationToken);
                historicalAccounts = await ReadHistoricalAccountsAsync(plan, cancellationToken);
                result = await comparison.CompareAsync(sources.EnumerateAsync(source, cancellationToken), plan.Inputs, plan.SelectedPeople,
                    cancellationToken, token => ValidateComparisonInputsAsync(plan, token),
                    (identity, token) => FindResolvableOwnerAsync(plan.Execution.ConnectorId, plan.Execution.ExternalScope,
                        plan.Execution.ExternalAccountIdType, identity, plan.Policy.Policy!.CaseSensitive, token),
                    historicalAccounts.Keys.ToHashSet(StringComparer.Ordinal));
                readTiming?.Complete(result.EnumeratedCount);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (Exception error)
            {
                plan.Execution.Error = error is AccountNamePolicyException ? error.Message : "No se pudo completar la lectura del origen de identidades.";
                plan.Execution.Status = "Unavailable";
                await FinishAsync(plan, null, cancellationToken);
                LogTiming(plan, totalWatch.ElapsedMilliseconds);
                await SourceCompletedAsync();
                continue;
            }
            plan.Execution.EnumeratedCount = result.EnumeratedCount; plan.Execution.ComparedCount = result.ComparedCount;
            plan.Execution.BatchCount = result.BatchCount; plan.Execution.ElapsedMilliseconds = result.ElapsedMilliseconds;
            plan.Execution.EnumerationComplete = result.EnumerationComplete; plan.Execution.Error = result.Error ?? "";
            RecordAbsentAccounts(plan, result, historicalAccounts);
            using var verificationSession = sources.CreateVerificationSession(plan.Source!, cancellationToken);
            foreach (var match in result.Matches)
            {
                var observation = new AccountDiscoveryObservation
                {
                    AccountDiscoveryExecutionId = plan.Execution.Id, ExternalAccountId = match.Identity.ExternalId,
                    AccountName = match.Identity.Name, CandidatePersonIdsJson = JsonSerializer.Serialize(match.CandidatePersonIds),
                    DependencyRevision = DependencyRevision(plan, match), Status = match.Status, Message = match.Message
                };
                var observationWatch = Stopwatch.StartNew();
                using var saveTiming = CertificationPerformanceSession.Measure("descubrimiento.guardarobservacion", plan.Policy.ConnectorId);
                db.AccountDiscoveryObservations.Add(observation); await db.SaveChangesAsync(cancellationToken);
                saveTiming?.Complete();
                saveTiming?.Dispose();
                plan.ObservationSaveMilliseconds += observationWatch.ElapsedMilliseconds;
                if (match.Status is "Unique" or "Ambiguous")
                {
                    using var applicationTiming = CertificationPerformanceSession.Measure("descubrimiento.aplicacion", plan.Policy.ConnectorId);
                    await ApplyObservationAsync(plan, observation, match, cancellationToken, verificationSession);
                    applicationTiming?.Complete();
                }
            }
            using (var finishTiming = CertificationPerformanceSession.Measure("descubrimiento.cierre", plan.Policy.ConnectorId))
            {
                await FinishAsync(plan, result, cancellationToken);
                finishTiming?.Complete();
            }
            LogTiming(plan, totalWatch.ElapsedMilliseconds);
            await SourceCompletedAsync();
            sourceTiming?.Complete(result.Matches.Count);
        }
        var executionIds = plans.Select(x => x.Execution.Id).ToArray();
        var accountIds = await db.AccountDiscoveryObservations.AsNoTracking().Where(x => executionIds.Contains(x.AccountDiscoveryExecutionId) && x.AccountId.HasValue)
            .Select(x => x.AccountId!.Value).Distinct().ToArrayAsync(cancellationToken);
        return new(accountIds, plans.SelectMany(x => Deserialize<AccountDiscoveryCoverage[]>(x.Execution.PersonCoverageJson)).ToArray(), plans.Select(x => x.Execution.PublicId).ToArray());
    }

    private void LogTiming(Plan plan, long totalMilliseconds) => logger?.LogInformation(
        "Descubrimiento del Conector {ConnectorId}: estado {Status}; total {TotalMilliseconds} ms; enumeración y comparación {ComparisonMilliseconds} ms; guardado de observaciones {ObservationSaveMilliseconds} ms; comprobación externa {ExternalVerificationMilliseconds} ms en {ExternalVerificationCount} identidades (máximo {ExternalVerificationMaxMilliseconds} ms, {SlowExternalVerificationCount} de al menos 5 s); aplicación {ApplicationMilliseconds} ms (máximo {ApplicationMaxMilliseconds} ms, {SlowApplicationCount} de al menos 5 s).",
        plan.Execution.ConnectorId, plan.Execution.Status, totalMilliseconds, plan.Execution.ElapsedMilliseconds,
        plan.ObservationSaveMilliseconds, plan.ExternalVerificationMilliseconds, plan.ExternalVerificationCount,
        plan.ExternalVerificationMaxMilliseconds, plan.SlowExternalVerificationCount,
        plan.ApplicationMilliseconds, plan.ApplicationMaxMilliseconds, plan.SlowApplicationCount);

    private async Task FinishAsync(Plan plan, AccountDiscoveryComparison? result, CancellationToken ct)
    {
        if (db.Entry(plan.Execution).State == EntityState.Detached)
        {
            // Un reintento de una transacción hija puede limpiar el seguimiento del contexto.
            // Recuperar la fila antes de cerrar la lectura conserva su resultado real.
            var completed = plan.Execution;
            plan.Execution = await db.AccountDiscoveryExecutions.SingleAsync(x => x.Id == completed.Id, ct);
            plan.Execution.Status = completed.Status;
            plan.Execution.Error = completed.Error;
            plan.Execution.EnumeratedCount = completed.EnumeratedCount;
            plan.Execution.ComparedCount = completed.ComparedCount;
            plan.Execution.BatchCount = completed.BatchCount;
            plan.Execution.ElapsedMilliseconds = completed.ElapsedMilliseconds;
            plan.Execution.EnumerationComplete = completed.EnumerationComplete;
        }
        var observations = await db.AccountDiscoveryObservations.AsNoTracking().Where(x => x.AccountDiscoveryExecutionId == plan.Execution.Id).ToArrayAsync(ct);
        var ownerIds = observations.Where(x => x.PersonId.HasValue).Select(x => x.PersonId!.Value).Distinct().ToArray();
        var owners = await db.Persons.IgnoreQueryFilters().AsNoTracking().Where(x => ownerIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
        var knownAccounts = await db.AccountTechnicalConnections.AsNoTracking()
            .Where(link => link.ConnectorId == plan.Execution.ConnectorId && !link.IsDeleted
                && link.Account != null && !link.Account.IsDeleted && link.Account.Status == "Active"
                && link.Account.PersonId.HasValue)
            .Select(link => new { link.AccountId, PersonPublicId = link.Account!.Person!.PublicId })
            .ToArrayAsync(ct);
        var knownAccountIdsByPerson = knownAccounts.GroupBy(account => account.PersonPublicId)
            .ToDictionary(group => group.Key, group => group.Select(account => account.AccountId).ToHashSet());
        var candidates = observations.Select(x => (Observation: x, People: Deserialize<Guid[]>(x.CandidatePersonIdsJson))).ToArray();
        var names = Deserialize<AccountDiscoveryCoverage[]>(plan.Execution.PersonCoverageJson).ToDictionary(x => x.PersonId, x => x.PersonName);
        var coverage = plan.SelectedPeople.Select(person =>
        {
            var own = candidates.Where(x => x.People.Contains(person)).Select(x => x.Observation).ToArray();
            var input = plan.Inputs.SingleOrDefault(x => x.PersonId == person);
            var unresolved = own.FirstOrDefault(x => !x.AccountId.HasValue
                && x.Status is not ("ResolvedOutsideScope" or "Uncatalogued"));
            var includedAccountIds = knownAccountIdsByPerson.GetValueOrDefault(person)?.ToHashSet() ?? [];
            foreach (var observation in own.Where(x => x.AccountId.HasValue && x.PersonId is long ownerId
                && owners.TryGetValue(ownerId, out var owner) && owner == person))
                includedAccountIds.Add(observation.AccountId!.Value);
            var includedAccounts = includedAccountIds.Count;
            var missingExternalAccount = result?.EnumerationComplete == true && includedAccounts == 0 && unresolved is null
                && !own.Any(x => x.Status == "Uncatalogued" && x.PersonId is long ownerId
                    && owners.TryGetValue(ownerId, out var owner) && owner == person);
            var status = plan.Policy.Source == "Invalid" ? "InvalidPolicy" : plan.Policy.Policy is null ? "KnownAccountsOnly"
                : input?.ErrorCode ?? (result?.PersonErrors.ContainsKey(person) == true ? "EvaluationIncomplete"
                : unresolved?.Status ?? (result?.EnumerationComplete == true
                    ? missingExternalAccount ? "MissingExternalAccount" : "Complete" : "Incomplete"));
            var message = plan.Policy.Policy is null ? plan.Policy.CoverageMessage : input?.Error
                ?? result?.PersonErrors.GetValueOrDefault(person) ?? unresolved?.Message
                ?? (missingExternalAccount
                    ? "No se identificó una Cuenta externa atribuida a esta Identidad en el Conector al completar la enumeración según la política de nombres."
                    : result?.EnumerationComplete == true
                        ? "Se completó la enumeración y la comparación de nombres; se incluyeron también las Cuentas registradas de la Identidad en este Conector."
                        : plan.Execution.Error);
            return new AccountDiscoveryCoverage(person, plan.Policy.ConnectorId!.Value, plan.ApplicationIds, status, message, plan.Policy.Source, own.Length, includedAccounts, names.GetValueOrDefault(person) ?? "")
            { Diagnostic = result?.Diagnostic };
        }).ToArray();
        plan.Execution.PersonCoverageJson = JsonSerializer.Serialize(coverage);
        plan.Execution.Status = coverage.All(x => x.Status == "Complete") ? "Complete"
            : plan.Policy.Policy is null && plan.Policy.Source != "Invalid" ? "KnownAccountsOnly" : "Incomplete";
        plan.Execution.FinishedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
    }

    private async Task<IReadOnlyDictionary<Guid, string>> ValidateComparisonInputsAsync(Plan plan, CancellationToken ct)
    {
        if ((await policies.ReadAsync(plan.Policy.ConnectorId, ct)).Revision != plan.Policy.Revision
            || (await sources.LoadAsync(plan.Execution.ConnectorId, ct)).Revision != plan.Execution.SourceRevision)
            throw new AccountNamePolicyException("Cambió la política o el origen de identificación. Se detuvo la evaluación; inicie una ejecución nueva.");
        return AccountDiscoveryInputReader.ChangedInputs(plan.Inputs, await inputs.ReadAsync(plan.Policy.Policy!, ct));
    }

    private static string DependencyRevision(Plan plan, AccountDiscoveryMatch match) => AccountDiscoveryInputReader.Hash(new
    {
        plan.Policy.Revision, source = plan.Execution.SourceRevision, plan.Execution.ExternalScope, plan.Execution.ExternalAccountIdType,
        match.Identity.ExternalId, match.Identity.Name,
        candidates = plan.Inputs.Where(x => match.CandidatePersonIds.Contains(x.PersonId)).OrderBy(x => x.PersonId).Select(x => new { x.PersonId, x.Revision })
    });

    private static T Deserialize<T>(string json) => JsonSerializer.Deserialize<T>(json)
        ?? throw new AccountNamePolicyException("La evidencia de descubrimiento está incompleta o no es válida.");

    private sealed class Plan(AccountDiscoveryExecution execution, AccountPolicyView policy, IReadOnlyList<AccountDiscoveryPersonInput> inputs,
        IReadOnlySet<Guid> selectedPeople, IReadOnlyList<Guid> applicationIds, AccountDiscoverySource? source,
        DateTimeOffset? resolutionCutoff = null)
    {
        public AccountDiscoveryExecution Execution { get; set; } = execution;
        public AccountPolicyView Policy { get; } = policy;
        public IReadOnlyList<AccountDiscoveryPersonInput> Inputs { get; } = inputs;
        public IReadOnlySet<Guid> SelectedPeople { get; } = selectedPeople;
        public IReadOnlyList<Guid> ApplicationIds { get; } = applicationIds;
        public AccountDiscoverySource? Source { get; set; } = source;
        public DateTimeOffset? ResolutionCutoff { get; } = resolutionCutoff;
        public long ObservationSaveMilliseconds { get; set; }
        public long ExternalVerificationMilliseconds { get; set; }
        public long ExternalVerificationCount { get; set; }
        public long ExternalVerificationMaxMilliseconds { get; set; }
        public long SlowExternalVerificationCount { get; set; }
        public long ApplicationMilliseconds { get; set; }
        public long ApplicationMaxMilliseconds { get; set; }
        public long SlowApplicationCount { get; set; }
    }
}
