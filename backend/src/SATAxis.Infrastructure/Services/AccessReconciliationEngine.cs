using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.Connectors;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

internal sealed partial class AccessReconciliationEngine
{
    private readonly SataxisDbContext _db;

    private sealed record TargetDescriptor(
        string Kind,
        long Id,
        long TechnicalPlatformId,
        long BusinessApplicationId,
        long ConnectorId,
        string Code,
        string Name,
        string Severity
    );

    private sealed record MatrixExpectation(
        SecurityMatrixRow MatrixRow,
        Account Account,
        TargetDescriptor Target,
        bool Required,
        bool Allowed,
        bool Forbidden,
        string SourceDetails
    );

    private sealed record Observation(
        bool HasEvidence,
        bool IsPresent,
        long? DetectedTechnicalAccessId,
        string Details
    );

    private sealed record Evaluation(
        long? SecurityMatrixRowId,
        long? DetectedTechnicalAccessId,
        long? PersonId,
        long? AccountId,
        long? TechnicalPlatformId,
        long? BusinessApplicationId,
        string? TargetKind,
        long? TargetId,
        string TargetLabel,
        string ResultType,
        string Severity,
        string Details,
        string? DeviationType,
        string RecommendedAction,
        string StableDiscriminator
    );

    private sealed record Catalog(
        IReadOnlyDictionary<long, TechnicalRole> Roles,
        IReadOnlyDictionary<long, TechnicalPermission> Permissions,
        IReadOnlyDictionary<long, TechnicalAccessResource> Resources,
        IReadOnlyDictionary<long, Connector> Connectors,
        IReadOnlyList<TechnicalRolePermission> RolePermissions,
        IReadOnlyList<TechnicalRoleComposition> RoleRelations,
        IReadOnlyList<TechnicalRoleOperation> QueryOperations
    );

    public AccessReconciliationEngine(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public async Task ExecuteAsync(
        AccessReconciliationRun reconciliationRun,
        long? securityMatrixId,
        long? securityMatrixVersionId,
        long? connectorRunId,
        CancellationToken cancellationToken
    )
    {
        var now = DateTimeOffset.UtcNow;
        _sapEvidence = null;
        var evidenceRun = connectorRunId.HasValue
            ? await _db.ConnectorRuns.AsNoTracking().IgnoreQueryFilters()
                .FirstAsync(x => x.Id == connectorRunId.Value && !x.IsDeleted, cancellationToken)
            : null;
        Connector? evidenceConnector = null;
        if (evidenceRun is not null)
        {
            if (evidenceRun.Status is not (ConnectorRunStatuses.Completed or ConnectorRunStatuses.CompletedWithWarnings))
            {
                throw new InvalidOperationException(
                    $"La ejecución de Conector {evidenceRun.RunNumber} no está completada y no puede usarse como evidencia de conciliación.");
            }
            evidenceConnector = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                .FirstAsync(x => x.Id == evidenceRun.ConnectorId && !x.IsDeleted, cancellationToken);
            await EnsureCompleteAccessEvidenceAsync(evidenceRun.Id, evidenceConnector, cancellationToken);
        }

        var matrixVersion = await ResolveMatrixVersionAsync(
            securityMatrixId,
            securityMatrixVersionId,
            cancellationToken);
        if (matrixVersion is not null)
        {
            reconciliationRun.SecurityMatrixId = matrixVersion.SecurityMatrixId;
            reconciliationRun.SecurityMatrixVersionId = matrixVersion.Id;
        }

        var catalog = await LoadCatalogAsync(cancellationToken);
        var accounts = await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var applicationConnectorAccountRecipients = await _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Include(x => x.AccountTechnicalConnection)
            .Include(x => x.BusinessApplicationConnector)
            .Where(x => !x.IsDeleted)
            .ToListAsync(cancellationToken);
        var roleAssignments = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted)
            .ToListAsync(cancellationToken);
        var permissionAssignments = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted)
            .ToListAsync(cancellationToken);
        ApplySapObservations(roleAssignments, permissionAssignments, catalog, evidenceRun);
        var detectedPermissionIds = evidenceRun is null
            ? new Dictionary<(long AccountId, long PermissionId), long>()
            : (await _db.DetectedTechnicalAccesses.AsNoTracking().IgnoreQueryFilters()
                    .Where(x => !x.IsDeleted
                                && x.ConnectorRunId == evidenceRun.Id
                                && x.AccountId.HasValue
                                && x.TechnicalPermissionId.HasValue)
                    .Select(x => new
                    {
                        AccountId = x.AccountId!.Value,
                        PermissionId = x.TechnicalPermissionId!.Value,
                        x.Id
                    })
                    .ToListAsync(cancellationToken))
                .GroupBy(x => (x.AccountId, x.PermissionId))
                .ToDictionary(x => x.Key, x => x.OrderBy(y => y.Id).First().Id);

        var evaluations = matrixVersion is null
            ? BuildAssignmentEvaluations(
                catalog,
                accounts,
                roleAssignments,
                permissionAssignments,
                detectedPermissionIds,
                evidenceRun,
                evidenceConnector)
            : await BuildMatrixEvaluationsAsync(
                matrixVersion,
                catalog,
                accounts,
                applicationConnectorAccountRecipients,
                roleAssignments,
                permissionAssignments,
                detectedPermissionIds,
                evidenceRun,
                evidenceConnector,
                now,
                cancellationToken);

        if (evidenceRun is not null && evidenceConnector is not null)
        {
            evaluations.AddRange(await BuildUnmappedEvidenceEvaluationsAsync(
                evidenceRun,
                evidenceConnector,
                cancellationToken));
        }
        foreach (var evaluation in evaluations)
        {
            _db.AccessReconciliationResults.Add(new AccessReconciliationResult
            {
                AccessReconciliationRunId = reconciliationRun.Id,
                SecurityMatrixRowId = evaluation.SecurityMatrixRowId,
                DetectedTechnicalAccessId = evaluation.DetectedTechnicalAccessId,
                PersonId = evaluation.PersonId,
                AccountId = evaluation.AccountId,
                TechnicalPlatformId = evaluation.TechnicalPlatformId,
                BusinessApplicationId = evaluation.BusinessApplicationId,
                TechnicalRoleId = evaluation.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                    ? evaluation.TargetId
                    : null,
                TechnicalPermissionId = evaluation.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission
                    ? evaluation.TargetId
                    : null,
                ResultType = evaluation.ResultType,
                Severity = evaluation.Severity,
                Details = evaluation.Details
            });
        }

