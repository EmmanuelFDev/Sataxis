using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private const int GovernanceListBatchSize = 100;

    private async Task<List<Dictionary<string, string>>> BuildAccessChangeTasksListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = OptionalReportFilter(filters, "status")?.Trim();
        if (string.Equals(status, "all", StringComparison.OrdinalIgnoreCase)) status = null;
        var entityType = OptionalReportFilter(filters, "entityType")?.Trim();
        var sortBy = OptionalReportFilter(filters, "sortBy")?.Trim();
        var sortDir = string.Equals(OptionalReportFilter(filters, "sortDir"), "asc", StringComparison.OrdinalIgnoreCase)
            ? "asc"
            : "desc";

        if (_tasks is not null)
        {
            var page = 1;
            var rows = new List<Dictionary<string, string>>();
            while (rows.Count < requestedLimit)
            {
                var result = await _tasks.ListAsync(
                    page,
                    GovernanceListBatchSize,
                    search,
                    status,
                    entityType,
                    cancellationToken,
                    sortBy: string.IsNullOrWhiteSpace(sortBy) ? "createdAt" : sortBy,
                    sortDir: sortDir,
                    reportEntityIds: selectedIds);

                if (result.Items.Count == 0) break;

                foreach (var task in result.Items)
                {
                    rows.Add(ChangeTaskReportRow(task));

                    if (rows.Count >= requestedLimit) break;
                }

                if (page * GovernanceListBatchSize >= result.Total) break;
                page++;
            }

            return rows;
        }

        // Direct DbContext fallback (also used by unit tests without IAccessChangeTaskApplicationService)
        var statusTokens = (status ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var query = _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);
        if (selectedIds is not null) query = query.Where(item => selectedIds.Contains(item.Id));

        if (!string.IsNullOrWhiteSpace(entityType))
        {
            query = query.Where(item => item.EntityType == entityType);
        }

        var items = (await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.JobType,
                item.OperationType,
                item.Status,
                item.EntityType,
                item.ProgressMessage,
                item.CorrelationId,
                item.ProgressPercent,
                item.CreatedAt,
                item.AvailableAt
            })
            .ToListAsync(cancellationToken))
            .Where(item => statusTokens.Count == 0 || statusTokens.Contains(item.Status))
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.ProgressMessage, search)
                || ContainsInsensitive(item.JobType, search)
                || ContainsInsensitive(item.PublicId.ToString(), search)
                || ContainsInsensitive(item.CorrelationId, search)
                || ContainsInsensitive(item.EntityType, search))
            .ToList();

        var desc = sortDir == "desc";
        items.Sort((left, right) =>
        {
            var primary = (sortBy ?? "createdat").ToLowerInvariant() switch
            {
                "status" or "estado" => CompareFormalOrgText(GovernanceTaskStatusLabel(left.Status), GovernanceTaskStatusLabel(right.Status), desc),
                "operationtype" or "accion" => CompareFormalOrgText(GovernanceOperationLabel(left.OperationType), GovernanceOperationLabel(right.OperationType), desc),
                "progresspercent" or "progreso" => (desc ? -1 : 1) * left.ProgressPercent.CompareTo(right.ProgressPercent),
                _ => CompareFormalOrgInstant(left.CreatedAt, right.CreatedAt, desc)
            };
            return primary != 0 ? primary : left.Id.CompareTo(right.Id);
        });

        return items.Take(requestedLimit).Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["__order_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["__sort_creado"] = item.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            ["__sort_inicio"] = item.AvailableAt.ToString("O", CultureInfo.InvariantCulture),
            ["operacion"] = string.IsNullOrWhiteSpace(item.ProgressMessage) ? item.JobType : item.ProgressMessage,
            ["id_publico"] = item.PublicId.ToString(),
            ["accion"] = GovernanceOperationLabel(item.OperationType),
            ["entidad"] = GovernanceEntityLabel(item.EntityType),
            ["progreso"] = $"{item.ProgressPercent}%",
            ["creado"] = FormatDate(item.CreatedAt),
            ["inicio"] = FormatDate(item.AvailableAt),
            ["estado"] = GovernanceTaskStatusLabel(item.Status)
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildAccessRemediationTasksListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var statusRaw = OptionalReportFilter(filters, "status")?.Trim();
        if (string.Equals(statusRaw, "all", StringComparison.OrdinalIgnoreCase)) statusRaw = null;
        var statusTokens = (statusRaw ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "createdAt").Trim().ToLowerInvariant();
        var desc = !string.Equals(OptionalReportFilter(filters, "sortDir"), "asc", StringComparison.OrdinalIgnoreCase);

        var query = _db.AccessRemediationTasks.AsNoTracking().IgnoreQueryFilters().Where(item => !item.IsDeleted);
        if (selectedIds is not null) query = query.Where(item => selectedIds.Contains(item.Id));
        var tasks = await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.TaskNumber,
                item.RemediationType,
                item.RecommendedAction,
                item.Status,
                item.PersonId,
                item.AccountId,
                item.BusinessApplicationId,
                item.TechnicalRoleId,
                item.TechnicalPermissionId,
                item.CreatedAt,
                item.DueDate,
                item.ExecutedAt,
                item.VerifiedAt
            })
            .ToListAsync(cancellationToken);

        var personIds = tasks.Where(x => x.PersonId.HasValue).Select(x => x.PersonId!.Value).Distinct().ToArray();
        var personsById = personIds.Length == 0
            ? new Dictionary<long, string>()
            : (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(p => personIds.Contains(p.Id))
                .Select(p => new { p.Id, p.FirstName, p.LastName })
                .ToListAsync(cancellationToken))
                .ToDictionary(p => p.Id, p => $"{p.FirstName} {p.LastName}".Trim());

        var accountIds = tasks.Where(x => x.AccountId.HasValue).Select(x => x.AccountId!.Value).Distinct().ToArray();
        var accountsById = accountIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .Where(a => accountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Username, cancellationToken);

        var appIds = tasks.Where(x => x.BusinessApplicationId.HasValue).Select(x => x.BusinessApplicationId!.Value).Distinct().ToArray();
        var appsById = appIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                .Where(a => appIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken);

        var roleIds = tasks.Where(x => x.TechnicalRoleId.HasValue).Select(x => x.TechnicalRoleId!.Value).Distinct().ToArray();
        var rolesById = roleIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(r => roleIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);

        var permIds = tasks.Where(x => x.TechnicalPermissionId.HasValue).Select(x => x.TechnicalPermissionId!.Value).Distinct().ToArray();
        var permsById = permIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(p => permIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var items = tasks
            .Select(item =>
            {
                var person = item.PersonId.HasValue ? personsById.GetValueOrDefault(item.PersonId.Value) ?? "Sin identidad" : "Sin identidad";
                var account = item.AccountId.HasValue ? accountsById.GetValueOrDefault(item.AccountId.Value) ?? "Sin cuenta" : "Sin cuenta";
                var application = item.BusinessApplicationId.HasValue ? appsById.GetValueOrDefault(item.BusinessApplicationId.Value) ?? "Sin aplicación" : "Sin aplicación";
                var access = item.TechnicalRoleId.HasValue
                    ? rolesById.GetValueOrDefault(item.TechnicalRoleId.Value) ?? "Acceso general"
                    : item.TechnicalPermissionId.HasValue
                        ? permsById.GetValueOrDefault(item.TechnicalPermissionId.Value) ?? "Acceso general"
                        : "Acceso general";
                return new
                {
                    item.Id,
                    item.PublicId,
                    TaskNumber = string.IsNullOrWhiteSpace(item.TaskNumber) ? item.PublicId.ToString()[..8] : item.TaskNumber,
                    OperationLabel = RemediationTypeLabel(item.RemediationType, item.RecommendedAction),
                    Person = person,
                    Account = account,
                    Application = application,
                    Access = access,
                    item.Status,
                    StatusLabel = GovernanceTaskStatusLabel(item.Status),
                    item.CreatedAt,
                    item.DueDate,
                    item.ExecutedAt,
                    item.VerifiedAt
                };
            })
            .Where(item => statusTokens.Count == 0 || statusTokens.Contains(item.Status))
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.TaskNumber, search)
                || ContainsInsensitive(item.PublicId.ToString(), search)
                || ContainsInsensitive(item.OperationLabel, search)
                || ContainsInsensitive(item.Person, search)
                || ContainsInsensitive(item.Account, search)
                || ContainsInsensitive(item.Application, search)
                || ContainsInsensitive(item.Access, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "remediationtype" or "operacion" => CompareFormalOrgText(left.OperationLabel, right.OperationLabel, desc),
                "person" or "persona" => CompareFormalOrgText(left.Person, right.Person, desc),
                "application" or "aplicacion" => CompareFormalOrgText(left.Application, right.Application, desc),
                "duedate" or "vencimiento" => CompareOptionalInstant(left.DueDate, right.DueDate, desc),
                "executedat" or "ejecutada" => CompareOptionalInstant(left.ExecutedAt, right.ExecutedAt, desc),
                "verifiedat" or "verificada" => CompareOptionalInstant(left.VerifiedAt, right.VerifiedAt, desc),
                "status" or "estado" => CompareFormalOrgText(left.StatusLabel, right.StatusLabel, desc),
                _ => CompareFormalOrgInstant(left.CreatedAt, right.CreatedAt, desc)
            };
            return primary != 0 ? primary : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(AccessRemediationTask),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["operacion"] = item.OperationLabel,
            ["numero_tarea"] = item.TaskNumber,
            ["persona"] = item.Person,
            ["cuenta"] = item.Account,
            ["aplicacion"] = item.Application,
            ["acceso"] = item.Access,
            ["creado"] = FormatDate(item.CreatedAt),
            ["vencimiento"] = FormatDate(item.DueDate),
            ["ejecutada"] = FormatDate(item.ExecutedAt),
            ["verificada"] = FormatDate(item.VerifiedAt),
            ["__sort_creado"] = item.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            ["__sort_vencimiento"] = item.DueDate?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            ["__sort_ejecutada"] = item.ExecutedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            ["__sort_verificada"] = item.VerifiedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildActionGovernancePoliciesListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeTechnicalCatalogStatusFilter(filters);
        var entityFilter = OptionalReportFilter(filters, "entityType")?.Trim();
        if (string.Equals(entityFilter, "all", StringComparison.OrdinalIgnoreCase)) entityFilter = null;
        var operationFilter = OptionalReportFilter(filters, "operationType")?.Trim();
        if (string.Equals(operationFilter, "all", StringComparison.OrdinalIgnoreCase)) operationFilter = null;
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = AvailableProductQueries.Policies(_db.ActionGovernancePolicies.AsNoTracking().IgnoreQueryFilters())
            .Include(policy => policy.Operations)
            .Where(policy => !policy.IsDeleted);
        if (selectedIds is not null) query = query.Where(policy => selectedIds.Contains(policy.Id));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(policy => policy.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(entityFilter))
        {
            query = query.Where(policy => policy.EntityType == entityFilter);
        }

        var policies = await query.ToListAsync(cancellationToken);

        var items = policies
            .Select(policy =>
            {
                var ops = policy.Operations.Count > 0
                    ? policy.Operations.Select(o => o.OperationType).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
                    : string.IsNullOrWhiteSpace(policy.OperationType) ? [] : [policy.OperationType];
                var effectiveCount = policy.RequiredApprovalCount;
                return new
                {
                    policy.Id,
                    policy.PublicId,
                    policy.Code,
                    policy.Name,
                    policy.EntityType,
                    EntityLabel = GovernanceEntityLabel(policy.EntityType),
                    OperationCodes = ops,
                    OperationLabel = ops.Length == 0
                        ? "—"
                        : string.Join(" · ", ops.Select(GovernanceOperationLabel)),
                    // Mantener la columna de las definiciones guardadas sin atribuir un ejecutor a la política.
                    ExecutionModeLabel = "Según la operación",
                    EffectiveApprovalCount = effectiveCount,
                    RequirementsLabel = effectiveCount == 0
                        ? "No requiere aprobación"
                        : $"Requiere {effectiveCount} {(effectiveCount == 1 ? "aprobación" : "aprobaciones")}",
                    policy.Status,
                    StatusLabel = StatusLabel(policy.Status)
                };
            })
            .Where(item => string.IsNullOrWhiteSpace(operationFilter)
                || item.OperationCodes.Contains(operationFilter, StringComparer.OrdinalIgnoreCase))
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.EntityLabel, search)
                || ContainsInsensitive(item.OperationLabel, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "entitytype" or "entidad" => CompareFormalOrgText(left.EntityLabel, right.EntityLabel, desc),
                "operationtype" or "operacion" => CompareFormalOrgText(left.OperationLabel, right.OperationLabel, desc),
                "executionmode" or "modo_ejecucion" => CompareFormalOrgText(left.ExecutionModeLabel, right.ExecutionModeLabel, desc),
                "requiredapprovalcount" or "requisitos" => (desc ? -1 : 1) * left.EffectiveApprovalCount.CompareTo(right.EffectiveApprovalCount),
                "status" or "estado" => CompareFormalOrgText(left.StatusLabel, right.StatusLabel, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(ActionGovernancePolicy),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["entidad"] = item.EntityLabel,
            ["operacion"] = item.OperationLabel,
            ["modo_ejecucion"] = item.ExecutionModeLabel,
            ["requisitos"] = item.RequirementsLabel,
            ["__sort_requisitos"] = item.EffectiveApprovalCount.ToString(CultureInfo.InvariantCulture),
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildAccessGovernancePoliciesListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeTechnicalCatalogStatusFilter(filters);
        var criticalityFilter = OptionalReportFilter(filters, "minimumCriticality")?.Trim();
        if (string.Equals(criticalityFilter, "all", StringComparison.OrdinalIgnoreCase)
            || string.Equals(criticalityFilter, "any", StringComparison.OrdinalIgnoreCase))
        {
            criticalityFilter = null;
        }
        var grantFilter = OptionalReportFilter(filters, "appliesToGrant")?.Trim();
        var revokeFilter = OptionalReportFilter(filters, "appliesToRevoke")?.Trim();
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.AccessGovernancePolicies.AsNoTracking().IgnoreQueryFilters()
            .Where(policy => !policy.IsDeleted);
        if (selectedIds is not null) query = query.Where(policy => selectedIds.Contains(policy.Id));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(policy => policy.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(criticalityFilter))
        {
            query = query.Where(policy => policy.MinimumCriticality == criticalityFilter);
        }
        if (bool.TryParse(grantFilter, out var appliesGrant))
        {
            query = query.Where(policy => policy.AppliesToGrant == appliesGrant);
        }
        if (bool.TryParse(revokeFilter, out var appliesRevoke))
        {
            query = query.Where(policy => policy.AppliesToRevoke == appliesRevoke);
        }

        var policies = await query
            .Select(policy => new
            {
                policy.Id,
                policy.PublicId,
                policy.Code,
                policy.Name,
                policy.RequiredApprovalCount,
                policy.RequiresEvidence,
                policy.AppliesToGrant,
                policy.AppliesToRevoke,
                policy.MinimumCriticality,
                policy.TechnicalPlatformId,
                policy.BusinessApplicationId,
                policy.ConnectorType,
                policy.ConnectorId,
                policy.TechnicalAction,
                policy.TechnicalRoleId,
                policy.TechnicalPermissionId,
                policy.Status,
                policy.CreatedAt,
                policy.UpdatedAt
            })
            .ToListAsync(cancellationToken);

        var platformIds = policies.Where(p => p.TechnicalPlatformId.HasValue).Select(p => p.TechnicalPlatformId!.Value).Distinct().ToArray();
        var platformsById = platformIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                .Where(p => platformIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var appIds = policies.Where(p => p.BusinessApplicationId.HasValue).Select(p => p.BusinessApplicationId!.Value).Distinct().ToArray();
        var appsById = appIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                .Where(a => appIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken);

        var connectorIds = policies.Where(p => p.ConnectorId.HasValue).Select(p => p.ConnectorId!.Value).Distinct().ToArray();
        var connectorsById = connectorIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.Connectors.AsNoTracking().IgnoreQueryFilters()
                .Where(c => connectorIds.Contains(c.Id))
                .ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);

        var roleIds = policies.Where(p => p.TechnicalRoleId.HasValue).Select(p => p.TechnicalRoleId!.Value).Distinct().ToArray();
        var rolesById = roleIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(r => roleIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);

        var permIds = policies.Where(p => p.TechnicalPermissionId.HasValue).Select(p => p.TechnicalPermissionId!.Value).Distinct().ToArray();
        var permsById = permIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(p => permIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var items = policies
            .Select(policy =>
            {
                var scopeParts = new List<string>();
                if (policy.TechnicalRoleId.HasValue)
                    scopeParts.Add($"Rol: {rolesById.GetValueOrDefault(policy.TechnicalRoleId.Value) ?? $"#{policy.TechnicalRoleId.Value}"}");
                if (policy.TechnicalPermissionId.HasValue)
                    scopeParts.Add($"Permiso: {permsById.GetValueOrDefault(policy.TechnicalPermissionId.Value) ?? $"#{policy.TechnicalPermissionId.Value}"}");
                if (policy.BusinessApplicationId.HasValue)
                    scopeParts.Add($"Aplicación: {appsById.GetValueOrDefault(policy.BusinessApplicationId.Value) ?? $"#{policy.BusinessApplicationId.Value}"}");
                if (policy.TechnicalPlatformId.HasValue)
                    scopeParts.Add($"Plataforma: {platformsById.GetValueOrDefault(policy.TechnicalPlatformId.Value) ?? $"#{policy.TechnicalPlatformId.Value}"}");
                if (!string.IsNullOrWhiteSpace(policy.ConnectorType))
                    scopeParts.Add($"Tipo: {TechnicalConnectorTypeLabel(policy.ConnectorType)}");
                if (policy.ConnectorId.HasValue)
                    scopeParts.Add($"Conector: {connectorsById.GetValueOrDefault(policy.ConnectorId.Value) ?? $"#{policy.ConnectorId.Value}"}");
                if (!string.IsNullOrWhiteSpace(policy.TechnicalAction))
                    scopeParts.Add($"Acción: {policy.TechnicalAction}");

                var scopeLabel = scopeParts.Count > 0 ? string.Join(" · ", scopeParts) : "Global";
                var reqParts = new List<string>
                {
                    policy.RequiredApprovalCount == 0
                        ? "Sin aprobación"
                        : $"{policy.RequiredApprovalCount} {(policy.RequiredApprovalCount == 1 ? "aprobación" : "aprobaciones")}"
                };
                if (policy.RequiresEvidence) reqParts.Add("Evidencia requerida");

                return new
                {
                    policy.Id,
                    policy.PublicId,
                    policy.Code,
                    policy.Name,
                    ScopeLabel = scopeLabel,
                    policy.RequiredApprovalCount,
                    RequirementsLabel = string.Join(" · ", reqParts),
                    GrantLabel = policy.AppliesToGrant ? "Incluida" : "No incluida",
                    RevokeLabel = policy.AppliesToRevoke ? "Incluida" : "No incluida",
                    policy.MinimumCriticality,
                    CriticalityLabel = string.IsNullOrWhiteSpace(policy.MinimumCriticality)
                        ? "Cualquiera"
                        : SeverityLabel(policy.MinimumCriticality),
                    policy.CreatedAt,
                    policy.UpdatedAt,
                    StatusLabel = StatusLabel(policy.Status)
                };
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.ScopeLabel, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "requiredapprovalcount" or "requisitos" => (desc ? -1 : 1) * left.RequiredApprovalCount.CompareTo(right.RequiredApprovalCount),
                "createdat" or "creado" => CompareFormalOrgInstant(left.CreatedAt, right.CreatedAt, desc),
                "updatedat" or "modificado" => CompareFormalOrgInstant(left.UpdatedAt ?? left.CreatedAt, right.UpdatedAt ?? right.CreatedAt, desc),
                "minimumcriticality" or "criticidad" => CompareFormalOrgCriticality(left.MinimumCriticality, right.MinimumCriticality, desc),
                "status" or "estado" => CompareFormalOrgText(left.StatusLabel, right.StatusLabel, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(AccessGovernancePolicy),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["alcance"] = item.ScopeLabel,
            ["requisitos"] = item.RequirementsLabel,
            ["otorgamiento"] = item.GrantLabel,
            ["__sort_requisitos"] = item.RequiredApprovalCount.ToString(CultureInfo.InvariantCulture),
            ["revocacion"] = item.RevokeLabel,
            ["creado"] = FormatDate(item.CreatedAt),
            ["modificado"] = FormatDate(item.UpdatedAt ?? item.CreatedAt),
            ["__sort_creado"] = item.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            ["__sort_modificado"] = (item.UpdatedAt ?? item.CreatedAt).ToString("O", CultureInfo.InvariantCulture),
            ["criticidad"] = item.CriticalityLabel,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private static int CompareOptionalInstant(DateTimeOffset? left, DateTimeOffset? right, bool descending)
    {
        if (!left.HasValue && !right.HasValue) return 0;
        if (!left.HasValue) return 1;
        if (!right.HasValue) return -1;
        var comparison = left.Value.CompareTo(right.Value);
        return descending ? -comparison : comparison;
    }

    private static string GovernanceOperationLabel(string? operationType) => (operationType ?? string.Empty).Trim() switch
    {
        "Create" => "Alta",
        "Update" => "Modificación",
        "Delete" => "Eliminación",
        "Activate" => "Activación",
        "Deactivate" => "Desactivación",
        "Grant" => "Otorgamiento",
        "Revoke" => "Revocación",
        "RotateCredentials" => "Rotación de credenciales",
        var raw when !string.IsNullOrWhiteSpace(raw) => raw,
        _ => "—"
    };

    private static string GovernanceEntityLabel(string? entityType) => (entityType ?? string.Empty).Trim() switch
    {
        "Person" => "Identidad",
        "OrganizationUnit" => "Unidad organizativa",
        "OrganizationUnitType" => "Tipo de unidad",
        "BusinessProcess" => "Proceso de negocio",
        "CostCenter" => "Centro de costo",
        "Position" => "Posición laboral",
        "LaborRole" => "Rol laboral",
        "TechnicalPlatform" => "Plataforma técnica",
        "BusinessApplication" => "Aplicación",
        "TechnicalRole" => "Rol técnico",
        "TechnicalPermission" => "Permiso técnico",
        "TechnicalConnection" => "Conexión técnica",
        "Connector" => "Conector",
        "Account" => "Cuenta",
        "SysUser" => "Usuario del sistema",
        "SysGroup" => "Grupo de acceso",
        "SysRole" => "Rol SATAxis",
        "ActionGovernancePolicy" => "Política de gobierno de cambios",
        "AccessGovernancePolicy" => "Política de gobierno de accesos",
        "CertificationCampaign" => "Campaña de certificación",
        "AccessPolicyException" => "Excepción de acceso",
        var raw when !string.IsNullOrWhiteSpace(raw) => raw,
        _ => "Modelo de acceso"
    };

    private static string GovernanceTaskStatusLabel(string? status) => (status ?? string.Empty).Trim() switch
    {
        "PendingApproval" => "Pendiente de aprobación",
        "PendingExecution" => "Pendiente de ejecución",
        "VerificationPending" => "Pendiente de verificación",
        "Created" => "Creada",
        "Approved" => "Aprobada",
        "Scheduled" => "Programada",
        "Queued" => "En cola",
        "Running" => "En ejecución",
        "Retry" => "En reintento",
        "Paused" => "En pausa",
        "Executed" => "Ejecutada",
        "Verified" => "Verificada",
        "Completed" => "Completada",
        "Failed" => "Fallida",
        "Rejected" => "Rechazada",
        "Cancelled" => "Cancelada",
        "Closed" => "Cerrada",
        var raw when !string.IsNullOrWhiteSpace(raw) => StatusLabel(raw),
        _ => "—"
    };

    private static string RemediationTypeLabel(string? type, string? recommendedAction) => (type ?? string.Empty).Trim() switch
    {
        "AutoGrant" or "ManualGrant" or "Grant" => "Otorgar acceso",
        "AutoRevoke" or "ManualRevoke" or "Revoke" => "Revocar acceso",
        "CreateAccount" => "Alta de cuenta",
        "DisableAccount" => "Deshabilitar cuenta",
        "DeleteAccount" => "Eliminar cuenta",
        var raw when !string.IsNullOrWhiteSpace(recommendedAction) => recommendedAction!,
        var raw when !string.IsNullOrWhiteSpace(raw) => raw,
        _ => "Operación de acceso"
    };
}
