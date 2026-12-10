
using System.Data;
using System.Data.Common;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Access;
using SATAxis.Application.Certification;
using SATAxis.Application.Configuration;
using SATAxis.Application.Connectors;
using SATAxis.Application.Operations;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using TechnicalAccessRuntimeCommand = SATAxis.Infrastructure.Services.AccessImpactService.TechnicalAccessRuntimeCommand;

namespace SATAxis.Infrastructure.Services;

public sealed class SoDService : ISoDService
{
    private readonly SataxisDbContext _db;

    private sealed record PhysicalCause(
        string TargetKind,
        long TargetId,
        string Label
    );

    private sealed class EffectiveAccessEvidence(
        string accessKind,
        long accessId,
        long businessApplicationId,
        long technicalPlatformId,
        string label)
    {
        public string AccessKind { get; } = accessKind;
        public long AccessId { get; } = accessId;
        public long BusinessApplicationId { get; } = businessApplicationId;
        public long TechnicalPlatformId { get; } = technicalPlatformId;
        public string Label { get; } = label;
        public Dictionary<string, PhysicalCause> Causes { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Paths { get; } = new(StringComparer.Ordinal);
    }

    public SoDService(
        SataxisDbContext db
    )
    {
        _db = db;
    }

    public Task<SoDScanResultDto> RunScanAsync(
        RunSoDScanRequest request,
        CancellationToken cancellationToken = default
    )
        => _db.Database.IsRelational()
            ? SataxisEfTransaction.ExecuteAsync(_db, token => RunScanCoreAsync(request, token),
                cancellationToken, IsolationLevel.Serializable)
            : RunScanCoreAsync(request, cancellationToken);

    private async Task<SoDScanResultDto> RunScanCoreAsync(RunSoDScanRequest request, CancellationToken cancellationToken)
    {
        var technicalPlatformId = await PublicEntityIdResolver.ResolveIdAsync<TechnicalPlatform>(_db, request.TechnicalPlatformId, cancellationToken);
        var businessApplicationId = await PublicEntityIdResolver.ResolveIdAsync<BusinessApplication>(_db, request.BusinessApplicationId, cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var rules = await _db.SoDRules.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.Status == "Active"
                        && (!x.ValidFrom.HasValue || x.ValidFrom <= now)
                        && (!x.ValidTo.HasValue || x.ValidTo >= now)
                        && (!technicalPlatformId.HasValue || x.TechnicalPlatformId == technicalPlatformId.Value)
                        && (!businessApplicationId.HasValue || x.BusinessApplicationId == businessApplicationId.Value))
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);
        if (rules.Count == 0)
        {
            return new SoDScanResultDto(0, 0, 0);
        }

        var observedRoleRows = await (
            from assignment in _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            join role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                on assignment.TechnicalRoleId equals role.Id
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                on role.ConnectorId equals connector.Id
            join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                on assignment.AccountId equals account.Id
            where !assignment.IsDeleted && !role.IsDeleted && !connector.IsDeleted && !account.IsDeleted
                  && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                  && role.Status == "Active"
                  && role.MaterializationMode == TechnicalRoleMaterializationModes.PlatformEntitlement
                  && role.TechnicalAccessResourceId.HasValue
                  && connector.TechnicalConnectionId > 0
                  && (!technicalPlatformId.HasValue || connector.TechnicalConnection.TechnicalPlatformId == technicalPlatformId.Value)
                  && (!businessApplicationId.HasValue || role.BusinessApplicationId == businessApplicationId.Value)
            select new { assignment.AccountId, assignment.LastObservedAt, Role = role, TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId }).ToListAsync(cancellationToken);
        var observedPermissionRows = await (
            from assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            join permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                on assignment.TechnicalPermissionId equals permission.Id
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                on permission.ConnectorId equals connector.Id
            join account in _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                on assignment.AccountId equals account.Id
            where !assignment.IsDeleted && !permission.IsDeleted && !connector.IsDeleted && !account.IsDeleted
                  && assignment.ObservedState == TechnicalAccessAssignmentStates.Present
                  && permission.Status == "Active"
                  && connector.Status == "Active"
                  && connector.TechnicalConnectionId > 0
                  && (!technicalPlatformId.HasValue || connector.TechnicalConnection.TechnicalPlatformId == technicalPlatformId.Value)
                  && (!businessApplicationId.HasValue || permission.BusinessApplicationId == businessApplicationId.Value)
            select new
            {
                assignment.AccountId,
                assignment.LastObservedAt,
                Permission = permission,
                TechnicalPlatformId = connector.TechnicalConnection.TechnicalPlatformId
            }).ToListAsync(cancellationToken);

        var accountIds = observedRoleRows.Select(x => x.AccountId)
            .Concat(observedPermissionRows.Select(x => x.AccountId))
            .Distinct()
            .ToArray();
        var observedDates = observedRoleRows.ToDictionary(x => (x.AccountId, Kind: "TechnicalRole", TargetId: x.Role.Id), x => x.LastObservedAt)
            .Concat(observedPermissionRows.Select(x => new KeyValuePair<(long, string, long), DateTimeOffset?>((x.AccountId, "TechnicalPermission", x.Permission.Id), x.LastObservedAt)))
            .ToDictionary(x => x.Key, x => x.Value);
        var accounts = accountIds.Length == 0
            ? new Dictionary<long, Account>()
            : await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && accountIds.Contains(x.Id))
                .ToDictionaryAsync(x => x.Id, cancellationToken);
        var roleCatalog = await (
                from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on role.ConnectorId equals connector.Id
                where !role.IsDeleted && !connector.IsDeleted
                      && role.Status == "Active"
                      && connector.TechnicalConnectionId > 0
                      && (!technicalPlatformId.HasValue || connector.TechnicalConnection.TechnicalPlatformId == technicalPlatformId.Value)
                      && (!businessApplicationId.HasValue || role.BusinessApplicationId == businessApplicationId.Value)
                orderby role.Id
                select role)
            .ToListAsync(cancellationToken);
        var roleIds = roleCatalog.Select(x => x.Id).ToArray();
        var rolePermissions = roleIds.Length == 0
            ? new List<TechnicalRolePermission>()
            : await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => roleIds.Contains(x.TechnicalRoleId))
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken);
        var mappedPermissionIds = rolePermissions.Select(x => x.TechnicalPermissionId)
            .Concat(observedPermissionRows.Select(x => x.Permission.Id))
            .Distinct()
            .ToArray();
        var permissionCatalog = mappedPermissionIds.Length == 0
            ? new List<TechnicalPermission>()
            : await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && x.Status == "Active" && mappedPermissionIds.Contains(x.Id))
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken);
        var roleRelations = roleIds.Length == 0
            ? new List<TechnicalRoleComposition>()
            : await _db.TechnicalRoleCompositions.AsNoTracking().IgnoreQueryFilters()
                .Where(x => roleIds.Contains(x.ReceivingTechnicalRoleId)
                            && roleIds.Contains(x.ContributingTechnicalRoleId))
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken);
        var roleOperations = roleIds.Length == 0
            ? new List<TechnicalRoleOperation>()
            : await _db.TechnicalRoleOperations.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted
                            && x.Status == "Active"
                            && x.OperationType == TechnicalPermissionOperationTypes.Query
                            && roleIds.Contains(x.TechnicalRoleId))
                .OrderBy(x => x.Id)
                .ToListAsync(cancellationToken);

        var rolesById = roleCatalog.ToDictionary(x => x.Id);
        var permissionsById = permissionCatalog.ToDictionary(x => x.Id);
        var evidenceByAccount = accountIds.ToDictionary(
            x => x,
            _ => new Dictionary<(string Kind, long Id), EffectiveAccessEvidence>());
        foreach (var row in observedPermissionRows)
        {
            AddEvidence(
                evidenceByAccount[row.AccountId],
                TechnicalRoleResolvedKinds.TechnicalPermission,
                row.Permission.Id,
                row.Permission.BusinessApplicationId,
                row.TechnicalPlatformId,
                row.Permission.Name,
                new PhysicalCause(
                    TechnicalRoleResolvedKinds.TechnicalPermission,
                    row.Permission.Id,
                    row.Permission.Name),
                $"Permiso Técnico directo: {row.Permission.Name}");
        }

        var resolver = new TechnicalRoleExecutionResolver();
        foreach (var accountGroup in observedRoleRows.GroupBy(x => x.AccountId))
        {
            foreach (var scopeGroup in accountGroup.GroupBy(x => new
                     {
                         x.Role.BusinessApplicationId,
                         x.Role.ConnectorId,
                         x.TechnicalPlatformId
                     }))
            {
                var requestedRoleIds = scopeGroup.Select(x => x.Role.Id).Distinct().OrderBy(x => x).ToArray();
                var graph = await new TechnicalRoleGraphResolutionService(_db).LoadGraphAsync(
                    requestedRoleIds, role => !role.IsDeleted && (role.Status == "Active" || role.Status == "Activo" || role.Status == ""), cancellationToken);
                var scopedRoleIds = graph.Roles.Select(x => x.Id).ToHashSet();
                foreach (var role in graph.Roles) rolesById[role.Id] = role;
                foreach (var permission in graph.Permissions) permissionsById[permission.Id] = permission;
                var scopedOperations = roleOperations.Where(x => scopedRoleIds.Contains(x.TechnicalRoleId)).ToArray();
                var resolution = resolver.Resolve(
                    requestedRoleIds,
                    TechnicalPermissionOperationTypes.Query,
                    graph.Roles,
                    graph.Permissions,
                    graph.Links,
                    graph.Relations,
                    scopedOperations);
                var relationsByReceivingRole = graph.Relations
                    .GroupBy(x => x.ReceivingTechnicalRoleId)
                    .ToDictionary(x => x.Key, x => x.OrderBy(y => y.ContributingTechnicalRoleId).ToArray());
                foreach (var requestedRoleId in requestedRoleIds)
                {
                    AddEffectiveRoleClosure(
                        requestedRoleId,
                        requestedRoleId,
                        scopeGroup.Key.BusinessApplicationId ?? throw new InvalidOperationException("El Rol Técnico observado requiere Aplicación."),
                        scopeGroup.Key.TechnicalPlatformId,
                        [],
                        new HashSet<long>(),
                        relationsByReceivingRole,
                        rolesById,
                        evidenceByAccount[accountGroup.Key]);
                }

                foreach (var capability in resolution.EffectiveCapabilities)
                {
                    if (!permissionsById.TryGetValue(capability.TechnicalPermissionId, out var permission))
                    {
                        continue;
                    }
                    foreach (var path in capability.Paths.Where(x => x.Count > 0))
                    {
                        var requestedRoleId = path[0].TechnicalRoleId;
                        if (!rolesById.TryGetValue(requestedRoleId, out var requestedRole))
                        {
                            continue;
                        }
                        AddEvidence(
                            evidenceByAccount[accountGroup.Key],
                            TechnicalRoleResolvedKinds.TechnicalPermission,
                            permission.Id,
                            permission.BusinessApplicationId,
                            scopeGroup.Key.TechnicalPlatformId,
                            permission.Name,
                            new PhysicalCause(
                                TechnicalRoleResolvedKinds.TechnicalRole,
                                requestedRoleId,
                                requestedRole.Name),
                            $"{FormatRolePath(path, rolesById)} -> Permiso Técnico: {permission.Name}");
                    }
                }
            }
        }

        var ruleIds = rules.Select(x => x.Id).ToArray();
        var existingViolations = await _db.SoDViolations.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && ruleIds.Contains(x.SoDRuleId))
            .OrderByDescending(x => x.DetectedAt)
            .ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);
        var sodDeviations = await _db.AccessDeviations.IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.DeviationType == AccessDeviationTypes.SoDViolation
                        && (!technicalPlatformId.HasValue || x.TechnicalPlatformId == technicalPlatformId.Value)
                        && (!businessApplicationId.HasValue || x.BusinessApplicationId == businessApplicationId.Value))
            .ToListAsync(cancellationToken);
        var deviationsById = sodDeviations.ToDictionary(x => x.Id);
        var deviationsByNumber = sodDeviations.ToDictionary(x => x.DeviationNumber, StringComparer.Ordinal);
        var activeExceptionDeviationIds = await _db.AccessPolicyExceptions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted
                        && x.AccessDeviationId.HasValue
                        && x.Status == "Active"
                        && x.ExpiresAt > now)
            .Select(x => x.AccessDeviationId!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);
        var exceptionDeviationIds = activeExceptionDeviationIds.ToHashSet();
        var selectedExisting = existingViolations
            .Where(x => x.AccountId.HasValue)
            .GroupBy(x => (x.SoDRuleId, AccountId: x.AccountId!.Value))
            .ToDictionary(x => x.Key, x => x.First());
        foreach (var duplicate in existingViolations
                     .Where(x => x.AccountId.HasValue)
                     .GroupBy(x => (x.SoDRuleId, AccountId: x.AccountId!.Value))
                     .SelectMany(x => x.Skip(1)))
        {
            duplicate.Status = AccessDeviationStatuses.Closed;
            duplicate.UpdatedAt = now;
        }

        var currentConflicts = new HashSet<(long RuleId, long AccountId)>();
        var pendingLinks = new List<(SoDViolation Violation, AccessDeviation Deviation, bool IsNewViolation)>();
        var violationsCreated = 0;
        var deviationsCreated = 0;
        foreach (var rule in rules)
        {
            foreach (var accountEvidence in evidenceByAccount)
            {
                if (!accounts.TryGetValue(accountEvidence.Key, out var account))
                {
                    continue;
                }
                if (rule.TechnicalPlatformId.HasValue
                    && rule.TechnicalPlatformId.Value != account.TechnicalPlatformId)
                {
                    continue;
                }
                if (!SoDRuleConflictMatcher.TryMatch(
                        rule,
                        accountEvidence.Value,
                        evidence => evidence.BusinessApplicationId,
                        evidence => evidence.TechnicalPlatformId,
                        out var firstEvidence,
                        out var secondEvidence))
                {
                    continue;
                }

                var key = (rule.Id, account.Id);
                currentConflicts.Add(key);
                var isNewViolation = !selectedExisting.TryGetValue(key, out var violation);
                if (isNewViolation)
                {
                    violation = new SoDViolation
                    {
                        SoDRuleId = rule.Id,
                        AccountId = account.Id,
                        DetectedAt = now
                    };
                    violationsCreated++;
                }
                else if (violation!.Status == AccessDeviationStatuses.Closed)
                {
                    violation.DetectedAt = now;
                }

                var deviationNumber = $"SOD-{rule.Id}-{account.Id}";
                AccessDeviation? deviation = null;
                if (violation!.AccessDeviationId.HasValue)
                {
                    deviationsById.TryGetValue(violation.AccessDeviationId.Value, out deviation);
                }
                if (deviation is null)
                {
                    deviationsByNumber.TryGetValue(deviationNumber, out deviation);
                }
                if (deviation is null)
                {
                    deviation = new AccessDeviation
                    {
                        DeviationNumber = deviationNumber,
                        DeviationType = AccessDeviationTypes.SoDViolation
                    };
                    deviationsByNumber[deviationNumber] = deviation;
                    _db.AccessDeviations.Add(deviation);
                    deviationsCreated++;
                }

                var hasActiveException = deviation.Id > 0 && exceptionDeviationIds.Contains(deviation.Id);
                var causes = firstEvidence.Causes.Values
                    .Concat(secondEvidence.Causes.Values)
                    .DistinctBy(x => (x.TargetKind, x.TargetId))
                    .OrderBy(x => x.TargetKind)
                    .ThenBy(x => x.TargetId)
                    .ToArray();
                var singleCause = causes.Length == 1 ? causes[0] : null;
                var details = BuildViolationDetails(account, rule, firstEvidence, secondEvidence, causes);
                var applicationIds = new[]
                    {
                        firstEvidence.BusinessApplicationId,
                        secondEvidence.BusinessApplicationId
                    }
                    .Distinct()
                    .ToArray();

                violation.PersonId = account.PersonId;
                violation.AccountId = account.Id;
                violation.TechnicalPlatformId = rule.TechnicalPlatformId ?? account.TechnicalPlatformId;
                violation.BusinessApplicationId = rule.BusinessApplicationId
                                                  ?? (applicationIds.Length == 1 ? applicationIds[0] : null);
                violation.Severity = rule.Severity;
                violation.Details = details;
                violation.Status = hasActiveException
                    ? AccessDeviationStatuses.AcceptedRisk
                    : violation.Status is AccessDeviationStatuses.InReview or AccessDeviationStatuses.PendingRemediation
                        ? violation.Status
                        : AccessDeviationStatuses.Open;
                violation.UpdatedAt = now;

                deviation.IsDeleted = false;
                deviation.DeletedAt = null;
                deviation.DeviationType = AccessDeviationTypes.SoDViolation;
                deviation.PersonId = account.PersonId;
                deviation.AccountId = account.Id;
                deviation.TechnicalPlatformId = violation.TechnicalPlatformId;
                deviation.BusinessApplicationId = violation.BusinessApplicationId;
                deviation.TechnicalRoleId = singleCause?.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                    ? singleCause.TargetId
                    : null;
                deviation.TechnicalPermissionId = singleCause?.TargetKind == TechnicalRoleResolvedKinds.TechnicalPermission
                    ? singleCause.TargetId
                    : null;
                deviation.Severity = rule.Severity;
                deviation.Description = details;
                deviation.RecommendedAction = singleCause is null
                    ? "Elegir mediante una decisión gobernada cuál de los objetivos físicos causales debe revocarse o registrar una excepción aprobada."
                    : singleCause.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole
                        ? $"Revisar y, si corresponde, revocar el Rol Técnico físico {singleCause.Label}; no crear revocaciones directas para sus capacidades derivadas."
                        : $"Revisar y, si corresponde, revocar el Permiso Técnico directo {singleCause.Label} o registrar una excepción aprobada.";
                deviation.Status = hasActiveException
                    ? AccessDeviationStatuses.AcceptedRisk
                    : deviation.Status is AccessDeviationStatuses.InReview or AccessDeviationStatuses.PendingRemediation
                        ? deviation.Status
                        : AccessDeviationStatuses.Open;
                if (!hasActiveException && deviation.Status == AccessDeviationStatuses.Open)
                {
                    deviation.ResolutionNotes = string.Empty;
                }
                deviation.UpdatedAt = now;
                deviation.SourceDetectedAt = now;
                var causeDates = causes.Select(cause => observedDates.GetValueOrDefault((account.Id, cause.TargetKind, cause.TargetId))).ToArray();
                deviation.SourceEvidenceAt = causeDates.Length > 0 && causeDates.All(x => x.HasValue)
                    ? causeDates.Min() : DateTimeOffset.MinValue;
                pendingLinks.Add((violation, deviation, isNewViolation));
            }
        }

        foreach (var existing in selectedExisting)
        {
            if (currentConflicts.Contains(existing.Key))
            {
                continue;
            }
            var violation = existing.Value;
            violation.Status = AccessDeviationStatuses.Closed;
            violation.UpdatedAt = now;
            if (violation.AccessDeviationId.HasValue
                && deviationsById.TryGetValue(violation.AccessDeviationId.Value, out var deviation))
            {
                deviation.Status = AccessDeviationStatuses.Closed;
                deviation.ResolutionNotes = "La combinación de capacidades incompatibles ya no fue observada en la Cuenta.";
                deviation.UpdatedAt = now;
            }
        }

        await SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await _db.SaveChangesAsync(ct);
            foreach (var link in pendingLinks)
            {
                link.Violation.AccessDeviationId = link.Deviation.Id;
                if (link.IsNewViolation)
                {
                    _db.SoDViolations.Add(link.Violation);
                }
            }
            await _db.SaveChangesAsync(ct);
        }, cancellationToken);
        return new SoDScanResultDto(rules.Count, violationsCreated, deviationsCreated);
    }

    private static void AddEvidence(
        IDictionary<(string Kind, long Id), EffectiveAccessEvidence> evidence,
        string accessKind,
        long accessId,
        long businessApplicationId,
        long technicalPlatformId,
        string label,
        PhysicalCause cause,
        string path
    )
    {
        var key = (accessKind, accessId);
        if (!evidence.TryGetValue(key, out var item))
        {
            item = new EffectiveAccessEvidence(
                accessKind,
                accessId,
                businessApplicationId,
                technicalPlatformId,
                label);
            evidence.Add(key, item);
        }
        item.Causes[$"{cause.TargetKind}:{cause.TargetId}"] = cause;
        item.Paths.Add(path);
    }

    private static void AddEffectiveRoleClosure(
        long requestedRoleId,
        long currentRoleId,
        long businessApplicationId,
        long technicalPlatformId,
        IReadOnlyList<TechnicalRoleResolutionStep> path,
        HashSet<long> stack,
        IReadOnlyDictionary<long, TechnicalRoleComposition[]> relationsByReceivingRole,
        IReadOnlyDictionary<long, TechnicalRole> rolesById,
        IDictionary<(string Kind, long Id), EffectiveAccessEvidence> evidence
    )
    {
        if (!stack.Add(currentRoleId))
        {
            throw new InvalidOperationException(
                $"Se detectó un ciclo al calcular los Roles Técnicos efectivos desde el Rol {requestedRoleId}.");
        }
        if (!rolesById.TryGetValue(currentRoleId, out var currentRole))
        {
            throw new InvalidOperationException($"El Rol Técnico {currentRoleId} no está disponible para evaluar SoD.");
        }
        var currentPath = path.Append(new TechnicalRoleResolutionStep(currentRoleId, null)).ToArray();
        var requestedRole = rolesById[requestedRoleId];
        AddEvidence(
            evidence,
            TechnicalRoleResolvedKinds.TechnicalRole,
            currentRoleId,
            businessApplicationId,
            technicalPlatformId,
            currentRole.Name,
            new PhysicalCause(
                TechnicalRoleResolvedKinds.TechnicalRole,
                requestedRoleId,
                requestedRole.Name),
            FormatRolePath(currentPath, rolesById));

        if (relationsByReceivingRole.TryGetValue(currentRoleId, out var relations))
        {
            foreach (var relation in relations)
            {
                var relationPath = currentPath.ToArray();
                relationPath[^1] = relationPath[^1] with
                {
                    RelationKindToNext = "Contains"
                };
                AddEffectiveRoleClosure(
                    requestedRoleId,
                    relation.ContributingTechnicalRoleId,
                    businessApplicationId,
                    technicalPlatformId,
                    relationPath,
                    stack,
                    relationsByReceivingRole,
                    rolesById,
                    evidence);
            }
        }
        stack.Remove(currentRoleId);
    }

    private static string FormatRolePath(
        IReadOnlyList<TechnicalRoleResolutionStep> path,
        IReadOnlyDictionary<long, TechnicalRole> rolesById
    )
    {
        var result = new StringBuilder();
        foreach (var step in path)
        {
            if (result.Length > 0)
            {
                result.Append(" -> ");
            }
            result.Append(rolesById.TryGetValue(step.TechnicalRoleId, out var role)
                ? $"Rol Técnico: {role.Name}"
                : $"Rol Técnico {step.TechnicalRoleId}");
            if (!string.IsNullOrWhiteSpace(step.RelationKindToNext))
            {
                result.Append($" [{step.RelationKindToNext}]");
            }
        }
        return result.ToString();
    }

    private static string BuildViolationDetails(
        Account account,
        SoDRule rule,
        EffectiveAccessEvidence first,
        EffectiveAccessEvidence second,
        IReadOnlyList<PhysicalCause> causes
    )
    {
        static string Describe(
            EffectiveAccessEvidence evidence
        )
        {
            var paths = string.Join(" | ", evidence.Paths.OrderBy(x => x, StringComparer.Ordinal));
            var origins = string.Join(", ", evidence.Causes.Values
                .OrderBy(x => x.TargetKind)
                .ThenBy(x => x.Label, StringComparer.OrdinalIgnoreCase)
                .Select(x => $"{(x.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole ? "Rol Técnico" : "Permiso Técnico")}: {x.Label}"));
            return $"{evidence.Label}. Orígenes físicos: {origins}. Rutas: {paths}.";
        }

        var causalTargets = string.Join(", ", causes.Select(x =>
            $"{(x.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole ? "Rol Técnico" : "Permiso Técnico")}: {x.Label}"));
        return $"La Cuenta {account.Username} incumple la regla SoD {rule.Code} ({rule.Name}). "
               + $"Acceso A: {Describe(first)} Acceso B: {Describe(second)} "
               + $"La evaluación usó capacidades efectivas deduplicadas. Objetivos físicos causales: {causalTargets}.";
    }
}
