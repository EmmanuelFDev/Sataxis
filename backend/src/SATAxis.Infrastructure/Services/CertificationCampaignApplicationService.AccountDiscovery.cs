using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.AccountDiscovery;
using SATAxis.Application.Certification;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Diagnostics;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class CertificationCampaignApplicationService
{
    private async Task MarkInterruptedAccountDiscoveriesAsync(long runId, string error, DateTimeOffset finishedAt)
    {
        var discoveries = await _db.AccountDiscoveryExecutions
            .Where(x => x.CertificationCampaignRunId == runId && x.FinishedAt == null)
            .ToArrayAsync(CancellationToken.None);
        foreach (var discovery in discoveries)
        {
            discovery.Status = "Incomplete";
            discovery.EnumerationComplete = false;
            discovery.Error = error;
            discovery.FinishedAt = finishedAt;
            var coverage = JsonSerializer.Deserialize<AccountDiscoveryCoverage[]>(discovery.PersonCoverageJson) ?? [];
            discovery.PersonCoverageJson = JsonSerializer.Serialize(coverage.Select(x => x with
            {
                Status = "Incomplete",
                Message = error
            }));
        }
    }

    private async Task<CertificationExecutionScope> PrepareAccountDiscoveryAsync(CertificationCampaignRun run,
        CertificationExecutionScope scope, long? retryOfRunId, CancellationToken ct,
        Func<int, long, long, string, CancellationToken, Task>? progressCallback = null)
    {
        if (_accountDiscovery is null || ExplicitAccountScope(scope.SnapshotJson)) return scope;
        if (!TryReadPersonContexts(scope.SnapshotJson, out var people) || people.Count == 0) return scope;
        var applications = scope.EvidenceScope.BusinessApplicationIds;
        using var document = JsonDocument.Parse(scope.SnapshotJson);
        if (scope.ResolvedFromDimensions && applications.Count == 0
            && document.RootElement.EnumerateObject().Any(x => x.Name.Equals("scopeDefinition", StringComparison.OrdinalIgnoreCase)))
            return scope;
        var bindings = _db.BusinessApplicationConnectors.AsNoTracking()
            .Where(x => !x.BusinessApplication.IsDeleted && x.BusinessApplication.Status == "Active"
                && !x.Connector.IsDeleted && !x.Connector.TechnicalConnection.IsDeleted);
        if (applications.Count > 0) bindings = bindings.Where(x => applications.Contains(x.BusinessApplicationId));
        if (scope.EvidenceScope.TechnicalPlatformIds.Count > 0)
            bindings = bindings.Where(x => scope.EvidenceScope.TechnicalPlatformIds.Contains(x.Connector.TechnicalConnection.TechnicalPlatformId));
        if (scope.EvidenceConnectorIds is not null)
            bindings = bindings.Where(x => scope.EvidenceConnectorIds.Contains(x.Connector.PublicId));
        var destinations = await bindings.Select(x => new { x.ConnectorId, ConnectorPublicId = x.Connector.PublicId,
            x.BusinessApplicationId, x.Connector.TechnicalConnection.TechnicalPlatformId }).ToArrayAsync(ct);
        if (retryOfRunId.HasValue && scope.EvidenceConnectorIds is not null
            && !scope.EvidenceConnectorIds.SetEquals(destinations.Select(x => x.ConnectorPublicId)))
            throw new AccountNamePolicyException("Cambió la vinculación Aplicación–Conector desde la ejecución original. Inicie una nueva ejecución.");
        if (destinations.Length == 0) return scope;
        var personIds = people.Select(x => x.PersonId).ToHashSet();
        if (retryOfRunId.HasValue && await _db.Accounts.AsNoTracking()
            .Where(account => scope.EvaluationScope.AccountIds.Contains(account.Id))
            .AnyAsync(account => !account.PersonId.HasValue || !personIds.Contains(account.PersonId.Value), ct))
            throw new AccountNamePolicyException(
                "El alcance congelado contiene Cuentas fuera de su población. Inicie una nueva ejecución.");
        var prepared = await _accountDiscovery.PrepareAsync(run.Id, personIds,
            destinations.GroupBy(x => x.ConnectorId).ToDictionary(x => x.Key,
                x => (IReadOnlyList<long>)x.Select(y => y.BusinessApplicationId).Distinct().ToArray()), ct, retryOfRunId,
            progressCallback is null ? null : (processed, total, token) => progressCallback(
                CertificationCampaignProgressPolicy.CalculateDiscoveryProgress(processed, total),
                processed, total, "Descubriendo Cuentas por fuente", token));
        var validation = await SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            return await _accountDiscovery.RevalidateAsync(run.Id, true, token);
        }, ct, IsolationLevel.Serializable);
        var platforms = destinations.Select(x => x.TechnicalPlatformId).ToHashSet();
        var knownAccounts = retryOfRunId.HasValue ? scope.EvaluationScope.AccountIds.ToArray() : await _db.Accounts.AsNoTracking()
            .Where(x => x.PersonId.HasValue && personIds.Contains(x.PersonId.Value) && platforms.Contains(x.TechnicalPlatformId)
                && (scope.EvaluationScope.IncludeInactive || x.Status == "Active"))
            .Select(x => x.Id).ToArrayAsync(ct);
        var candidateAccounts = knownAccounts.Concat(scope.EvaluationScope.AccountIds).Concat(prepared.AccountIds).ToHashSet();
        var accounts = (await _db.Accounts.AsNoTracking()
            .Where(account => candidateAccounts.Contains(account.Id) && account.PersonId.HasValue
                && personIds.Contains(account.PersonId.Value) && platforms.Contains(account.TechnicalPlatformId))
            .Select(account => account.Id).ToArrayAsync(ct)).ToHashSet();
        var links = await _db.AccountTechnicalConnections.AsNoTracking().Where(x => accounts.Contains(x.AccountId))
            .Select(x => new { x.AccountId, x.ConnectorId }).ToArrayAsync(ct);
        var connectorAccounts = destinations.Select(x => x.ConnectorId).Distinct().ToDictionary(id => id,
            id => (IReadOnlySet<long>)accounts.Where(account => !validation.IsInvalid(account, id)
                && links.Any(x => x.AccountId == account && x.ConnectorId == id)).ToHashSet());
        var evaluation = scope.EvaluationScope with { PersonIds = personIds, AccountIds = accounts };
        var evidence = scope.EvidenceScope with { PersonIds = personIds, AccountIds = accounts,
            BusinessApplicationIds = destinations.Select(x => x.BusinessApplicationId).ToHashSet(),
            TechnicalPlatformIds = platforms, AccountIdsByConnector = connectorAccounts };
        var values = document.RootElement.EnumerateObject().ToDictionary(x => x.Name, x => x.Value.Clone(), StringComparer.OrdinalIgnoreCase);
        values["personIds"] = JsonSerializer.SerializeToElement(personIds.Order());
        values["accountIds"] = JsonSerializer.SerializeToElement(accounts.Order());
        values["summary"] = JsonSerializer.SerializeToElement(
            $"Alcance congelado · {PeopleLabel(personIds.Count)} · {accounts.Count} Cuentas");
        if (!scope.ResolvedFromDimensions) values["scopeResolutionContract"] = JsonSerializer.SerializeToElement("AccountDiscovery");
        values["businessApplicationIds"] = JsonSerializer.SerializeToElement(evaluation.BusinessApplicationIds.Order());
        values["technicalPlatformIds"] = JsonSerializer.SerializeToElement(evaluation.TechnicalPlatformIds.Order());
        values["roleIds"] = JsonSerializer.SerializeToElement(evaluation.RoleIds.Order());
        values["permissionIds"] = JsonSerializer.SerializeToElement(evaluation.PermissionIds.Order());
        values["organizationUnitIds"] = JsonSerializer.SerializeToElement(evaluation.OrganizationUnitIds.Order());
        values["positionIds"] = JsonSerializer.SerializeToElement(evaluation.PositionIds.Order());
        values["laborRoleIds"] = JsonSerializer.SerializeToElement(evaluation.LaborRoleIds.Order());
        values["evidenceAccountIds"] = JsonSerializer.SerializeToElement(accounts.Order());
        values["evidenceBusinessApplicationIds"] = JsonSerializer.SerializeToElement(evidence.BusinessApplicationIds.Order());
        values["evidenceTechnicalPlatformIds"] = JsonSerializer.SerializeToElement(platforms.Order());
        values["evidenceAccountIdsByConnector"] = JsonSerializer.SerializeToElement(connectorAccounts);
        values["accountDiscoveryExecutionIds"] = JsonSerializer.SerializeToElement(prepared.ExecutionIds);
        values["accountDiscoveryEnabled"] = JsonSerializer.SerializeToElement(true);
        values["evidenceConnectorIds"] = JsonSerializer.SerializeToElement(destinations.Select(x => x.ConnectorPublicId).Distinct().Order());
        if (!retryOfRunId.HasValue && CertificationHierarchySnapshotReader.ReadTechnicalApplications(scope.SnapshotJson).Count == 0)
            values["technicalScopeApplications"] = JsonSerializer.SerializeToElement(
                await BuildTechnicalScopeApplicationSnapshotsAsync(evidence, ct));
        return scope with { EvaluationScope = evaluation, EvidenceScope = evidence,
            EvidenceConnectorIds = destinations.Select(x => x.ConnectorPublicId).ToHashSet(),
            SnapshotJson = JsonSerializer.Serialize(values) };
    }

    internal static bool ExplicitAccountScope(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (root.EnumerateObject().Any(property => property.Name.Equals("personContexts", StringComparison.OrdinalIgnoreCase)
                && property.Value.ValueKind == JsonValueKind.Array))
        {
            var selection = root.EnumerateObject().FirstOrDefault(property =>
                property.Name.Equals("accountSelectionExplicit", StringComparison.OrdinalIgnoreCase));
            if (selection.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return selection.Value.GetBoolean();
        }
        if (root.EnumerateObject().Any(x => x.Name.Equals("accountDiscoveryEnabled", StringComparison.OrdinalIgnoreCase)
            && x.Value.ValueKind == JsonValueKind.True)) return false;
        foreach (var property in root.EnumerateObject())
        {
            if (property.Name.Equals("dimensions", StringComparison.OrdinalIgnoreCase)
                || property.Name.Equals("sourceDimensions", StringComparison.OrdinalIgnoreCase))
            {
                var dimensions = property.Value.EnumerateArray().ToArray();
                return dimensions.Length > 0 && dimensions.All(x => x.EnumerateObject()
                    .Any(y => y.Name.Equals("type", StringComparison.OrdinalIgnoreCase)
                        && CertificationScope.NormalizeDimensionType(y.Value.ToString()) == "Account"));
            }
        }
        // En el contrato resuelto por origen las Cuentas son derivadas, no una selección explícita.
        return !root.EnumerateObject().Any(x => x.Name.Equals("scopeDefinition", StringComparison.OrdinalIgnoreCase))
            && root.EnumerateObject().Any(x => (x.Name.Equals("accountIds", StringComparison.OrdinalIgnoreCase)
                    || x.Name.Equals("accounts", StringComparison.OrdinalIgnoreCase))
                && x.Value.ValueKind == JsonValueKind.Array && x.Value.GetArrayLength() > 0);
    }

    private async Task<(IReadOnlyList<CertificationEvaluation> Evaluations, CertificationEvaluationPersistenceResult Result,
        CertificationCampaign Campaign, CertificationCampaignRun Run, CertificationEvidencePackage Package)>
        PersistDiscoveryAwareEvaluationAsync(long campaignId, long runId,
            IReadOnlyList<CertificationAccessFact> facts, CertificationExecutionScope scope,
            CertificationEvidencePreparationResult evidence, long certifierId, DateTimeOffset now,
            Func<int, long, long, string, CancellationToken, Task>? progressCallback, CancellationToken ct)
    {
        async Task<(IReadOnlyList<CertificationEvaluation>, CertificationEvaluationPersistenceResult,
            CertificationCampaign, CertificationCampaignRun, CertificationEvidencePackage)> Persist(CancellationToken token)
        {
            using var attemptTiming = CertificationPerformanceSession.Measure("cierre.intento");
            if (progressCallback is not null)
            {
                await progressCallback(CertificationCampaignProgressPolicy.EvidenceCaptured, 0, 0,
                    "Revalidando la cobertura de Cuentas y preparando accesos", token);
            }
            var validation = new AccountDiscoveryValidation([], new Dictionary<long, IReadOnlySet<long>>());
            using var validationTiming = CertificationPerformanceSession.Measure("cierre.revalidacion");
            if (_accountDiscovery is not null)
            {
                using (var lockTiming = CertificationPerformanceSession.Measure("cierre.esperabloqueomodelo"))
                {
                    await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
                    lockTiming?.Complete();
                }
                validation = await _accountDiscovery.RevalidateAsync(runId, true, token);
            }
            // El rollback del runner limpia el seguimiento. Cada intento debe recuperar sus
            // propias entidades, sin volver a agregar el grafo desacoplado del intento anterior.
            var campaign = await _db.CertificationCampaigns.SingleAsync(x => x.Id == campaignId, token);
            var run = await _db.CertificationCampaignRuns.SingleAsync(x => x.Id == runId, token);
            var roleIds = facts.Where(x => x.AccessKind == CertificationAccessKinds.TechnicalRole && x.AccessId.HasValue)
                .Select(x => x.AccessId!.Value).Distinct().ToArray();
            var permissionIds = facts.Where(x => x.AccessKind == CertificationAccessKinds.TechnicalPermission && x.AccessId.HasValue)
                .Select(x => x.AccessId!.Value).Distinct().ToArray();
            var roleConnectors = await _db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking().Where(x => roleIds.Contains(x.Id) && x.ConnectorId.HasValue)
                .ToDictionaryAsync(x => x.Id, x => x.ConnectorId!.Value, token);
            var permissionConnectors = await _db.TechnicalPermissions.IgnoreQueryFilters().AsNoTracking().Where(x => permissionIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, x => x.ConnectorId, token);
            // El descubrimiento conoce la ausencia; los hechos esperados indican si esa Cuenta era necesaria.
            validation = await ResolveMissingAccountApplicabilityAsync(runId, validation, facts,
                roleConnectors, permissionConnectors, token);
            validationTiming?.Complete();
            validationTiming?.Dispose();
            using var evaluationTiming = CertificationPerformanceSession.Measure("cierre.evaluacion");
            var evaluations = (await _engine.EvaluateAsync(facts.Select(fact =>
            {
                var connectorId = fact.AccessId.HasValue ? fact.AccessKind == CertificationAccessKinds.TechnicalRole
                    ? roleConnectors.GetValueOrDefault(fact.AccessId.Value)
                    : permissionConnectors.GetValueOrDefault(fact.AccessId.Value) : 0;
                var invalid = fact.AccountId.HasValue && (connectorId > 0
                    ? validation.IsInvalid(fact.AccountId.Value, connectorId)
                    : fact.ObservedSources.Any(source => source.ConnectorId.HasValue
                        && validation.IsInvalid(fact.AccountId.Value, source.ConnectorId.Value)));
                if (invalid)
                    return fact with { ObservedIdentityVerified = false, EvidenceAvailable = false,
                        ExternalAccountAbsenceConfirmed = false, EvaluationReasonCode = "AccountDiscoveryDependencyChanged" };

                if (!fact.AccountId.HasValue || fact.RecipientResolution is not { Status: CertificationRecipientResolutionStatuses.Resolved } recipient
                    || !validation.EmptyAuthoritativeAccountSources.TryGetValue(connectorId, out var applications)
                    || !applications.Contains(recipient.BusinessApplicationId))
                    return fact;

                if (fact.EvidenceAvailable && !fact.ExternalAccountAbsenceConfirmed && fact.ObservedSources.Count == 0)
                    return fact with
                    {
                        EvidenceAvailable = false,
                        EvaluationReasonCode = CertificationEvaluationReasonCodes.ConflictingAccountEvidence,
                        EvidenceFailureExplanation = "La enumeración de Cuentas y la búsqueda específica devolvieron resultados contradictorios."
                    };

                return fact with
                {
                    ExternalAccountAbsenceConfirmed = true,
                    EvidenceInformation = (fact.EvidenceInformation
                        + " La enumeración completa de Cuentas del Conector no devolvió registros.").Trim()
                };
            }), scope.EvaluationScope,
                progressCallback is null ? null : (processed, total, progressToken) => progressCallback(
                    CertificationCampaignProgressPolicy.CalculateAccessProgress(processed, total),
                    processed, total, "Comparando accesos esperados y observados", progressToken), token)).ToList();
            evaluations.AddRange(await BuildUncataloguedAccountEvaluationsAsync(runId, scope.EvaluationScope,
                validation.Coverage, token));
            evaluations.AddRange(await BuildDiscoveryCoverageEvaluationsAsync(validation.Coverage, token));
            evaluations.AddRange(await BuildSourceCoverageEvaluationsAsync(evidence.Sources, scope, run, evaluations, token));
            evaluationTiming?.Complete(evaluations.Count);
            evaluationTiming?.Dispose();
            if (progressCallback is not null)
            {
                await progressCallback(CertificationCampaignProgressPolicy.EvaluationCompleted, 0,
                    CertificationCampaignProgressPolicy.FinalizationSteps,
                    "Consolidando resultados e incidencias", token);
            }
            if (validation.Coverage.Any(x => x.Status != "Complete"))
                run.EvidenceStatus = run.AvailableEvidenceSourceCount > 0 ? CertificationEvidenceStatuses.Partial : CertificationEvidenceStatuses.None;
            using var itemsTiming = CertificationPerformanceSession.Measure("cierre.items");
            var result = await _evaluationPersistence.PersistAsync(campaign.Id, run, evaluations, certifierId, now, token);
            itemsTiming?.Complete(result.Items.Count);
            itemsTiming?.Dispose();
            if (progressCallback is not null)
            {
                await progressCallback(CertificationCampaignProgressPolicy.ItemsPrepared, 1,
                    CertificationCampaignProgressPolicy.FinalizationSteps,
                    "Guardando ítems y desvíos de certificación", token);
            }
            using var packageTiming = CertificationPerformanceSession.Measure("cierre.paqueteysellado");
            var package = await CreateCertificationEvidencePackageAsync(campaign, run, evidence, result.Items, token);
            foreach (var item in result.Items)
            {
                item.EvidencePackageItemReference = $"evidence-package:{package.PublicId}/item:{item.PublicId}";
            }
            _db.CertificationCampaignEvents.Add(CertificationRunCompletionUpdater.Complete(campaign, run, evaluations,
                result.AccessDeviations, evidence, DateTimeOffset.UtcNow));
            await _db.SaveChangesAsync(token);
            packageTiming?.Complete(result.Items.Count);
            packageTiming?.Dispose();
            if (progressCallback is not null)
            {
                await progressCallback(CertificationCampaignProgressPolicy.EvidenceSealed, 2,
                    CertificationCampaignProgressPolicy.FinalizationSteps,
                    "Paquete de evidencia sellado", token);
            }
            attemptTiming?.Complete();
            return (evaluations, result, campaign, run, package);
        }
        // La publicación del estado verificable, todos los ítems y el paquete sellado
        // constituyen una sola transacción. Sólo se reintenta esta persistencia interna.
        // Las dependencias de cola se leen con ExecutionQueueDependencyQuery para
        // no retener bloqueos que impidan el progreso y el heartbeat de este trabajo.
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return _db.Database.IsRelational()
                    ? await SataxisEfTransaction.ExecuteAsync(_db, Persist, ct, IsolationLevel.Serializable)
                    : await Persist(ct);
            }
            catch (DbUpdateConcurrencyException) when (_db.Database.IsRelational() && attempt < 2)
            {
                _db.ChangeTracker.Clear();
            }
        }
    }

    private async Task<AccountDiscoveryValidation> ResolveMissingAccountApplicabilityAsync(
        long runId, AccountDiscoveryValidation validation, IReadOnlyList<CertificationAccessFact> facts,
        IReadOnlyDictionary<long, long> roleConnectors, IReadOnlyDictionary<long, long> permissionConnectors,
        CancellationToken ct)
    {
        var missing = validation.Coverage.Where(x => x.Status == "MissingExternalAccount").ToArray();
        if (missing.Length == 0) return validation;

        var personPublicIds = missing.Select(x => x.PersonId).Distinct().ToArray();
        var people = await _db.Persons.AsNoTracking().Where(x => personPublicIds.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.PublicId, x => x.Id, ct);
        var connectorPublicIds = missing.Select(x => x.ConnectorId).Distinct().ToArray();
        var connectors = await _db.Connectors.AsNoTracking().Where(x => connectorPublicIds.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.PublicId, x => x.Id, ct);
        var applicationIds = facts.Where(x => x.BusinessApplicationId.HasValue)
            .Select(x => x.BusinessApplicationId!.Value).Distinct().ToArray();
        var applications = await _db.BusinessApplications.AsNoTracking().Where(x => applicationIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
        var expectedTargets = facts.Where(x => x.PersonId.HasValue && x.BusinessApplicationId.HasValue
                && x.AccessId.HasValue && x.ExpectedSources.Count > 0)
            .Select(x => (PersonId: x.PersonId!.Value, ApplicationId: x.BusinessApplicationId!.Value,
                ConnectorId: x.AccessKind == CertificationAccessKinds.TechnicalRole
                    ? roleConnectors.GetValueOrDefault(x.AccessId!.Value)
                    : x.AccessKind == CertificationAccessKinds.TechnicalPermission
                        ? permissionConnectors.GetValueOrDefault(x.AccessId!.Value) : 0))
            .Where(x => x.ConnectorId > 0)
            .ToHashSet();

        var notRequired = missing.Where(item => people.TryGetValue(item.PersonId, out var personId)
                && connectors.TryGetValue(item.ConnectorId, out var connectorId)
                && !expectedTargets.Any(target => target.PersonId == personId && target.ConnectorId == connectorId
                    && applications.TryGetValue(target.ApplicationId, out var applicationPublicId)
                    && item.ApplicationIds.Contains(applicationPublicId)))
            .Select(x => (x.PersonId, x.ConnectorId)).ToHashSet();
        if (notRequired.Count == 0) return validation;

        const string message = "Se completó la enumeración y no se identificó una Cuenta externa de esta Identidad en el Conector. No tiene accesos esperados en las Aplicaciones seleccionadas de este Conector.";
        AccountDiscoveryCoverage Normalize(AccountDiscoveryCoverage item) =>
            item.Status == "MissingExternalAccount" && notRequired.Contains((item.PersonId, item.ConnectorId))
                ? item with { Status = "Complete", Message = message } : item;
        var normalized = validation.Coverage.Select(Normalize).ToArray();
        var executions = await _db.AccountDiscoveryExecutions.Where(x => x.CertificationCampaignRunId == runId)
            .ToArrayAsync(ct);
        foreach (var execution in executions)
        {
            var frozen = JsonSerializer.Deserialize<AccountDiscoveryCoverage[]>(execution.PersonCoverageJson) ?? [];
            var updated = frozen.Select(Normalize).ToArray();
            if (frozen.SequenceEqual(updated)) continue;
            execution.PersonCoverageJson = JsonSerializer.Serialize(updated);
            if (updated.All(x => x.Status == "Complete")) execution.Status = "Complete";
        }
        return validation with { Coverage = normalized };
    }

    private async Task<IReadOnlyList<CertificationEvaluation>> BuildUncataloguedAccountEvaluationsAsync(
        long runId, CertificationScope scope, IReadOnlyList<AccountDiscoveryCoverage> coverage, CancellationToken ct)
    {
        if (!scope.IncludeExcess) return [];
        var executions = await _db.AccountDiscoveryExecutions.AsNoTracking()
            .Where(x => x.CertificationCampaignRunId == runId).ToArrayAsync(ct);
        if (executions.Length == 0) return [];
        var executionIds = executions.Select(x => x.Id).ToArray();
        var observations = await _db.AccountDiscoveryObservations.AsNoTracking()
            .Where(x => executionIds.Contains(x.AccountDiscoveryExecutionId) && x.Status == "Uncatalogued"
                && x.PersonId.HasValue && !x.AccountId.HasValue).ToArrayAsync(ct);
        if (observations.Length == 0) return [];
        var personIds = observations.Select(x => x.PersonId!.Value).Distinct().ToArray();
        var people = await _db.Persons.IgnoreQueryFilters().AsNoTracking()
            .Where(x => personIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var connectorIds = executions.Select(x => x.ConnectorId).Distinct().ToArray();
        var connectors = await _db.Connectors.IgnoreQueryFilters().AsNoTracking()
            .Include(x => x.TechnicalConnection).Where(x => connectorIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, ct);
        return observations.Select(observation =>
        {
            var execution = executions.Single(x => x.Id == observation.AccountDiscoveryExecutionId);
            var connector = connectors[execution.ConnectorId];
            var person = people[observation.PersonId!.Value];
            return (observation, execution, connector, person);
        }).Where(x => (scope.PersonIds.Count == 0 || scope.PersonIds.Contains(x.person.Id))
            && (scope.TechnicalPlatformIds.Count == 0
                || scope.TechnicalPlatformIds.Contains(x.connector.TechnicalConnection.TechnicalPlatformId))
            && coverage.Any(item => item.PersonId == x.person.PublicId && item.ConnectorId == x.connector.PublicId
                && item.Status == "Complete"))
            .Select(x => new CertificationEvaluation(
                $"UncataloguedAccount|{x.execution.PublicId:N}|{x.observation.PublicId:N}",
                x.person.Id, null, x.connector.TechnicalConnection.TechnicalPlatformId, null,
                CertificationAccessKinds.PlatformAccount, null,
                $"EXTERNAL_ACCOUNT_{x.connector.PublicId:N}_{x.observation.PublicId:N}", x.observation.AccountName,
                CertificationAccessComparisonResults.Excess, false, true, "High", "Investigate",
                $"La Cuenta externa {x.observation.AccountName} fue identificada en el Conector {x.connector.Name} "
                    + $"y atribuida a {x.person.FullName} por la política de nombres. No existe como Cuenta catalogada "
                    + "en SATAxis; se informa el exceso sin crearla ni modificar el origen externo.",
                [], [new CertificationObservedSource("PlatformAccount", x.connector.Id, null,
                    x.observation.ExternalAccountId, x.connector.Name, x.execution.FinishedAt,
                    $"account-discovery-observation:{x.observation.PublicId}")],
                AccountName: x.observation.AccountName, ConnectorName: x.connector.Name))
            .ToArray();
    }

    private async Task<IReadOnlyList<CertificationEvaluation>> BuildDiscoveryCoverageEvaluationsAsync(
        IReadOnlyList<AccountDiscoveryCoverage> coverage, CancellationToken ct)
    {
        var missing = coverage.Where(x => x.Status != "Complete").ToArray();
        if (missing.Length == 0) return [];
        var personIds = missing.Select(x => x.PersonId).Distinct().ToArray();
        var people = await _db.Persons.IgnoreQueryFilters().AsNoTracking().Where(x => personIds.Contains(x.PublicId)).ToDictionaryAsync(x => x.PublicId, ct);
        var connectorIds = missing.Select(x => x.ConnectorId).Distinct().ToArray();
        var connectors = await _db.Connectors.IgnoreQueryFilters().AsNoTracking()
            .Where(x => connectorIds.Contains(x.PublicId))
            .ToDictionaryAsync(x => x.PublicId, x => new { x.TechnicalConnection.TechnicalPlatformId, x.Name }, ct);
        return missing.Select(item => new CertificationEvaluation(
            $"AccountDiscovery|{item.PersonId}|{item.ConnectorId}", people[item.PersonId].Id, null, connectors[item.ConnectorId].TechnicalPlatformId, null,
            CertificationAccessKinds.AccountDiscovery, null, $"DISCOVERY_{item.ConnectorId:N}", "Cobertura de descubrimiento de Cuentas",
            CertificationAccessComparisonResults.NotEvaluable, false, false, "Medium", "ReviewAccountDiscovery",
            item.Message, [], [], false, EvaluationReasonCode: "AccountDiscovery" + item.Status,
            ConnectorName: connectors[item.ConnectorId].Name) { Diagnostic = item.Diagnostic }).ToArray();
    }

    private async Task<IReadOnlyList<CertificationEvaluation>> BuildSourceCoverageEvaluationsAsync(
        IReadOnlyList<CertificationEvidenceSourceResult> sources,
        CertificationExecutionScope scope,
        CertificationCampaignRun run,
        IReadOnlyList<CertificationEvaluation> accessEvaluations,
        CancellationToken ct)
    {
        var scopedApplications = CertificationHierarchySnapshotReader.ReadTechnicalApplications(run.ScopeSnapshotJson);
        var scopedConnectorIds = scopedApplications
            .SelectMany(application => application.ConnectorIds ?? [])
            .Where(connectorId => connectorId != Guid.Empty)
            .Where(connectorId => scope.EvidenceConnectorIds is null
                || scope.EvidenceConnectorIds.Contains(connectorId))
            .Distinct()
            .ToArray();
        var applicationIds = scopedApplications.Select(application => application.BusinessApplicationId).Distinct().ToArray();
        if (scopedConnectorIds.Length == 0 || applicationIds.Length == 0
            || !TryReadPersonContexts(run.ScopeSnapshotJson, out var contexts) || contexts.Count == 0)
        {
            return [];
        }

        var personIds = contexts.Select(context => context.PersonId).ToHashSet();
        var connectors = await _db.Connectors.IgnoreQueryFilters().AsNoTracking()
            .Where(connector => scopedConnectorIds.Contains(connector.PublicId))
            .Select(connector => new { connector.Id, connector.PublicId, connector.Name, connector.TechnicalConnection.TechnicalPlatformId })
            .ToListAsync(ct);
        var connectorById = connectors.ToDictionary(connector => connector.Id);
        var connectorIds = connectorById.Keys.ToArray();
        var recipients = await _db.ApplicationConnectorAccountRecipients.IgnoreQueryFilters().AsNoTracking()
            .Where(recipient => !recipient.IsDeleted && recipient.Status == "Active"
                && !recipient.AccountTechnicalConnection.IsDeleted
                && recipient.AccountTechnicalConnection.Account != null
                && !recipient.AccountTechnicalConnection.Account.IsDeleted
                && (scope.EvaluationScope.IncludeInactive
                    || recipient.AccountTechnicalConnection.Account.Status == "Active")
                && !recipient.BusinessApplicationConnector.IsDeleted
                && recipient.AccountTechnicalConnection.ConnectorId == recipient.BusinessApplicationConnector.ConnectorId
                && applicationIds.Contains(recipient.BusinessApplicationConnector.BusinessApplicationId)
                && connectorIds.Contains(recipient.BusinessApplicationConnector.ConnectorId)
                && personIds.Contains(recipient.PersonId))
            .Select(recipient => new
            {
                recipient.PersonId,
                recipient.AccountTechnicalConnection.AccountId,
                recipient.BusinessApplicationConnector.BusinessApplicationId,
                recipient.BusinessApplicationConnector.ConnectorId
            })
            .ToListAsync(ct);
        var accountScope = scope.EvaluationScope.AccountIds;
        var scopedRecipients = recipients
            .Where(recipient => accountScope.Count == 0 || accountScope.Contains(recipient.AccountId))
            .DistinctBy(recipient => (recipient.PersonId, recipient.AccountId,
                recipient.BusinessApplicationId, recipient.ConnectorId))
            .ToArray();
        var accountIds = scopedRecipients.Select(recipient => recipient.AccountId).Distinct().ToArray();
        var accountNames = await _db.Accounts.IgnoreQueryFilters().AsNoTracking()
            .Where(account => accountIds.Contains(account.Id))
            .ToDictionaryAsync(account => account.Id, account => account.Username, ct);

        var affectedRecipients = scopedRecipients.Select(recipient =>
        {
            if (!connectorById.TryGetValue(recipient.ConnectorId, out var connector)) return null;
            var application = scopedApplications.FirstOrDefault(item =>
                item.BusinessApplicationId == recipient.BusinessApplicationId
                && item.ConnectorIds?.Contains(connector.PublicId) == true);
            return application is null ? null : new CertificationSourceCoverageRecipient(
                recipient.PersonId, recipient.AccountId, recipient.BusinessApplicationId,
                connector.TechnicalPlatformId, connector.PublicId,
                accountNames.GetValueOrDefault(recipient.AccountId) ?? "Cuenta no identificada",
                application.ApplicationName, application.TechnicalPlatformName, connector.Name);
        }).OfType<CertificationSourceCoverageRecipient>().ToArray();
        return CertificationSourceCoverageProjector.Project(affectedRecipients, sources, accessEvaluations);
    }

    internal static Guid CoverageConnectorId(CertificationItem item)
    {
        var prefix = item.AccessKind switch
        {
            CertificationAccessKinds.AccountDiscovery => "DISCOVERY_",
            CertificationAccessKinds.EvidenceCoverage => "EVIDENCE_",
            _ => string.Empty
        };
        return prefix.Length > 0
            && item.AccessCode.StartsWith(prefix, StringComparison.Ordinal)
            && Guid.TryParseExact(item.AccessCode.AsSpan(prefix.Length), "N", out var connectorId)
                ? connectorId : Guid.Empty;
    }
}