        var scopeKey = matrixVersion is null
            ? $"ASSIGNMENTS:{evidenceConnector?.Id.ToString() ?? "ALL"}"
            : $"MATRIX:{matrixVersion.Id}:{evidenceConnector?.Id.ToString() ?? "ALL"}";
        var deviationCount = await SynchronizeDeviationsAsync(
            reconciliationRun,
            scopeKey,
            evaluations,
            evidenceRun is not null || matrixVersion is null && evaluations.All(x => x.ResultType != "NotEvaluable"),
            now,
            evidenceRun?.StartedAt,
            roleAssignments.ToDictionary(x => (x.AccountId, Kind: "TechnicalRole", TargetId: x.TechnicalRoleId), x => x.LastObservedAt)
                .Concat(permissionAssignments.Select(x => new KeyValuePair<(long, string, long), DateTimeOffset?>((x.AccountId, "TechnicalPermission", x.TechnicalPermissionId), x.LastObservedAt)))
                .ToDictionary(x => x.Key, x => x.Value),
            cancellationToken);

        reconciliationRun.TotalComparedAccesses = evaluations.Count;
        reconciliationRun.MatchingAccesses = evaluations.Count(x => x.ResultType == "Match");
        reconciliationRun.NonMatchingAccesses = evaluations.Count - reconciliationRun.MatchingAccesses;
        reconciliationRun.DeviationCount = deviationCount;
        reconciliationRun.Status = evaluations.Any(x => x.ResultType == "NotEvaluable")
            ? ConnectorRunStatuses.CompletedWithWarnings
            : ConnectorRunStatuses.Completed;
        reconciliationRun.FinishedAt = now;
        reconciliationRun.Summary = evaluations.Count == 0
            ? "La conciliación terminó sin objetivos físicos dentro del alcance seleccionado."
            : $"Conciliación completada: {reconciliationRun.MatchingAccesses} coincidencia(s), "
              + $"{reconciliationRun.NonMatchingAccesses} diferencia(s) y {deviationCount} desvío(s) vigente(s).";
        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task<SecurityMatrixVersion?> ResolveMatrixVersionAsync(
        long? matrixId,
        long? versionId,
        CancellationToken cancellationToken
    )
    {
        if (versionId.HasValue)
        {
            var version = await (
                    from candidate in _db.SecurityMatrixVersions.AsNoTracking().IgnoreQueryFilters()
                    join matrix in _db.SecurityMatrices.AsNoTracking().IgnoreQueryFilters()
                        on candidate.SecurityMatrixId equals matrix.Id
                    where candidate.Id == versionId.Value && !candidate.IsDeleted && !matrix.IsDeleted
                    select candidate)
                .FirstOrDefaultAsync(cancellationToken)
                ?? throw new InvalidOperationException(
                    "La versión de Matriz de Seguridad no existe, fue eliminada o pertenece a una Matriz eliminada.");
            if (matrixId.HasValue && version.SecurityMatrixId != matrixId.Value)
            {
                throw new InvalidOperationException("La versión seleccionada no pertenece a la Matriz de Seguridad indicada.");
            }
            if (version.Status is not (SecurityMatrixVersionStatuses.Published or SecurityMatrixVersionStatuses.Approved))
            {
                throw new InvalidOperationException("La conciliación sólo admite versiones de Matriz aprobadas o publicadas.");
            }
            return version;
        }

        if (!matrixId.HasValue)
        {
            return null;
        }
        return await (
                       from version in _db.SecurityMatrixVersions.AsNoTracking().IgnoreQueryFilters()
                       join matrix in _db.SecurityMatrices.AsNoTracking().IgnoreQueryFilters()
                           on version.SecurityMatrixId equals matrix.Id
                       where !version.IsDeleted
                             && !matrix.IsDeleted
                             && matrix.Id == matrixId.Value
                             && version.Status == SecurityMatrixVersionStatuses.Published
                       select version)
                   .OrderByDescending(x => x.VersionNumber)
                   .FirstOrDefaultAsync(cancellationToken)
               ?? throw new InvalidOperationException("La Matriz de Seguridad no tiene una versión publicada para conciliar.");
    }

    private async Task EnsureCompleteAccessEvidenceAsync(
        long connectorRunId,
        Connector connector,
        CancellationToken cancellationToken
    )
    {
        var snapshots = await _db.ConnectorRawSnapshots.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.ConnectorRunId == connectorRunId)
            .Select(x => new { x.SourceType, x.ContentJson })
            .ToListAsync(cancellationToken);
        if (snapshots.Any(x => x.SourceType == "TestDataPlatform"))
        {
            return;
        }
        var sap = snapshots.SingleOrDefault(x => x.SourceType == "SapRoleInventory");
        if (sap is not null)
        {
            _sapEvidence = await LoadSapEvidenceAsync(connectorRunId, connector, sap.ContentJson, cancellationToken);
            return;
        }

