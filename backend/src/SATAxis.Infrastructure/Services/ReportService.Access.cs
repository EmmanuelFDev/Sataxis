using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Access;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private sealed record ReportAccessKey(bool IsRole, long Id);
    private sealed record ReportExpectedAccess(long PersonId, ReportAccessKey Key, long? AccountId);
    private sealed record ReportAccessTarget(ReportAccessKey Key, string Name, long ApplicationId,
        long ConnectorId, long ConnectionId, long PlatformId, bool IsActive);
    private sealed record ReportAccessObservation(long AccountId, ReportAccessKey Key, string State,
        DateTimeOffset? ObservedAt, DateTimeOffset? VerifiedAt);

    private async Task<List<Dictionary<string, string>>> BuildAccessRowsAsync(
        IReadOnlyDictionary<string, string> filters, DateTimeOffset? dateFrom, DateTimeOffset? dateTo,
        int limit, CancellationToken cancellationToken, long[]? reportPersonIds = null, long[]? orphanAccountIds = null,
        ReportRoleExpansionCache? roleExpansions = null, ReportAccessTargetCache? targetCache = null)
    {
        var effectiveAt = ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow;
        var selectedPerson = TryGuidFilter(filters, "person_public_id");
        var selectedPlatform = TryGuidFilter(filters, "technical_platform_public_id");
        var selectedApplication = TryGuidFilter(filters, "applicationId");
        var peopleQuery = _db.Persons.AsNoTracking().IgnoreQueryFilters();
        if (selectedPerson.HasValue) peopleQuery = peopleQuery.Where(x => x.PublicId == selectedPerson.Value);
        if (reportPersonIds is not null) peopleQuery = peopleQuery.Where(x => reportPersonIds.Contains(x.Id));
        if (orphanAccountIds is not null) peopleQuery = peopleQuery.Where(x => false);
        var people = await peopleQuery.ToDictionaryAsync(x => x.Id, cancellationToken);
        var selectedPlatformId = selectedPlatform.HasValue ? await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
            .Where(platform => platform.PublicId == selectedPlatform.Value).Select(platform => (long?)platform.Id).SingleOrDefaultAsync(cancellationToken) : null;
        var selectedApplicationId = selectedApplication.HasValue ? await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
            .Where(app => app.PublicId == selectedApplication.Value).Select(app => (long?)app.Id).SingleOrDefaultAsync(cancellationToken) : null;
        if ((selectedPerson.HasValue && people.Count == 0)
            || (selectedPlatform.HasValue && !selectedPlatformId.HasValue)
            || (selectedApplication.HasValue && !selectedApplicationId.HasValue)) return [];
        var accountQuery = _db.Accounts.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        if (selectedPerson.HasValue || reportPersonIds is not null)
        {
            var personIds = people.Keys.ToArray();
            accountQuery = accountQuery.Where(x => x.PersonId.HasValue && personIds.Contains(x.PersonId.Value));
        }
        if (orphanAccountIds is not null) accountQuery = accountQuery.Where(account => orphanAccountIds.Contains(account.Id) && !account.PersonId.HasValue);
        if (selectedPlatform.HasValue)
        {
            accountQuery = accountQuery.Where(x => x.TechnicalPlatformId == selectedPlatformId);
        }
        if (selectedApplication.HasValue)
        {
            var applicationId = selectedApplicationId!.Value;
            var recipientAccountIds = _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
                .Where(x => !x.IsDeleted && !x.BusinessApplicationConnector.IsDeleted
                    && x.BusinessApplicationConnector.BusinessApplicationId == applicationId)
                .Select(x => x.AccountTechnicalConnection.AccountId);
            var roleAccountIds = from assignment in _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
                join role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters() on assignment.TechnicalRoleId equals role.Id
                where !assignment.IsDeleted && role.BusinessApplicationId == applicationId
                select assignment.AccountId;
            var permissionAccountIds = from assignment in _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
                join permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters() on assignment.TechnicalPermissionId equals permission.Id
                where !assignment.IsDeleted && permission.BusinessApplicationId == applicationId
                select assignment.AccountId;
            accountQuery = accountQuery.Where(x => recipientAccountIds.Contains(x.Id)
                || roleAccountIds.Contains(x.Id) || permissionAccountIds.Contains(x.Id));
        }
        var accounts = await accountQuery.OrderBy(x => x.Username).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        if (filters.TryGetValue("persona", out var personSearch) && !string.IsNullOrWhiteSpace(personSearch))
        {
            var needle = personSearch.Trim();
            var matchingPeople = people.Values.Where(person => MatchesAccessPersonFilter(person, "—", needle))
                .Select(person => person.Id).ToHashSet();
            foreach (var account in accounts.Where(x => x.PersonId.HasValue && MatchesReportFilter(x.Username, needle)))
                matchingPeople.Add(account.PersonId!.Value);
            // Conservar todas las Cuentas de la Persona elegida para resolver su
            // receptora antes de aplicar el filtro final a las filas visibles.
            accounts = accounts.Where(account => account.PersonId.HasValue
                    ? matchingPeople.Contains(account.PersonId.Value)
                    : MatchesAccessPersonFilter(null, account.Username, needle)).ToList();
            people = people.Where(x => matchingPeople.Contains(x.Key)).ToDictionary(x => x.Key, x => x.Value);
        }
        var accountIds = accounts.Select(x => x.Id).ToArray();

        // La captura de certificación, la sincronización y la verificación mantienen
        // esta proyección observada. No reutilizar el esperado congelado de una certificación.
        var roleObservations = await _db.AccountTechnicalRoleAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountId))
            .Select(x => new ReportAccessObservation(x.AccountId, new ReportAccessKey(true, x.TechnicalRoleId),
                x.ObservedState, x.LastObservedAt, x.LastVerifiedAt)).ToListAsync(cancellationToken);
        var permissionObservations = await _db.AccountTechnicalPermissionAssignments.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountId))
            .Select(x => new ReportAccessObservation(x.AccountId, new ReportAccessKey(false, x.TechnicalPermissionId),
                x.ObservedState, x.LastObservedAt, x.LastVerifiedAt)).ToListAsync(cancellationToken);
        var expected = await CalculateReportExpectedAccessAsync(
            people.Values.Where(x => !x.IsDeleted && !x.CreationPending).Select(x => x.Id), effectiveAt, cancellationToken, roleExpansions);
        var roleIds = expected.Where(x => x.Key.IsRole).Select(x => x.Key.Id)
            .Concat(roleObservations.Select(x => x.Key.Id)).Distinct().ToArray();
        var rolePermissionLinks = await _db.TechnicalRolePermissions.AsNoTracking().IgnoreQueryFilters()
            .Where(x => roleIds.Contains(x.TechnicalRoleId)).ToListAsync(cancellationToken);
        var permissionsByRole = rolePermissionLinks.ToLookup(x => x.TechnicalRoleId);
        var permissionIds = expected.Where(x => !x.Key.IsRole).Select(x => x.Key.Id)
            .Concat(permissionObservations.Select(x => x.Key.Id))
            .Concat(rolePermissionLinks.Select(x => x.TechnicalPermissionId)).Distinct().ToArray();
        var targets = await LoadReportAccessTargetsAsync(roleIds, permissionIds, cancellationToken, targetCache);
        targets = targets.Where(x => (!selectedApplicationId.HasValue || x.Value.ApplicationId == selectedApplicationId.Value)
            && (!selectedPlatformId.HasValue || x.Value.PlatformId == selectedPlatformId.Value))
            .ToDictionary(x => x.Key, x => x.Value);
        var recipientQuery = _db.ApplicationConnectorAccountRecipients.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && !x.AccountTechnicalConnection.IsDeleted
                && !x.BusinessApplicationConnector.IsDeleted && !x.BusinessApplicationConnector.Connector.IsDeleted
                && !x.BusinessApplicationConnector.BusinessApplication.IsDeleted
                && !x.BusinessApplicationConnector.Connector.TechnicalConnection.IsDeleted
                && accountIds.Contains(x.AccountTechnicalConnection.AccountId)
                && x.AccountTechnicalConnection.ConnectorId == x.BusinessApplicationConnector.ConnectorId
                && x.AccountTechnicalConnection.TechnicalConnectionId == x.BusinessApplicationConnector.Connector.TechnicalConnectionId);
        var platformIds = targets.Values.Select(target => target.PlatformId).Concat(accounts.Select(account => account.TechnicalPlatformId)).Distinct().ToArray();
        var applicationIdsForTargets = targets.Values.Select(target => target.ApplicationId).Distinct().ToArray();
        var platforms = await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters().Where(platform => platformIds.Contains(platform.Id))
            .ToDictionaryAsync(platform => platform.Id, cancellationToken);
        var applications = await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters().Where(app => applicationIdsForTargets.Contains(app.Id)
                || recipientQuery.Any(recipient => recipient.BusinessApplicationConnector.BusinessApplicationId == app.Id))
            .ToDictionaryAsync(app => app.Id, cancellationToken);
        expected.RemoveWhere(x => !targets.TryGetValue(x.Key, out var target) || !target.IsActive
            || !applications.TryGetValue(target.ApplicationId, out var app) || app.IsDeleted
            || !EffectiveAccessCalculationService.IsActive(app.Status)
            || !platforms.TryGetValue(target.PlatformId, out var platform) || platform.IsDeleted);
        var observationsByAccount = roleObservations.Concat(permissionObservations)
            .Where(x => targets.ContainsKey(x.Key)).ToLookup(x => x.AccountId);
        var expectedByPerson = expected.ToLookup(x => x.PersonId);
        var connections = await _db.AccountTechnicalConnections.AsNoTracking().IgnoreQueryFilters()
            .Where(x => !x.IsDeleted && accountIds.Contains(x.AccountId)).ToListAsync(cancellationToken);
        var connectionsByAccount = connections.ToLookup(x => x.AccountId);
        var recipients = await recipientQuery
            .Select(x => new { x.PersonId, AccountId = x.AccountTechnicalConnection.AccountId,
                x.BusinessApplicationConnector.BusinessApplicationId, x.BusinessApplicationConnector.ConnectorId,
                x.Status }).ToListAsync(cancellationToken);
        var recipientsByAccount = recipients.ToLookup(x => x.AccountId);
        var routed = new HashSet<ReportExpectedAccess>();
        var rows = new List<Dictionary<string, string>>();
        foreach (var account in accounts)
        {
            var person = account.PersonId.HasValue ? people.GetValueOrDefault(account.PersonId.Value) : null;
            var accountExpected = new HashSet<ReportAccessKey>();
            if (person is not null && ApplicationConnectorAccountRecipientAccessService.IsActiveEntityStatus(account.Status))
            foreach (var item in expectedByPerson[person.Id])
            {
                var target = targets[item.Key];
                if (target.PlatformId != account.TechnicalPlatformId
                    || (item.AccountId.HasValue && item.AccountId != account.Id)) continue;
                if (!recipientsByAccount[account.Id].Any(x => x.PersonId == person.Id
                    && x.BusinessApplicationId == target.ApplicationId && x.ConnectorId == target.ConnectorId
                    && ApplicationConnectorAccountRecipientAccessService.IsActiveEntityStatus(x.Status))) continue;
                accountExpected.Add(item.Key);
                routed.Add(item);
            }
            // Resolver primero todas las receptoras. Un filtro de fechas no puede
            // convertir una Cuenta existente fuera del período en una Cuenta faltante.
            if ((dateFrom.HasValue && account.CreatedAt < dateFrom.Value)
                || (dateTo.HasValue && account.CreatedAt > dateTo.Value)
                || (selectedPlatform.HasValue && (!platforms.TryGetValue(account.TechnicalPlatformId, out var platform)
                    || platform.PublicId != selectedPlatform.Value))) continue;
            var observations = observationsByAccount[account.Id]
                .Where(x => targets[x.Key].PlatformId == account.TechnicalPlatformId).ToArray();
            var applicationIds = recipientsByAccount[account.Id].Select(x => x.BusinessApplicationId)
                .Concat(accountExpected.Select(x => targets[x].ApplicationId))
                .Concat(observations.Select(x => targets[x.Key].ApplicationId)).Distinct()
                .Where(id => applications.TryGetValue(id, out var app)
                    && (!selectedApplication.HasValue || app.PublicId == selectedApplication.Value)).ToArray();
            if (selectedApplication.HasValue && applicationIds.Length == 0) continue;
            var row = BuildCurrentAccessReportRow(person, account, platforms.GetValueOrDefault(account.TechnicalPlatformId),
                applicationIds, applications, effectiveAt);
            SetCurrentAccessReportValues(row, accountExpected, observations, targets,
                connectionsByAccount[account.Id].ToArray(), permissionsByRole);
            rows.Add(row);
        }
        // Mantener visible la necesidad del modelo aunque falte una receptora.
        foreach (var group in expected.Where(x => !routed.Contains(x)).GroupBy(x =>
                     (x.PersonId, targets[x.Key].PlatformId, targets[x.Key].ApplicationId, targets[x.Key].ConnectorId)))
        {
            var person = people[group.Key.PersonId];
            if ((dateFrom.HasValue && person.CreatedAt < dateFrom.Value)
                || (dateTo.HasValue && person.CreatedAt > dateTo.Value)) continue;
            var row = BuildCurrentAccessReportRow(person, null, platforms.GetValueOrDefault(group.Key.PlatformId),
                [group.Key.ApplicationId], applications, effectiveAt);
            row["__sort_id"] = $"{person.Id:D20}:{group.Key.PlatformId:D20}:{group.Key.ApplicationId:D20}:{group.Key.ConnectorId:D20}";
            row["__default_phase"] = "1";
            row["cuenta"] = "Sin Cuenta receptora activa";
            SetCurrentAccessReportValues(row, group.Select(x => x.Key).ToHashSet(), [], targets, [], permissionsByRole);
            row["evidencia"] = "El modelo requiere estos accesos, pero no se resolvió una Cuenta receptora activa para el Conector.";
            rows.Add(row);
        }
        return ReportRowOrdering.Apply(ApplyReportFilters(rows, filters, "ACCESS_BY_PERSON"), filters, limit, "ACCESS_BY_PERSON");
    }

    private static bool MatchesAccessPersonFilter(Person? person, string accountName, string needle) =>
        MatchesReportFilter(PersonName(person, "Cuenta sin identidad"), needle)
        || MatchesReportFilter(person?.EmployeeNumber ?? "—", needle)
        || MatchesReportFilter(person?.Email ?? "—", needle)
        || MatchesReportFilter(accountName, needle);

    private async Task<HashSet<ReportExpectedAccess>> CalculateReportExpectedAccessAsync(
        IEnumerable<long> personIds, DateTimeOffset effectiveAt, CancellationToken ct,
        ReportRoleExpansionCache? roleExpansions = null)
    {
        var expected = new HashSet<ReportExpectedAccess>();
        var policyRoots = new List<(long PersonId, long RoleId, long? AccountId)>();
        var calculator = new EffectiveAccessCalculationService(_db);
        foreach (var root in await calculator.CalculateRootKeysForReportAsync(personIds, effectiveAt, ct))
        {
            if (root.IsRole && root.ExpandRole) policyRoots.Add((root.PersonId, root.AccessId, root.AccountId));
            else expected.Add(new(root.PersonId, new(root.IsRole, root.AccessId), root.AccountId));
        }
        if (policyRoots.Count == 0) return expected;
        // Resolver el grafo una vez para el conjunto; conservar el origen de cada
        // raíz impide distribuir una excepción de una Cuenta a sus Cuentas hermanas.
        var originsByRoot = policyRoots.Distinct().ToLookup(x => x.RoleId);
        var expansions = new Dictionary<long, IReadOnlyList<(bool IsRole, long Id)>>();
        var missing = new List<long>();
        foreach (var root in originsByRoot)
        {
            var cached = roleExpansions?.Find(root.Key);
            if (cached is null) missing.Add(root.Key);
            else expansions.Add(root.Key, cached);
        }
        if (missing.Count > 0)
        {
            var resolution = await new TechnicalRoleGraphResolutionService(_db).ResolveForReportAsync(
                missing, TechnicalPermissionOperationTypes.Grant, ct);
            var resolved = missing.ToDictionary(id => id, _ => new HashSet<(bool IsRole, long Id)>());
            foreach (var target in resolution.Targets)
            foreach (var rootId in target.Paths.Where(path => path.Count > 0)
                         .Select(path => path[0].TechnicalRoleId).Distinct())
                if (resolved.TryGetValue(rootId, out var keys))
                    keys.Add((target.TargetKind == TechnicalRoleResolvedKinds.TechnicalRole, target.TargetId));
            foreach (var root in resolved)
            {
                var keys = root.Value.ToArray();
                expansions.Add(root.Key, keys);
                roleExpansions?.Add(root.Key, keys);
            }
        }
        foreach (var root in originsByRoot)
        foreach (var target in expansions[root.Key])
        foreach (var origin in root)
            expected.Add(new(origin.PersonId, new(target.IsRole, target.Id), origin.AccountId));
        return expected;
    }

    private async Task<Dictionary<ReportAccessKey, ReportAccessTarget>> LoadReportAccessTargetsAsync(
        long[] roleIds, long[] permissionIds, CancellationToken ct, ReportAccessTargetCache? cache = null)
    {
        var result = new Dictionary<ReportAccessKey, ReportAccessTarget>();
        foreach (var key in roleIds.Select(id => new ReportAccessKey(true, id))
                     .Concat(permissionIds.Select(id => new ReportAccessKey(false, id))))
            if (cache?.Find(key) is { } cached) result.TryAdd(key, cached);
        roleIds = roleIds.Where(id => !result.ContainsKey(new(true, id))).ToArray();
        permissionIds = permissionIds.Where(id => !result.ContainsKey(new(false, id))).ToArray();
        // Leer también los destinos retirados: un acceso todavía observado no
        // desaparece del reporte sólo porque su catálogo se haya desactivado.
        var roles = roleIds.Length == 0 ? [] : await (from role in _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on role.ConnectorId equals connector.Id
            where role.BusinessApplicationId.HasValue && roleIds.Contains(role.Id)
            select new { role.Id, role.Name, ApplicationId = role.BusinessApplicationId.GetValueOrDefault(),
                ConnectorId = connector.Id, connector.TechnicalConnectionId,
                connector.TechnicalConnection.TechnicalPlatformId,
                Active = !role.IsDeleted && !connector.IsDeleted && !connector.TechnicalConnection.IsDeleted,
                RoleStatus = role.Status, ConnectorStatus = connector.Status })
            .ToArrayAsync(ct);
        var permissions = permissionIds.Length == 0 ? [] : await (from permission in _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
            join connector in _db.Connectors.AsNoTracking().IgnoreQueryFilters() on permission.ConnectorId equals connector.Id
            where permissionIds.Contains(permission.Id)
            select new { permission.Id, permission.Name, ApplicationId = permission.BusinessApplicationId,
                ConnectorId = connector.Id, connector.TechnicalConnectionId,
                connector.TechnicalConnection.TechnicalPlatformId,
                Active = !permission.IsDeleted && !connector.IsDeleted && !connector.TechnicalConnection.IsDeleted,
                PermissionStatus = permission.Status, ConnectorStatus = connector.Status })
            .ToArrayAsync(ct);
        var loaded = roles.Select(x => new ReportAccessTarget(new(true, x.Id), x.Name, x.ApplicationId,
                x.ConnectorId, x.TechnicalConnectionId, x.TechnicalPlatformId, x.Active
                    && ApplicationConnectorAccountRecipientAccessService.IsActiveEntityStatus(x.RoleStatus)
                    && ApplicationConnectorAccountRecipientAccessService.IsActiveEntityStatus(x.ConnectorStatus)))
            .Concat(permissions.Select(x => new ReportAccessTarget(new(false, x.Id), x.Name, x.ApplicationId,
                x.ConnectorId, x.TechnicalConnectionId, x.TechnicalPlatformId, x.Active
                    && ApplicationConnectorAccountRecipientAccessService.IsActiveEntityStatus(x.PermissionStatus)
                    && ApplicationConnectorAccountRecipientAccessService.IsActiveEntityStatus(x.ConnectorStatus))))
            .ToArray();
        foreach (var target in loaded)
        {
            result.Add(target.Key, target);
            cache?.Add(target);
        }
        return result;
    }

    private Dictionary<string, string> BuildCurrentAccessReportRow(Person? person, Account? account,
        TechnicalPlatform? platform, IReadOnlyCollection<long> applicationIds,
        IReadOnlyDictionary<long, BusinessApplication> applications, DateTimeOffset effectiveAt) => new()
    {
        ["__sort_id"] = $"{account?.Id:D20}",
        ["__default_phase"] = "0", ["__default_account_username"] = account?.Username ?? string.Empty,
        ["__account_id"] = account?.PublicId.ToString() ?? string.Empty,
        ["__person_id"] = person?.PublicId.ToString() ?? string.Empty,
        ["__application_ids"] = string.Join(',', applicationIds.Where(applications.ContainsKey).Select(id => applications[id].PublicId)),
        ["persona"] = PersonName(person, "Cuenta sin identidad"), ["legajo"] = person?.EmployeeNumber ?? "—",
        ["email"] = person?.Email ?? "—", ["cuenta"] = account?.Username ?? "—",
        ["dominio"] = string.IsNullOrWhiteSpace(account?.Domain) ? "—" : account!.Domain,
        ["plataforma_tecnica"] = platform?.Name ?? "—",
        ["aplicacion"] = JoinAccessNames(applicationIds.Where(applications.ContainsKey).Select(id => applications[id].Name)),
        ["privilegiada"] = account is null ? "—" : account.IsPrivileged ? "Sí" : "No",
        ["tecnica"] = account is null ? "—" : account.AccountType is "Technical" or "Service" ? "Sí" : "No",
        ["huerfana"] = person is null ? "Sí" : "No", ["estado"] = account is null ? "Sin Cuenta receptora" : StatusLabel(account.Status),
        ["tipo"] = account is null ? "—" : AccountTypeLabel(account.AccountType), ["ultimo_login"] = FormatDate(account?.LastLoginAt),
        ["vence"] = FormatDate(account?.ExpiresAt), ["origen"] = account?.Source ?? "Modelo vigente",
        ["esperado_calculado_al"] = FormatDate(effectiveAt)
    };

    private void SetCurrentAccessReportValues(Dictionary<string, string> row,
        IReadOnlySet<ReportAccessKey> expected, IReadOnlyList<ReportAccessObservation> observations,
        IReadOnlyDictionary<ReportAccessKey, ReportAccessTarget> targets,
        IReadOnlyList<AccountTechnicalConnection> connections, ILookup<long, TechnicalRolePermission> permissionsByRole)
    {
        var present = observations.Where(x => x.State == TechnicalAccessAssignmentStates.Present).Select(x => x.Key).ToHashSet();
        var byAccess = observations.ToDictionary(x => x.Key);
        var verifiedConnections = connections.Where(x => x.ResolutionStatus is AccountTechnicalConnectionResolutionStatuses.Verified
                or AccountTechnicalConnectionResolutionStatuses.NaturalKeyVerified)
            .Select(x => (x.ConnectorId, x.TechnicalConnectionId)).ToHashSet();
        var results = expected.Concat(present).Distinct().Select(key =>
        {
            if (!byAccess.TryGetValue(key, out var observation)
                || (!observation.ObservedAt.HasValue && !observation.VerifiedAt.HasValue)
                || observation.State == TechnicalAccessAssignmentStates.Unknown) return "NotEvaluable";
            if (observation.State == TechnicalAccessAssignmentStates.Present)
                return expected.Contains(key) ? "Compliant" : "Excess";
            var target = targets[key];
            var identityResolved = verifiedConnections.Contains((target.ConnectorId, target.ConnectionId));
            return observation.State == TechnicalAccessAssignmentStates.Absent && identityResolved ? "Missing" : "NotEvaluable";
        }).ToArray();
        IEnumerable<string> PermissionsWithRoleCapabilities(IReadOnlySet<ReportAccessKey> accesses, bool expectedCapabilities) =>
            accesses.Where(x => !x.IsRole).Select(x => targets[x].Name)
                .Concat(accesses.Where(x => x.IsRole).SelectMany(role => permissionsByRole[role.Id])
                    .Select(link => (Role: new ReportAccessKey(true, link.TechnicalRoleId), Permission: new ReportAccessKey(false, link.TechnicalPermissionId)))
                    .Where(link => targets.ContainsKey(link.Permission)
                        && (!expectedCapabilities || targets[link.Permission].IsActive)
                        && targets[link.Role].ApplicationId == targets[link.Permission].ApplicationId
                        && targets[link.Role].ConnectorId == targets[link.Permission].ConnectorId)
                    .Select(link => targets[link.Permission].Name));
        row["roles_esperados"] = JoinAccessNames(expected.Where(x => x.IsRole).Select(x => targets[x].Name));
        row["permisos_esperados"] = JoinAccessNames(PermissionsWithRoleCapabilities(expected, true));
        row["roles_observados"] = JoinAccessNames(present.Where(x => x.IsRole).Select(x => targets[x].Name));
        row["permisos_observados"] = JoinAccessNames(PermissionsWithRoleCapabilities(present, false));
        row["roles"] = row["roles_observados"];
        row["permisos"] = row["permisos_observados"];
        row["comparacion_accesos"] = results.Length == 0 ? "Sin evidencia suficiente" : AccessComparisonLabel(results);
        row["estado_evidencia"] = results.Length > 0 && !results.Contains("NotEvaluable") ? "Disponible" : "Incompleta";
        var dates = observations.Where(x => expected.Contains(x.Key) || present.Contains(x.Key))
            .Select(x => new[] { x.ObservedAt, x.VerifiedAt }.Max()).OfType<DateTimeOffset>().ToArray();
        row["evidencia_desde"] = FormatDate(dates.Length == 0 ? null : dates.Min());
        row["evidencia_fecha"] = FormatDate(dates.Length == 0 ? null : dates.Max());
        row["evidencia"] = "Modelo vigente frente a la última evidencia almacenada de cada acceso; las fechas pueden diferir. "
            + "Los Permisos incluyen capacidades del catálogo derivadas de Roles; la comparación usa los objetivos físicos, sin inferir observaciones de Permisos."
            + (results.Length == 0 || results.Contains("NotEvaluable")
                ? " Sin evidencia suficiente no se confirma ausencia ni conformidad." : string.Empty);
    }
}