        var inventory = snapshots.FirstOrDefault(x =>
            x.SourceType is "SqlAccessInventory" or "ActiveDirectoryInventory");
        if (inventory is null)
        {
            throw new InvalidOperationException(
                $"La ejecución del Conector {connector.Name} no contiene una instantánea de asignaciones apta para conciliación.");
        }
        try
        {
            using var document = JsonDocument.Parse(inventory.ContentJson);
            var complete = document.RootElement.ValueKind == JsonValueKind.Object
                           && document.RootElement.TryGetProperty("coverage", out var coverage)
                           && string.Equals(coverage.GetString(), "Complete", StringComparison.OrdinalIgnoreCase);
            if (!complete)
            {
                throw new InvalidOperationException(
                    $"La ejecución del Conector {connector.Name} tiene cobertura parcial; no puede afirmar accesos faltantes ni cerrar desvíos.");
            }
        }
        catch (JsonException ex)
        {
            throw new InvalidOperationException("La instantánea de asignaciones del Conector no contiene evidencia JSON válida.", ex);
        }
    }

    private async Task<Catalog> LoadCatalogAsync(
        CancellationToken cancellationToken
    )
    {
        var roles = await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active")
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var permissions = await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active")
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var resources = await _db.TechnicalAccessResources.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted)
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var connectors = await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.Status == "Active")
            .ToDictionaryAsync(x => x.Id, cancellationToken);
        var roleIds = roles.Keys.ToArray();
        var rolePermissions = await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => roleIds.Contains(x.TechnicalRoleId))
            .ToListAsync(cancellationToken);
        var roleRelations = await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => roleIds.Contains(x.ReceivingTechnicalRoleId)
                        && roleIds.Contains(x.ContributingTechnicalRoleId))
            .ToListAsync(cancellationToken);
        var queryOperations = await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.Status == "Active"
                        && x.OperationType == TechnicalPermissionOperationTypes.Query
                        && roleIds.Contains(x.TechnicalRoleId))
            .ToListAsync(cancellationToken);
        return new Catalog(
            roles,
            permissions,
            resources,
            connectors,
            rolePermissions,
            roleRelations,
            queryOperations);
    }

    private async Task<List<Evaluation>> BuildMatrixEvaluationsAsync(
        SecurityMatrixVersion matrixVersion,
        Catalog catalog,
        IReadOnlyDictionary<long, Account> accounts,
        IReadOnlyList<ApplicationConnectorAccountRecipient> applicationConnectorAccountRecipients,
        IReadOnlyList<AccountTechnicalRoleAssignment> roleAssignments,
        IReadOnlyList<AccountTechnicalPermissionAssignment> permissionAssignments,
        IReadOnlyDictionary<(long AccountId, long PermissionId), long> detectedPermissionIds,
        ConnectorRun? evidenceRun,
        Connector? evidenceConnector,
        DateTimeOffset now,
        CancellationToken cancellationToken
    )
    {
        var rows = await _db.SecurityMatrixRows.AsNoTracking().IgnoreQueryFilters()
            .OperationallyEffectiveAt(now)
            .Where(x => x.SecurityMatrixVersionId == matrixVersion.Id)
            .OrderBy(x => x.RowNumber)
            .ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var recipientTargetsByAccount = applicationConnectorAccountRecipients
            .Where(x => x.Status == "" || x.Status == "Active" || x.Status == "Activo")
            .GroupBy(x => x.AccountTechnicalConnection.AccountId)
            .ToDictionary(
                x => x.Key,
                x => x.Select(y => (y.BusinessApplicationConnector.BusinessApplicationId, y.BusinessApplicationConnector.ConnectorId)).ToHashSet());
        var expectations = new List<MatrixExpectation>();
        var evaluations = new List<Evaluation>();
        var matrixSources = new List<TechnicalAccessSourceTarget>();
        var resolver = new TechnicalRoleExecutionResolver();
        var matrix = await _db.SecurityMatrices.AsNoTracking().IgnoreQueryFilters()
            .FirstAsync(x => x.Id == matrixVersion.SecurityMatrixId && !x.IsDeleted, cancellationToken);

        foreach (var row in rows)
        {
            var (targets, issue) = ResolveMatrixRowTargets(row, catalog, resolver);
            if (issue is not null)
            {
                evaluations.Add(ConfigurationIssue(row, null, issue));
                continue;
            }

            foreach (var target in targets)
            {
                if (evidenceConnector is not null && target.ConnectorId != evidenceConnector.Id)
                {
                    continue;
                }
                if (row.TechnicalPlatformId.HasValue && row.TechnicalPlatformId.Value != target.TechnicalPlatformId)
                {
                    evaluations.Add(ConfigurationIssue(
                        row,
                        target,
                        $"La fila indica la Plataforma Técnica {row.TechnicalPlatformId.Value}, pero el objetivo {target.Name} pertenece a {target.TechnicalPlatformId}."));
                    continue;
                }
                if (row.BusinessApplicationId.HasValue && row.BusinessApplicationId.Value != target.BusinessApplicationId)
                {
                    evaluations.Add(ConfigurationIssue(
                        row,
                        target,
                        $"La fila indica la Aplicación {row.BusinessApplicationId.Value}, pero el objetivo {target.Name} pertenece a {target.BusinessApplicationId}."));
                    continue;
                }

                var (account, recipientIssueType, recipientIssue) = ResolveRecipientAccount(
                    row,
                    target,
                    accounts,
                    recipientTargetsByAccount);
                if (account is null)
                {
                    evaluations.Add(RecipientIssue(
                        row,
                        target,
                        recipientIssueType!,
                        recipientIssue!));
                    continue;
                }

                var expectedAccessType = row.ExpectedAccessType.Trim();
                expectations.Add(new MatrixExpectation(
                    row,
                    account,
                    target,
                    expectedAccessType.Equals("Required", StringComparison.OrdinalIgnoreCase),
                    expectedAccessType.Equals("Allowed", StringComparison.OrdinalIgnoreCase),
                    expectedAccessType.Equals("Forbidden", StringComparison.OrdinalIgnoreCase),
                    $"Fila {row.RowNumber} de la versión {matrixVersion.VersionNumber}."));
            }
        }

        var roleAssignmentsByKey = roleAssignments.ToDictionary(
            x => (x.AccountId, x.TechnicalRoleId));
        var permissionAssignmentsByKey = permissionAssignments.ToDictionary(
            x => (x.AccountId, x.TechnicalPermissionId));
        var expectationGroups = expectations.GroupBy(x =>
            (x.Account.Id, x.Target.Kind, x.Target.Id)).ToArray();
        foreach (var group in expectationGroups)
        {
            var first = group.First();
            var required = group.Any(x => x.Required && !x.Forbidden);
            var forbidden = group.Any(x => x.Forbidden);
            var allowed = group.Any(x => x.Allowed && !x.Forbidden);
            if (required && forbidden || !required && !forbidden && !allowed)
            {
                evaluations.Add(ConfigurationIssue(
                    first.MatrixRow,
                    first.Target,
                    required && forbidden
                        ? $"Las filas {string.Join(", ", group.Select(x => x.MatrixRow.RowNumber).Distinct())} requieren y prohíben el mismo objetivo físico."
                        : "La fila no declara el acceso como requerido, permitido ni prohibido.",
                    first.Account));
                continue;
            }

            var observation = Observe(
                first.Account.Id,
                first.Target,
                roleAssignmentsByKey,
                permissionAssignmentsByKey,
                detectedPermissionIds,
                evidenceRun);
            if (!forbidden && (required || allowed && observation.IsPresent))
            {
                var applicationConnectorAccountRecipientId = applicationConnectorAccountRecipients
                    .Where(x => !x.IsDeleted
                                && x.AccountTechnicalConnection.AccountId == first.Account.Id
                                && x.BusinessApplicationConnector.BusinessApplicationId == first.Target.BusinessApplicationId
                                && x.BusinessApplicationConnector.ConnectorId == first.Target.ConnectorId
                                && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
                    .OrderBy(x => x.Id)
                    .Select(x => (long?)x.Id)
                    .FirstOrDefault();
                foreach (var expectation in group.Where(x => !x.Forbidden
                             && (x.Required || x.Allowed && observation.IsPresent)))
                {
                    var routePrefix = $"matrix:{matrix.Id}:connector:{first.Target.ConnectorId}:";
                    matrixSources.Add(new TechnicalAccessSourceTarget(
                        first.Target.Kind,
                        first.Account.Id,
                        applicationConnectorAccountRecipientId,
                        first.Target.Id,
                        TechnicalAccessAssignmentSourceContext.Justification(
                            TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow,
                            expectation.MatrixRow.Id.ToString(),
                            $"Matriz {matrix.Name}, versión {matrixVersion.VersionNumber}, fila {expectation.MatrixRow.RowNumber}",
                            $"Acceso {(expectation.Required ? "requerido" : "permitido y observado")} por la Matriz de Seguridad.",
                            expectation.MatrixRow.ValidTo,
                            evidenceReference: evidenceRun?.RunNumber ?? string.Empty,
                            sourceRouteKey: routePrefix + $"version:{matrixVersion.Id}:row:{expectation.MatrixRow.Id}",
                            requestedTechnicalRoleId: expectation.MatrixRow.TechnicalRoleId)));
                }
            }
            evaluations.Add(EvaluateExpectedTarget(
                first,
                required,
                allowed,
                forbidden,
                observation,
                group.Select(x => x.SourceDetails).Distinct().ToArray()));
        }

        var expectedKeys = expectationGroups.Select(x => x.Key).ToHashSet();
        var populationAccountIds = expectations.Select(x => x.Account.Id).ToHashSet();
        var matrixScopes = expectations.Select(x =>
            (x.Target.TechnicalPlatformId, x.Target.BusinessApplicationId)).ToHashSet();
        foreach (var assignment in roleAssignments.Where(x =>
                     x.ObservedState == TechnicalAccessAssignmentStates.Present
                     && populationAccountIds.Contains(x.AccountId)))
        {
            if (!catalog.Roles.TryGetValue(assignment.TechnicalRoleId, out var role))
            {
                continue;
            }
            var target = DescribeRole(role, catalog);
            if (target is null
                || evidenceConnector is not null && target.ConnectorId != evidenceConnector.Id
                || evidenceRun is not null && assignment.LastObservedAt < evidenceRun.StartedAt
                || !matrixScopes.Contains((target.TechnicalPlatformId, target.BusinessApplicationId))
                || expectedKeys.Contains((assignment.AccountId, target.Kind, target.Id)))
            {
                continue;
            }
            var account = accounts[assignment.AccountId];
            evaluations.Add(UnexpectedObservedTarget(
                account,
                target,
                assignment.EvidenceReference,
                _sapEvidence?.Observations.GetValueOrDefault((account.Id, target.Kind, target.Id))?.DetectedTechnicalAccessId));
        }
        foreach (var assignment in permissionAssignments.Where(x =>
                     x.ObservedState == TechnicalAccessAssignmentStates.Present
                     && populationAccountIds.Contains(x.AccountId)))
        {
            if (!catalog.Permissions.TryGetValue(assignment.TechnicalPermissionId, out var permission))
            {
                continue;
            }
            var target = DescribePermission(permission, catalog);
            if (target is null
                || evidenceConnector is not null && target.ConnectorId != evidenceConnector.Id
                || evidenceRun is not null && assignment.LastObservedAt < evidenceRun.StartedAt
                || !matrixScopes.Contains((target.TechnicalPlatformId, target.BusinessApplicationId))
                || expectedKeys.Contains((assignment.AccountId, target.Kind, target.Id)))
            {
                continue;
            }
            var account = accounts[assignment.AccountId];
            evaluations.Add(UnexpectedObservedTarget(
                account,
                target,
                assignment.EvidenceReference,
                DetectedPermissionId(detectedPermissionIds, assignment.AccountId, assignment.TechnicalPermissionId)));
        }

        if (matrixVersion.Status == SecurityMatrixVersionStatuses.Published)
        {
            var sourcePrefix = evidenceConnector is null
                ? $"matrix:{matrix.Id}:"
                : $"matrix:{matrix.Id}:connector:{evidenceConnector.Id}:";
            var scopedSources = evidenceConnector is null
                ? matrixSources
                : matrixSources.Where(x => x.Source.SourceRouteKey.StartsWith(sourcePrefix, StringComparison.Ordinal)).ToList();
            var canCloseMissingSources = !evaluations.Any(x =>
                x.ResultType is "NotEvaluable" or "ConfigurationConflict");
            await new TechnicalAccessAssignmentStateService(_db).SynchronizeJustificationScopeAsync(
                TechnicalAccessAssignmentSourceTypes.SecurityMatrixRow,
                sourcePrefix,
                scopedSources,
                canCloseMissingSources,
                $"La versión publicada {matrixVersion.VersionNumber} de la Matriz {matrix.Name} ya no justificó este objetivo físico.",
                cancellationToken);
        }

        return evaluations;
    }

    private List<Evaluation> BuildAssignmentEvaluations(
        Catalog catalog,
        IReadOnlyDictionary<long, Account> accounts,
        IReadOnlyList<AccountTechnicalRoleAssignment> roleAssignments,
        IReadOnlyList<AccountTechnicalPermissionAssignment> permissionAssignments,
        IReadOnlyDictionary<(long AccountId, long PermissionId), long> detectedPermissionIds,
        ConnectorRun? evidenceRun,
        Connector? evidenceConnector
    )
    {
        var evaluations = new List<Evaluation>();
        foreach (var assignment in roleAssignments)
        {
            if (!accounts.TryGetValue(assignment.AccountId, out var account)
                || !catalog.Roles.TryGetValue(assignment.TechnicalRoleId, out var role))
            {
                continue;
            }
            var target = DescribeRole(role, catalog);
            if (target is null || evidenceConnector is not null && target.ConnectorId != evidenceConnector.Id)
            {
                continue;
            }
            evaluations.Add(EvaluateAssignment(
                account,
                target,
                assignment.DesiredState,
                assignment.ObservedState,
                assignment.LastObservedAt,
                assignment.EvidenceReference,
                null,
                evidenceRun));
        }
        foreach (var assignment in permissionAssignments)
        {
            if (!accounts.TryGetValue(assignment.AccountId, out var account)
                || !catalog.Permissions.TryGetValue(assignment.TechnicalPermissionId, out var permission))
            {
                continue;
            }
            var target = DescribePermission(permission, catalog);
            if (target is null || evidenceConnector is not null && target.ConnectorId != evidenceConnector.Id)
            {
                continue;
            }
            evaluations.Add(EvaluateAssignment(
                account,
                target,
                assignment.DesiredState,
                assignment.ObservedState,
                assignment.LastObservedAt,
                assignment.EvidenceReference,
                DetectedPermissionId(detectedPermissionIds, assignment.AccountId, assignment.TechnicalPermissionId),
                evidenceRun));
        }
        return evaluations;
    }

    private static (IReadOnlyList<TargetDescriptor> Targets, string? Issue) ResolveMatrixRowTargets(
        SecurityMatrixRow row,
        Catalog catalog,
        TechnicalRoleExecutionResolver resolver
    )
    {
        if (row.TechnicalRoleId.HasValue && row.TechnicalPermissionId.HasValue)
        {
            return ([], "La fila no puede indicar simultáneamente un Rol Técnico y un Permiso Técnico.");
        }

        if (row.TechnicalRoleId.HasValue)
        {
            if (!catalog.Roles.TryGetValue(row.TechnicalRoleId.Value, out var rootRole))
            {
                return ([], $"El Rol Técnico {row.TechnicalRoleId.Value} no existe o no está activo.");
            }
            var resolution = resolver.Resolve(
                [rootRole.Id],
                TechnicalPermissionOperationTypes.Query,
                catalog.Roles.Values,
                catalog.Permissions.Values,
                catalog.RolePermissions,
                catalog.RoleRelations,
                catalog.QueryOperations);
            var targets = resolution.Targets.Select(target =>
                    target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                        ? catalog.Roles.TryGetValue(target.TargetId, out var role) ? DescribeRole(role, catalog) : null
                        : catalog.Permissions.TryGetValue(target.TargetId, out var permission)
                            ? DescribePermission(permission, catalog)
                            : null)
                .Where(x => x is not null)
                .Select(x => x!)
                .ToArray();
            return targets.Length == 0
                ? ([], $"El Rol Técnico {rootRole.Name} no resuelve objetivos físicos para Query.")
                : (targets, null);
        }

        if (row.TechnicalPermissionId.HasValue)
        {
            if (!catalog.Permissions.TryGetValue(row.TechnicalPermissionId.Value, out var permission))
            {
                return ([], $"El Permiso Técnico {row.TechnicalPermissionId.Value} no existe o no está activo.");
            }
            var target = DescribePermission(permission, catalog);
            return target is null
                ? ([], $"El Permiso Técnico {permission.Name} no tiene Conector y Plataforma Técnica válidos.")
                : ([target], null);
        }

        if (row.TechnicalAccessResourceId.HasValue)
        {
            var targets = catalog.Roles.Values
                    .Where(x => x.TechnicalAccessResourceId == row.TechnicalAccessResourceId.Value)
                    .Select(x => DescribeRole(x, catalog))
                    .Where(x => x is not null)
                    .Select(x => x!)
                .Concat(catalog.Permissions.Values
                    .Where(x => x.TechnicalAccessResourceId == row.TechnicalAccessResourceId.Value)
                    .Select(x => DescribePermission(x, catalog))
                    .Where(x => x is not null)
                    .Select(x => x!))
                .DistinctBy(x => (x.Kind, x.Id))
                .ToArray();
            return targets.Length switch
            {
                1 => (targets, null),
                0 => ([], "El recurso de acceso no se corresponde con un objetivo técnico físico activo."),
                _ => ([], "El recurso de acceso se corresponde con más de un objetivo; la fila debe indicar el Rol o Permiso Técnico exacto.")
            };
        }

        return ([], "La fila no identifica un Rol Técnico, Permiso Técnico ni recurso de acceso resoluble.");
    }

    private static (Account? Account, string? IssueType, string? Issue) ResolveRecipientAccount(
        SecurityMatrixRow row,
        TargetDescriptor target,
        IReadOnlyDictionary<long, Account> accounts,
        IReadOnlyDictionary<long, HashSet<(long BusinessApplicationId, long ConnectorId)>> recipientTargetsByAccount
    )
    {
        if (row.AccountId.HasValue)
        {
            if (!accounts.TryGetValue(row.AccountId.Value, out var explicitAccount))
            {
                return (null, AccessDeviationTypes.MissingRecipientAccount, "La Cuenta indicada por la fila no existe o fue eliminada.");
            }
            if (row.PersonId.HasValue && explicitAccount.PersonId != row.PersonId.Value)
            {
                return (null, AccessDeviationTypes.ManualReviewRequired, "La Cuenta indicada no pertenece a la Identidad declarada en la fila.");
            }
            if (explicitAccount.TechnicalPlatformId != target.TechnicalPlatformId)
            {
                return (null, AccessDeviationTypes.MissingRecipientAccount, "La Cuenta indicada no pertenece a la Plataforma Técnica del objetivo.");
            }
            if (recipientTargetsByAccount.GetValueOrDefault(explicitAccount.Id)?.Contains((target.BusinessApplicationId, target.ConnectorId)) != true)
            {
                return (null, AccessDeviationTypes.MissingRecipientAccount, "La Cuenta indicada no es la receptora activa para la vinculación Aplicación-Conector del objetivo.");
            }
            return (explicitAccount, null, null);
        }

        if (!row.PersonId.HasValue)
        {
            return (null, AccessDeviationTypes.MissingRecipientAccount, "La fila no indica Identidad ni Cuenta destinataria.");
        }
        var platformCandidates = accounts.Values.Where(x =>
                x.PersonId == row.PersonId.Value
                && x.TechnicalPlatformId == target.TechnicalPlatformId
                && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
            .OrderBy(x => x.Id)
            .ToArray();
        var applicationCandidates = platformCandidates.Where(x =>
                recipientTargetsByAccount.GetValueOrDefault(x.Id)?.Contains((target.BusinessApplicationId, target.ConnectorId)) == true)
            .ToArray();
        if (applicationCandidates.Length == 0)
        {
            return (null, AccessDeviationTypes.MissingRecipientAccount,
                platformCandidates.Length == 0
                    ? "La Identidad no tiene una Cuenta activa en la Plataforma Técnica del objetivo."
                    : "La Identidad tiene Cuenta en la Plataforma, pero ninguna es receptora activa para la vinculación Aplicación-Conector del objetivo.");
        }
        return applicationCandidates.Length switch
        {
            1 => (applicationCandidates[0], null, null),
            _ => (null, AccessDeviationTypes.AmbiguousRecipientAccount,
                $"La Identidad tiene {applicationCandidates.Length} Cuentas compatibles; debe seleccionarse una Cuenta destinataria de forma gobernada.")
        };
    }

    private Observation Observe(
        long accountId,
        TargetDescriptor target,
        IReadOnlyDictionary<(long AccountId, long RoleId), AccountTechnicalRoleAssignment> roleAssignments,
        IReadOnlyDictionary<(long AccountId, long PermissionId), AccountTechnicalPermissionAssignment> permissionAssignments,
        IReadOnlyDictionary<(long AccountId, long PermissionId), long> detectedPermissionIds,
        ConnectorRun? evidenceRun
    )
    {
        if (_sapEvidence is not null) return ObserveSap(accountId, target.Kind, target.Id);
        if (target.Kind == TechnicalRoleResolvedKinds.TechnicalRole)
        {
            roleAssignments.TryGetValue((accountId, target.Id), out var assignment);
            return ObserveState(
                assignment?.ObservedState,
                assignment?.LastObservedAt,
                assignment?.EvidenceReference,
                null,
                evidenceRun);
        }
        permissionAssignments.TryGetValue((accountId, target.Id), out var permissionAssignment);
        return ObserveState(
            permissionAssignment?.ObservedState,
            permissionAssignment?.LastObservedAt,
            permissionAssignment?.EvidenceReference,
            DetectedPermissionId(detectedPermissionIds, accountId, target.Id),
            evidenceRun);
    }

    private static long? DetectedPermissionId(
        IReadOnlyDictionary<(long AccountId, long PermissionId), long> detectedPermissionIds,
        long accountId,
        long permissionId
    )
    {
        return detectedPermissionIds.TryGetValue((accountId, permissionId), out var id) ? id : null;
    }

    private static Observation ObserveState(
        string? observedState,
        DateTimeOffset? lastObservedAt,
        string? evidenceReference,
        long? detectedTechnicalAccessId,
        ConnectorRun? evidenceRun
    )
    {
        if (evidenceRun is not null && (!lastObservedAt.HasValue || lastObservedAt.Value < evidenceRun.StartedAt))
        {
            return new Observation(true, false, detectedTechnicalAccessId,
                $"La captura completa {evidenceRun.RunNumber} no observó el objetivo.");
        }
        if (observedState == TechnicalAccessAssignmentStates.Present)
        {
            return new Observation(true, true, detectedTechnicalAccessId,
                string.IsNullOrWhiteSpace(evidenceReference) ? "La plataforma informó presencia directa." : evidenceReference);
        }
        if (observedState == TechnicalAccessAssignmentStates.Absent && lastObservedAt.HasValue)
        {
            return new Observation(true, false, detectedTechnicalAccessId,
                string.IsNullOrWhiteSpace(evidenceReference) ? "La plataforma informó ausencia directa." : evidenceReference);
        }
        if (evidenceRun is not null)
        {
            return new Observation(true, false, detectedTechnicalAccessId,
                $"La captura completa {evidenceRun.RunNumber} no observó el objetivo.");
        }
        return new Observation(false, false, detectedTechnicalAccessId,
            "No existe una observación suficiente para afirmar presencia o ausencia.");
    }

    private static Evaluation EvaluateExpectedTarget(
        MatrixExpectation expectation,
        bool isRequired,
        bool allowed,
        bool isForbidden,
        Observation observation,
        IReadOnlyList<string> sources
    )
    {
        var sourceDetails = string.Join(" ", sources);
        if (!observation.HasEvidence)
        {
            return ForTarget(
                expectation.MatrixRow.Id,
                observation.DetectedTechnicalAccessId,
                expectation.Account,
                expectation.Target,
                "NotEvaluable",
                expectation.Target.Severity,
                $"No se pudo evaluar {expectation.Target.Name}. {observation.Details} {sourceDetails}",
                AccessDeviationTypes.ManualReviewRequired,
                "Obtener evidencia de Query completa para el objetivo físico y volver a conciliar.",
                "NO-EVIDENCE");
        }
        if (isRequired && !observation.IsPresent)
        {
            return ForTarget(
                expectation.MatrixRow.Id,
                observation.DetectedTechnicalAccessId,
                expectation.Account,
                expectation.Target,
                "MissingRequiredAccess",
                expectation.Target.Severity,
                $"Falta el objetivo físico requerido {expectation.Target.Name}. {observation.Details} {sourceDetails}",
                AccessDeviationTypes.MissingRequiredAccess,
                "Crear una asignación gobernada del objetivo físico requerido y verificar su postcondición.",
                "MISSING");
        }
        if (isForbidden && observation.IsPresent)
        {
            return ForTarget(
                expectation.MatrixRow.Id,
                observation.DetectedTechnicalAccessId,
                expectation.Account,
                expectation.Target,
                "UnauthorizedAccess",
                expectation.Target.Severity,
                $"La Cuenta posee el objetivo físico prohibido {expectation.Target.Name}. {observation.Details} {sourceDetails}",
                AccessDeviationTypes.UnauthorizedAccess,
                "Revisar sus fuentes vigentes y revocar la causa física sólo cuando no quede otra justificación activa.",
                "FORBIDDEN");
        }
        var optional = allowed && !isRequired && !isForbidden ? " El acceso es permitido pero opcional." : string.Empty;
        return ForTarget(
            expectation.MatrixRow.Id,
            observation.DetectedTechnicalAccessId,
            expectation.Account,
            expectation.Target,
            "Match",
            "Low",
            $"El objetivo físico {expectation.Target.Name} coincide con la Matriz.{optional} {observation.Details} {sourceDetails}",
            null,
            string.Empty,
            "MATCH");
    }

    private Evaluation EvaluateAssignment(
        Account account,
        TargetDescriptor target,
        string desiredState,
        string observedState,
        DateTimeOffset? lastObservedAt,
        string evidenceReference,
        long? detectedTechnicalAccessId,
        ConnectorRun? evidenceRun
    )
    {
        var observation = _sapEvidence is not null ? ObserveSap(account.Id, target.Kind, target.Id) : ObserveState(
            observedState,
            lastObservedAt,
            evidenceReference,
            detectedTechnicalAccessId,
            evidenceRun);
        detectedTechnicalAccessId = observation.DetectedTechnicalAccessId;
        if (!observation.HasEvidence)
        {
            return ForTarget(
                null,
                detectedTechnicalAccessId,
                account,
                target,
                "NotEvaluable",
                target.Severity,
                $"No se pudo comparar el estado deseado y observado de {target.Name}. {observation.Details}",
                AccessDeviationTypes.ManualReviewRequired,
                "Ejecutar Query con cobertura suficiente y volver a conciliar.",
                "NO-EVIDENCE");
        }
        var desiredPresent = desiredState == TechnicalAccessAssignmentStates.Present;
        if (desiredPresent && !observation.IsPresent)
        {
            return ForTarget(
                null,
                detectedTechnicalAccessId,
                account,
                target,
                "MissingRequiredAccess",
                target.Severity,
                $"El estado deseado de {target.Name} es Presente y la plataforma informó Ausente. {observation.Details}",
                AccessDeviationTypes.MissingRequiredAccess,
                "Asignar el objetivo físico mediante una tarea gobernada y verificar la postcondición.",
                "MISSING");
        }
        if (!desiredPresent && observation.IsPresent)
        {
            return ForTarget(
                null,
                detectedTechnicalAccessId,
                account,
                target,
                "UnauthorizedAccess",
                target.Severity,
                $"El estado deseado de {target.Name} es Ausente y la plataforma informó Presente. {observation.Details}",
                AccessDeviationTypes.UnauthorizedAccess,
                "Revisar las fuentes vigentes y revocar el objetivo físico sólo si no queda otra justificación activa.",
                "EXCESS");
        }
        return ForTarget(
            null,
            detectedTechnicalAccessId,
            account,
            target,
            "Match",
            "Low",
            $"El estado deseado y observado de {target.Name} coincide. {observation.Details}",
            null,
            string.Empty,
            "MATCH");
    }

    private static Evaluation UnexpectedObservedTarget(
        Account account,
        TargetDescriptor target,
        string evidenceReference,
        long? detectedTechnicalAccessId
    )
    {
        return ForTarget(
            null,
            detectedTechnicalAccessId,
            account,
            target,
            "UnauthorizedAccess",
            target.Severity,
            $"La Cuenta posee {target.Name}, pero ninguna fila de la Matriz lo permite dentro del alcance comparado. {evidenceReference}",
            AccessDeviationTypes.UnauthorizedAccess,
            "Revisar las fuentes vigentes y revocar el objetivo físico, o incorporar una autorización mediante un cambio gobernado de la Matriz.",
            "UNEXPECTED");
    }

    private static Evaluation ForTarget(
        long? matrixRowId,
        long? detectedTechnicalAccessId,
        Account account,
        TargetDescriptor target,
        string resultType,
        string severity,
        string details,
        string? deviationType,
        string recommendedAction,
        string discriminator
    )
    {
        return new(
            matrixRowId,
            detectedTechnicalAccessId,
            account.PersonId,
            account.Id,
            target.TechnicalPlatformId,
            target.BusinessApplicationId,
            target.Kind,
            target.Id,
            target.Name,
            resultType,
            severity,
            details.Trim(),
            deviationType,
            recommendedAction,
            $"{account.Id}:{target.Kind}:{target.Id}:{discriminator}");
    }

    private static Evaluation ConfigurationIssue(
        SecurityMatrixRow row,
        TargetDescriptor? target,
        string issue,
        Account? account = null
    )
    {
        return new(
            row.Id,
            null,
            account?.PersonId ?? row.PersonId,
            account?.Id ?? row.AccountId,
            target?.TechnicalPlatformId ?? row.TechnicalPlatformId,
            target?.BusinessApplicationId ?? row.BusinessApplicationId,
            target?.Kind,
            target?.Id,
            target?.Name ?? "Fila de Matriz",
            "ConfigurationConflict",
            "High",
            $"La fila {row.RowNumber} de la Matriz no puede evaluarse: {issue}",
            AccessDeviationTypes.MatrixMismatch,
            "Corregir la definición esperada mediante un cambio gobernado de la Matriz y volver a conciliar.",
            $"ROW:{row.Id}:CONFIG");
    }

    private static Evaluation RecipientIssue(
        SecurityMatrixRow row,
        TargetDescriptor target,
        string issueType,
        string issue
    )
    {
        return new(
            row.Id,
            null,
            row.PersonId,
            row.AccountId,
            target.TechnicalPlatformId,
            target.BusinessApplicationId,
            target.Kind,
            target.Id,
            target.Name,
            "NotEvaluable",
            "High",
            $"No se pudo seleccionar la Cuenta destinataria para {target.Name}: {issue}",
            issueType,
            issueType == AccessDeviationTypes.AmbiguousRecipientAccount
                ? "Seleccionar y registrar una única Cuenta destinataria para la Aplicación y Plataforma Técnica."
                : "Crear o vincular una Cuenta compatible antes de asignar o conciliar el acceso.",
            $"ROW:{row.Id}:RECIPIENT:{target.Kind}:{target.Id}");
    }

    private static TargetDescriptor? DescribeRole(
        TechnicalRole role,
        Catalog catalog
    )
    {
        return TechnicalRoleMaterializationModes.Normalize(role.MaterializationMode)
            != TechnicalRoleMaterializationModes.PlatformEntitlement
           || !role.TechnicalAccessResourceId.HasValue
           || role.BusinessApplicationId is not long applicationId
           || role.ConnectorId is not long connectorId
           || !catalog.Connectors.TryGetValue(connectorId, out var connector)
           || connector.TechnicalConnectionId <= 0
            ? null
            : new TargetDescriptor(
                TechnicalRoleResolvedKinds.TechnicalRole,
                role.Id,
                connector.TechnicalConnection.TechnicalPlatformId,
                applicationId,
                connectorId,
                role.Code,
                role.Name,
                NormalizeSeverity(role.Criticality));
    }

    private static TargetDescriptor? DescribePermission(
        TechnicalPermission permission,
        Catalog catalog
    )
    {
        if (!catalog.Resources.TryGetValue(permission.TechnicalAccessResourceId, out var resource)
            || !catalog.Connectors.TryGetValue(permission.ConnectorId, out var connector)
            || connector.TechnicalConnectionId <= 0
            || resource.TechnicalConnectionId != connector.TechnicalConnectionId)
        {
            return null;
        }
        return new TargetDescriptor(
            TechnicalRoleResolvedKinds.TechnicalPermission,
            permission.Id,
            connector.TechnicalConnection.TechnicalPlatformId,
            permission.BusinessApplicationId,
            permission.ConnectorId,
            permission.Code,
            permission.Name,
            NormalizeSeverity(permission.Criticality));
    }

    private async Task<List<Evaluation>> BuildUnmappedEvidenceEvaluationsAsync(
        ConnectorRun connectorRun,
        Connector connector,
        CancellationToken cancellationToken
    )
    {
        var evaluations = new List<Evaluation>();
        var accesses = await _db.DetectedTechnicalAccesses.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.ConnectorRunId == connectorRun.Id
                        && !x.TechnicalRoleId.HasValue
                        && !x.TechnicalPermissionId.HasValue)
            .ToListAsync(cancellationToken);
        evaluations.AddRange(accesses.Select(access => new Evaluation(
            null,
            access.Id,
            access.PersonId,
            access.AccountId,
            access.TechnicalPlatformId ?? connector.TechnicalConnection.TechnicalPlatformId,
            access.BusinessApplicationId,
            null,
            null,
            access.TechnicalAccessName,
            "UnknownExternalAccess",
            "Medium",
            $"El Conector informó el acceso externo {access.TechnicalAccessCode}, pero no existe una correlación con un objetivo técnico gobernado.",
            AccessDeviationTypes.UnknownExternalAccess,
            "Correlacionar el acceso externo o crear el objetivo técnico mediante un cambio gobernado del modelo.",
            UnmappedAccessDiscriminator(access))));
        return evaluations;
    }

    private static string UnmappedAccessDiscriminator(DetectedTechnicalAccess access)
    {
        var unscoped = $"UNMAPPED-ACCESS:{access.AccountId}:{access.ExternalTechnicalAccessId}";
        if (access.Source is not ("SQLUnmapped" or "SQLAmbiguous")) return unscoped;

        // La captura conserva el ámbito externo aun cuando no puede asociar el acceso al catálogo.
        try
        {
            var observation = JsonSerializer.Deserialize<ExternalSqlAccessObservation>(access.RawJson);
            if (observation is null || string.IsNullOrWhiteSpace(observation.ExternalScope)) return unscoped;
            return "UNMAPPED-SCOPED-SQL:" + JsonSerializer.Serialize(new[]
            {
                access.AccountId?.ToString(System.Globalization.CultureInfo.InvariantCulture),
                observation.ExternalReferenceType?.ToUpperInvariant(),
                SqlCustomAccessIdentity.Normalize(observation.ExternalScope).ToUpperInvariant(),
                SqlCustomAccessIdentity.Normalize(observation.AccessCode).ToUpperInvariant()
            });
        }
        catch (JsonException)
        {
            return unscoped;
        }
    }

    private async Task<int> SynchronizeDeviationsAsync(
        AccessReconciliationRun reconciliationRun,
        string scopeKey,
        IReadOnlyList<Evaluation> evaluations,
        bool canCloseResolved,
        DateTimeOffset now,
        DateTimeOffset? captureStartedAt,
        IReadOnlyDictionary<(long AccountId, string Kind, long TargetId), DateTimeOffset?> observedDates,
        CancellationToken cancellationToken
    )
    {
        var prefix = $"REC-{Sha256Hasher.ComputeUpperHex(scopeKey)[..16]}-";
        var existing = await _db.AccessDeviations.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && x.DeviationNumber.StartsWith(prefix))
            .ToListAsync(cancellationToken);
        var existingByNumber = existing.ToDictionary(x => x.DeviationNumber, StringComparer.Ordinal);
        var candidates = evaluations.Where(x => x.DeviationType is not null).Select(evaluation =>
            (Evaluation: evaluation, IdentitySource: new AccessDeviation
            {
                DeviationType = evaluation.DeviationType!, PersonId = evaluation.PersonId, AccountId = evaluation.AccountId,
                BusinessApplicationId = evaluation.BusinessApplicationId, TechnicalPlatformId = evaluation.TechnicalPlatformId,
                TechnicalRoleId = evaluation.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole ? evaluation.TargetId : null,
                TechnicalPermissionId = evaluation.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission ? evaluation.TargetId : null
            })).ToArray();
        var identityResolver = await AccessDeviationIdentityResolver.LoadAsync(_db,
            existing.Concat(candidates.Select(x => x.IdentitySource)).ToArray(), [], cancellationToken);
        var caseIds = existing.Select(x => x.AccessDeviationCaseId).OfType<long>().Distinct().ToArray();
        var caseTargets = await _db.AccessDeviationCases.AsNoTracking().Where(x => caseIds.Contains(x.Id))
            .ToDictionaryAsync(x => x.Id, x => x.TargetKey, cancellationToken);
        var exceptionDeviationIds = (await _db.AccessPolicyExceptions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.Status == "Active"
                            && x.ExpiresAt > now
                            && x.AccessDeviationId.HasValue)
                .Select(x => x.AccessDeviationId!.Value)
                .ToListAsync(cancellationToken))
            .ToHashSet();
        var currentNumbers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in candidates)
        {
            var evaluation = candidate.Evaluation;
            var number = prefix + Sha256Hasher.ComputeUpperHex(
                $"{evaluation.StableDiscriminator}:{evaluation.DeviationType}:{identityResolver.Resolve(candidate.IdentitySource).TargetKey}")[..24];
            currentNumbers.Add(number);
            if (!existingByNumber.TryGetValue(number, out var deviation))
            {
                deviation = new AccessDeviation { DeviationNumber = number };
                existingByNumber[number] = deviation;
                existing.Add(deviation);
                _db.AccessDeviations.Add(deviation);
            }
            var hasActiveException = deviation.Id > 0 && exceptionDeviationIds.Contains(deviation.Id);
            deviation.IsDeleted = false;
            deviation.DeletedAt = null;
            deviation.AccessReconciliationRunId = reconciliationRun.Id;
            deviation.DeviationType = evaluation.DeviationType!;
            deviation.Status = hasActiveException
                ? AccessDeviationStatuses.AcceptedRisk
                : deviation.Status is AccessDeviationStatuses.InReview or AccessDeviationStatuses.PendingRemediation
                    ? deviation.Status
                    : AccessDeviationStatuses.Open;
            deviation.Severity = evaluation.Severity;
            deviation.PersonId = evaluation.PersonId;
            deviation.AccountId = evaluation.AccountId;
            deviation.TechnicalPlatformId = evaluation.TechnicalPlatformId;
            deviation.BusinessApplicationId = evaluation.BusinessApplicationId;
            deviation.TechnicalRoleId = evaluation.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                ? evaluation.TargetId
                : null;
            deviation.TechnicalPermissionId = evaluation.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission
                ? evaluation.TargetId
                : null;
            deviation.Description = evaluation.Details;
            deviation.RecommendedAction = evaluation.RecommendedAction;
            if (!hasActiveException && deviation.Status == AccessDeviationStatuses.Open)
            {
                deviation.ResolutionNotes = string.Empty;
            }
            deviation.UpdatedAt = now;
            deviation.SourceDetectedAt = now;
            deviation.SourceEvidenceAt = captureStartedAt ?? (evaluation.AccountId.HasValue && evaluation.TargetId.HasValue
                ? observedDates.GetValueOrDefault((evaluation.AccountId.Value, evaluation.TargetKind ?? "", evaluation.TargetId.Value)) : null)
                ?? DateTimeOffset.MinValue;
        }

        if (canCloseResolved)
        {
            var sapComparedTargets = _sapEvidence is null ? null : evaluations
                .Where(x => x.AccountId.HasValue && x.TargetId.HasValue
                    && x.ResultType is not ("NotEvaluable" or "ConfigurationConflict"))
                .Select(x => (x.AccountId, x.TargetKind, x.TargetId)).ToHashSet();
            foreach (var deviation in existing.Where(x =>
                         !currentNumbers.Contains(x.DeviationNumber)
                         && x.Status != AccessDeviationStatuses.Closed))
            {
                // SAP puede aportar sólo presencia o cobertura de algunas Cuentas. Cerrar únicamente
                // el destino que esta ejecución pudo comparar, nunca todo el alcance del Conector.
                if (sapComparedTargets is not null && !sapComparedTargets.Contains((deviation.AccountId,
                        deviation.TechnicalRoleId.HasValue ? "TechnicalRole" : "TechnicalPermission",
                        deviation.TechnicalRoleId ?? deviation.TechnicalPermissionId))) continue;
                // Otra definición física no permite cerrar ni reutilizar el registro anterior.
                if (deviation.AccessDeviationCaseId.HasValue
                    && caseTargets.TryGetValue(deviation.AccessDeviationCaseId.Value, out var target)
                    && identityResolver.Resolve(deviation).TargetKey != target) continue;
                deviation.Status = AccessDeviationStatuses.Closed;
                deviation.ResolutionNotes = _sapEvidence is null
                    ? "La última conciliación completa ya no confirmó el desvío."
                    : "La última conciliación SAP comprobó este destino y ya no confirmó el desvío.";
                deviation.UpdatedAt = now;
                deviation.AccessReconciliationRunId = reconciliationRun.Id;
                deviation.SourceEvidenceAt = captureStartedAt ?? (deviation.AccountId.HasValue
                    && (deviation.TechnicalRoleId ?? deviation.TechnicalPermissionId).HasValue
                    ? observedDates.GetValueOrDefault((deviation.AccountId.Value,
                        deviation.TechnicalRoleId.HasValue ? "TechnicalRole" : "TechnicalPermission",
                        (deviation.TechnicalRoleId ?? deviation.TechnicalPermissionId)!.Value)) : null) ?? DateTimeOffset.MinValue;
            }
        }
        return currentNumbers.Count;
    }

    private static string NormalizeSeverity(
        string? value
    )
    {
        var normalized = (value ?? string.Empty).Trim();
        if (normalized.Equals("Critical", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Crítico", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Critico", StringComparison.OrdinalIgnoreCase))
        {
            return "Critical";
        }
        if (normalized.Equals("High", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Alto", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Alta", StringComparison.OrdinalIgnoreCase))
        {
            return "High";
        }
        if (normalized.Equals("Low", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Bajo", StringComparison.OrdinalIgnoreCase)
            || normalized.Equals("Baja", StringComparison.OrdinalIgnoreCase))
        {
            return "Low";
        }
        return "Medium";
    }
}
