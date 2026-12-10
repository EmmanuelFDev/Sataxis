using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task<List<Dictionary<string, string>>> BuildCertificationCampaignsListRowsAsync(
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
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);
        if (selectedIds is not null) query = query.Where(item => selectedIds.Contains(item.Id));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        var items = (await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Code,
                item.Name,
                item.Description,
                item.Type,
                item.Schedule,
                item.RecurrenceFrequency,
                item.Status,
                item.CreatedAt,
                item.UpdatedAt
            })
            .ToListAsync(cancellationToken))
            .Select(item =>
            {
                var mode = !string.IsNullOrWhiteSpace(item.Schedule) || !string.IsNullOrWhiteSpace(item.RecurrenceFrequency)
                    ? "Programada"
                    : "Manual";
                return new
                {
                    item.Id,
                    item.PublicId,
                    item.Code,
                    item.Name,
                    item.Description,
                    TypeLabel = CertificationCampaignTypeLabel(item.Type),
                    ExecutionModeLabel = mode,
                    StatusLabel = CertificationCampaignStatusLabel(item.Status),
                    item.CreatedAt,
                    item.UpdatedAt
                };
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Code, search)
                || ContainsInsensitive(item.Description, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                "type" or "tipo" => CompareFormalOrgText(left.TypeLabel, right.TypeLabel, desc),
                "mode" or "modo_ejecucion" => CompareFormalOrgText(left.ExecutionModeLabel, right.ExecutionModeLabel, desc),
                "createdat" or "creado" => CompareFormalOrgInstant(left.CreatedAt, right.CreatedAt, desc),
                "updatedat" or "modificado" => CompareFormalOrgInstant(left.UpdatedAt ?? left.CreatedAt, right.UpdatedAt ?? right.CreatedAt, desc),
                "status" or "estado" => CompareFormalOrgText(left.StatusLabel, right.StatusLabel, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(CertificationCampaign),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["tipo"] = item.TypeLabel,
            ["modo_ejecucion"] = item.ExecutionModeLabel,
            ["creado"] = FormatDate(item.CreatedAt),
            ["modificado"] = FormatDate(item.UpdatedAt ?? item.CreatedAt),
            ["__sort_creado"] = item.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            ["__sort_modificado"] = (item.UpdatedAt ?? item.CreatedAt).ToString("O", CultureInfo.InvariantCulture),
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildCertificationRunsListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? dateFrom,
        DateTimeOffset? dateTo,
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

        Guid? campaignPublicId = Guid.TryParse(OptionalReportFilter(filters, "campaignId"), out var parsedCampaign)
            ? parsedCampaign
            : null;
        Guid? runPublicId = Guid.TryParse(OptionalReportFilter(filters, "runId"), out var parsedRun)
            ? parsedRun
            : null;

        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "startedAt").Trim().ToLowerInvariant();
        var desc = !string.Equals(OptionalReportFilter(filters, "sortDir"), "asc", StringComparison.OrdinalIgnoreCase);

        var query = _db.CertificationCampaignRuns.AsNoTracking().IgnoreQueryFilters()
            .Where(run => !run.IsDeleted);
        if (selectedIds is not null) query = query.Where(run => selectedIds.Contains(run.Id));

        if (runPublicId.HasValue)
        {
            query = query.Where(run => run.PublicId == runPublicId.Value);
        }

        if (campaignPublicId.HasValue)
        {
            var campaignInternalId = await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                .Where(c => c.PublicId == campaignPublicId.Value)
                .Select(c => (long?)c.Id)
                .SingleOrDefaultAsync(cancellationToken);
            if (!campaignInternalId.HasValue) return [];
            query = query.Where(run => run.CertificationCampaignId == campaignInternalId.Value);
        }

        if (dateFrom.HasValue)
        {
            query = query.Where(run => run.StartedAt >= dateFrom.Value);
        }
        if (dateTo.HasValue)
        {
            query = query.Where(run => run.StartedAt <= dateTo.Value);
        }

        var runs = await query
            .Select(run => new
            {
                run.Id,
                run.PublicId,
                run.CertificationCampaignId,
                run.RunNumber,
                run.Status,
                run.TriggerSource,
                run.StartedAt,
                run.FinishedAt,
                run.TotalItems,
                run.EvaluatedCount,
                run.MissingCount,
                run.ExcessCount
            })
            .ToListAsync(cancellationToken);

        var campaignIds = runs.Select(r => r.CertificationCampaignId).Distinct().ToArray();
        var campaignsById = campaignIds.Length == 0
            ? new Dictionary<long, (string Name, string Code)>()
            : (await _db.CertificationCampaigns.AsNoTracking().IgnoreQueryFilters()
                .Where(c => campaignIds.Contains(c.Id))
                .Select(c => new { c.Id, c.Name, c.Code })
                .ToListAsync(cancellationToken))
                .ToDictionary(c => c.Id, c => (c.Name, c.Code));

        var items = runs
            .Select(run =>
            {
                var hasCampaign = campaignsById.TryGetValue(run.CertificationCampaignId, out var campaign);
                var campaignName = hasCampaign ? campaign.Name : "Campaña";
                var campaignCode = hasCampaign ? campaign.Code : "—";
                var deviationsCount = run.MissingCount + run.ExcessCount;
                var mode = string.Equals(run.TriggerSource, "Schedule", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(run.TriggerSource, "Scheduled", StringComparison.OrdinalIgnoreCase)
                    ? "Programada"
                    : "Manual";
                return new
                {
                    run.Id,
                    run.PublicId,
                    RunNumber = string.IsNullOrWhiteSpace(run.RunNumber) ? run.PublicId.ToString()[..8] : run.RunNumber,
                    CampaignName = campaignName,
                    CampaignCode = campaignCode,
                    ExecutionModeLabel = mode,
                    run.StartedAt,
                    run.FinishedAt,
                    run.EvaluatedCount,
                    DeviationsCount = deviationsCount,
                    run.Status,
                    StatusLabel = CertificationRunStatusLabel(run.Status)
                };
            })
            .Where(item => statusTokens.Count == 0 || statusTokens.Contains(item.Status))
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.CampaignName, search)
                || ContainsInsensitive(item.CampaignCode, search)
                || ContainsInsensitive(item.RunNumber, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "campaignname" or "campaña" => CompareFormalOrgText(left.CampaignName, right.CampaignName, desc),
                "finishedat" or "fin_ejecucion" => CompareOptionalInstant(left.FinishedAt, right.FinishedAt, desc),
                "evaluatedcount" or "items_evaluados" => (desc ? -1 : 1) * left.EvaluatedCount.CompareTo(right.EvaluatedCount),
                "deviationscount" or "desvios_detectados" => (desc ? -1 : 1) * left.DeviationsCount.CompareTo(right.DeviationsCount),
                "status" or "estado" => CompareFormalOrgText(left.StatusLabel, right.StatusLabel, desc),
                _ => CompareFormalOrgInstant(left.StartedAt, right.StartedAt, desc)
            };
            return primary != 0 ? primary : left.Id.CompareTo(right.Id);
        });

        return items.Take(requestedLimit).Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["campaña"] = item.CampaignName,
            ["codigo_campaña"] = item.CampaignCode,
            ["run_id"] = item.RunNumber,
            ["modo_ejecucion"] = item.ExecutionModeLabel,
            ["inicio_ejecucion"] = FormatDate(item.StartedAt),
            ["fin_ejecucion"] = FormatDate(item.FinishedAt),
            ["__sort_inicio_ejecucion"] = item.StartedAt.ToString("O", CultureInfo.InvariantCulture),
            ["__sort_fin_ejecucion"] = item.FinishedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            ["items_evaluados"] = item.EvaluatedCount.ToString(CultureInfo.InvariantCulture),
            ["desvios_detectados"] = item.DeviationsCount.ToString(CultureInfo.InvariantCulture),
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildAccessDeviationsListRowsAsync(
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
        var criticality = OptionalReportFilter(filters, "criticality")?.Trim();
        if (string.Equals(criticality, "all", StringComparison.OrdinalIgnoreCase)) criticality = null;
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "createdAt").Trim().ToLowerInvariant();
        var desc = !string.Equals(OptionalReportFilter(filters, "sortDir"), "asc", StringComparison.OrdinalIgnoreCase);

        var query = _db.AccessDeviations.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);
        if (selectedIds is not null) query = query.Where(item => selectedIds.Contains(item.Id));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }
        if (!string.IsNullOrWhiteSpace(criticality))
        {
            query = query.Where(item => item.Severity == criticality);
        }

        var deviations = await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.DeviationNumber,
                item.DeviationType,
                item.Severity,
                item.Status,
                item.PersonId,
                item.AccountId,
                item.TechnicalPlatformId,
                item.BusinessApplicationId,
                item.TechnicalRoleId,
                item.TechnicalPermissionId,
                item.Description,
                item.SourceDetectedAt,
                item.CreatedAt
            })
            .ToListAsync(cancellationToken);

        var personIds = deviations.Where(d => d.PersonId.HasValue).Select(d => d.PersonId!.Value).Distinct().ToArray();
        var personsById = personIds.Length == 0
            ? new Dictionary<long, string>()
            : (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(p => personIds.Contains(p.Id))
                .Select(p => new { p.Id, p.FirstName, p.LastName })
                .ToListAsync(cancellationToken))
                .ToDictionary(p => p.Id, p => $"{p.FirstName} {p.LastName}".Trim());

        var accountIds = deviations.Where(d => d.AccountId.HasValue).Select(d => d.AccountId!.Value).Distinct().ToArray();
        var accountsById = accountIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .Where(a => accountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Username, cancellationToken);

        var platformIds = deviations.Where(d => d.TechnicalPlatformId.HasValue).Select(d => d.TechnicalPlatformId!.Value).Distinct().ToArray();
        var platformsById = platformIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.TechnicalPlatforms.AsNoTracking().IgnoreQueryFilters()
                .Where(p => platformIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var appIds = deviations.Where(d => d.BusinessApplicationId.HasValue).Select(d => d.BusinessApplicationId!.Value).Distinct().ToArray();
        var appsById = appIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.BusinessApplications.AsNoTracking().IgnoreQueryFilters()
                .Where(a => appIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Name, cancellationToken);

        var roleIds = deviations.Where(d => d.TechnicalRoleId.HasValue).Select(d => d.TechnicalRoleId!.Value).Distinct().ToArray();
        var rolesById = roleIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.TechnicalRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(r => roleIds.Contains(r.Id))
                .ToDictionaryAsync(r => r.Id, r => r.Name, cancellationToken);

        var permIds = deviations.Where(d => d.TechnicalPermissionId.HasValue).Select(d => d.TechnicalPermissionId!.Value).Distinct().ToArray();
        var permsById = permIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.TechnicalPermissions.AsNoTracking().IgnoreQueryFilters()
                .Where(p => permIds.Contains(p.Id))
                .ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);

        var items = deviations
            .Select(item =>
            {
                var person = item.PersonId.HasValue ? personsById.GetValueOrDefault(item.PersonId.Value) ?? "Sin identidad" : "Sin identidad";
                var account = item.AccountId.HasValue ? accountsById.GetValueOrDefault(item.AccountId.Value) ?? "Sin cuenta" : "Sin cuenta";
                var platform = item.TechnicalPlatformId.HasValue ? platformsById.GetValueOrDefault(item.TechnicalPlatformId.Value) ?? "—" : "—";
                var app = item.BusinessApplicationId.HasValue ? appsById.GetValueOrDefault(item.BusinessApplicationId.Value) ?? "—" : "—";
                var access = item.TechnicalRoleId.HasValue
                    ? rolesById.GetValueOrDefault(item.TechnicalRoleId.Value) ?? "—"
                    : item.TechnicalPermissionId.HasValue
                        ? permsById.GetValueOrDefault(item.TechnicalPermissionId.Value) ?? "—"
                        : "—";
                var detectedAt = item.SourceDetectedAt ?? item.CreatedAt;
                return new
                {
                    item.Id,
                    item.PublicId,
                    Number = string.IsNullOrWhiteSpace(item.DeviationNumber) ? item.PublicId.ToString()[..8] : item.DeviationNumber,
                    TypeLabel = DeviationTypeLabel(item.DeviationType),
                    Person = person,
                    Account = account,
                    Platform = platform,
                    Application = app,
                    Access = access,
                    item.Severity,
                    SeverityLabel = SeverityLabel(item.Severity),
                    DetectedAt = detectedAt,
                    StatusLabel = DeviationStatusLabel(item.Status),
                    item.Description
                };
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Number, search)
                || ContainsInsensitive(item.TypeLabel, search)
                || ContainsInsensitive(item.Person, search)
                || ContainsInsensitive(item.Account, search)
                || ContainsInsensitive(item.Platform, search)
                || ContainsInsensitive(item.Application, search)
                || ContainsInsensitive(item.Access, search)
                || ContainsInsensitive(item.Description, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "severity" or "criticidad" => CompareFormalOrgCriticality(left.Severity, right.Severity, desc),
                "person" or "persona" => CompareFormalOrgText(left.Person, right.Person, desc),
                "status" or "estado" => CompareFormalOrgText(left.StatusLabel, right.StatusLabel, desc),
                "type" or "tipo" => CompareFormalOrgText(left.TypeLabel, right.TypeLabel, desc),
                _ => CompareFormalOrgInstant(left.DetectedAt, right.DetectedAt, desc)
            };
            return primary != 0 ? primary : left.Id.CompareTo(right.Id);
        });

        return items.Take(requestedLimit).Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["deteccion"] = item.Number,
            ["tipo"] = item.TypeLabel,
            ["persona"] = item.Person,
            ["cuenta"] = item.Account,
            ["plataforma_tecnica"] = item.Platform,
            ["aplicacion"] = item.Application,
            ["acceso"] = item.Access,
            ["criticidad"] = item.SeverityLabel,
            ["detectado"] = FormatDate(item.DetectedAt),
            ["__sort_detectado"] = item.DetectedAt.ToString("O", CultureInfo.InvariantCulture),
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildAccessPolicyExceptionsListRowsAsync(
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
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "createdAt").Trim().ToLowerInvariant();
        var desc = !string.Equals(OptionalReportFilter(filters, "sortDir"), "asc", StringComparison.OrdinalIgnoreCase);

        var query = _db.AccessPolicyExceptions.AsNoTracking().IgnoreQueryFilters()
            .Where(item => !item.IsDeleted);
        if (selectedIds is not null) query = query.Where(item => selectedIds.Contains(item.Id));

        if (!string.IsNullOrWhiteSpace(status))
        {
            query = query.Where(item => item.Status == status);
        }

        var exceptions = await query
            .Select(item => new
            {
                item.Id,
                item.PublicId,
                item.Justification,
                item.ExpiresAt,
                item.Status,
                item.CreatedAt,
                item.AccessDeviationId,
                item.CertificationCampaignId
            })
            .ToListAsync(cancellationToken);

        var deviationIds = exceptions.Where(e => e.AccessDeviationId.HasValue).Select(e => e.AccessDeviationId!.Value).Distinct().ToArray();
        var deviationsById = deviationIds.Length == 0
            ? new Dictionary<long, (string Number, long? PersonId, long? AccountId)>()
            : (await _db.AccessDeviations.AsNoTracking().IgnoreQueryFilters()
                .Where(d => deviationIds.Contains(d.Id))
                .Select(d => new { d.Id, d.DeviationNumber, d.PersonId, d.AccountId })
                .ToListAsync(cancellationToken))
                .ToDictionary(d => d.Id, d => (Number: d.DeviationNumber, d.PersonId, d.AccountId));

        var personIds = deviationsById.Values.Where(v => v.PersonId.HasValue).Select(v => v.PersonId!.Value).Distinct().ToArray();
        var personsById = personIds.Length == 0
            ? new Dictionary<long, string>()
            : (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(p => personIds.Contains(p.Id))
                .Select(p => new { p.Id, p.FirstName, p.LastName })
                .ToListAsync(cancellationToken))
                .ToDictionary(p => p.Id, p => $"{p.FirstName} {p.LastName}".Trim());

        var accountIds = deviationsById.Values.Where(v => v.AccountId.HasValue).Select(v => v.AccountId!.Value).Distinct().ToArray();
        var accountsById = accountIds.Length == 0
            ? new Dictionary<long, string>()
            : await _db.Accounts.AsNoTracking().IgnoreQueryFilters()
                .Where(a => accountIds.Contains(a.Id))
                .ToDictionaryAsync(a => a.Id, a => a.Username, cancellationToken);

        var items = exceptions
            .Select(item =>
            {
                (string Number, long? PersonId, long? AccountId) dev = default;
                var hasDev = item.AccessDeviationId.HasValue && deviationsById.TryGetValue(item.AccessDeviationId.Value, out dev);
                var person = hasDev && dev.PersonId.HasValue ? personsById.GetValueOrDefault(dev.PersonId.Value) ?? "—" : "—";
                var account = hasDev && dev.AccountId.HasValue ? accountsById.GetValueOrDefault(dev.AccountId.Value) ?? "—" : "—";
                return new
                {
                    item.Id,
                    item.PublicId,
                    Person = person,
                    Account = account,
                    item.Justification,
                    item.ExpiresAt,
                    item.CreatedAt,
                    StatusLabel = ExceptionStatusLabel(item.Status)
                };
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Justification, search)
                || ContainsInsensitive(item.Person, search)
                || ContainsInsensitive(item.Account, search)
                || ContainsInsensitive(item.StatusLabel, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "expiresat" or "vencimiento" => CompareFormalOrgInstant(left.ExpiresAt, right.ExpiresAt, desc),
                "status" or "estado" => CompareFormalOrgText(left.StatusLabel, right.StatusLabel, desc),
                "justification" or "justificacion" => CompareFormalOrgText(left.Justification, right.Justification, desc),
                _ => CompareFormalOrgInstant(left.CreatedAt, right.CreatedAt, desc)
            };
            return primary != 0 ? primary : left.Id.CompareTo(right.Id);
        });

        return items.Take(requestedLimit).Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["persona"] = item.Person,
            ["cuenta"] = item.Account,
            ["justificacion"] = string.IsNullOrWhiteSpace(item.Justification) ? "—" : item.Justification,
            ["vencimiento"] = FormatDate(item.ExpiresAt),
            ["creado"] = FormatDate(item.CreatedAt),
            ["__sort_vencimiento"] = item.ExpiresAt.ToString("O", CultureInfo.InvariantCulture),
            ["__sort_creado"] = item.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private static string CertificationCampaignTypeLabel(string? type) => (type ?? string.Empty).Trim() switch
    {
        "OrganizationalToTechnical" => "Organizativa a técnica",
        "TechnicalToOrganizational" => "Técnica a organizativa",
        "PrivilegedAccounts" => "Cuentas privilegiadas",
        var raw when !string.IsNullOrWhiteSpace(raw) => raw,
        _ => "—"
    };

    private static string CertificationCampaignStatusLabel(string? status) => (status ?? string.Empty).Trim() switch
    {
        "Draft" => "Borrador",
        "Active" => "Activa",
        "Scheduled" => "Programada",
        "Paused" => "Pausada",
        "Inactive" => "Inactiva",
        "Closed" => "Cerrada",
        "Completed" => "Completada",
        var raw when !string.IsNullOrWhiteSpace(raw) => StatusLabel(raw),
        _ => "—"
    };

    private static string CertificationRunStatusLabel(string? status) => (status ?? string.Empty).Trim() switch
    {
        "Queued" => "En cola",
        "Running" => "En ejecución",
        "Completed" => "Completada",
        "CompletedWithWarnings" => "Completada con advertencias",
        "Failed" => "Fallida",
        "Cancelled" => "Cancelada",
        "Verified" => "Verificada",
        var raw when !string.IsNullOrWhiteSpace(raw) => StatusLabel(raw),
        _ => "—"
    };

    private static string DeviationTypeLabel(string? type) => (type ?? string.Empty).Trim() switch
    {
        "ExcessAccess" or "UnexpectedAccess" => "Acceso excedente",
        "MissingAccess" => "Acceso faltante",
        "OrphanAccount" => "Cuenta huérfana",
        "MatrixMismatch" => "Desvío contra matriz",
        "SoDConflict" => "Conflicto SoD",
        var raw when !string.IsNullOrWhiteSpace(raw) => raw,
        _ => "Desvío"
    };

    private static string DeviationStatusLabel(string? status) => (status ?? string.Empty).Trim() switch
    {
        "Open" => "Abierto",
        "InReview" => "En revisión",
        "RemediationPending" => "Remediación pendiente",
        "Remediated" => "Remediado",
        "Excepted" => "Exceptuado",
        "Accepted" => "Aceptado",
        "Closed" => "Cerrado",
        var raw when !string.IsNullOrWhiteSpace(raw) => StatusLabel(raw),
        _ => "—"
    };

    private static string ExceptionStatusLabel(string? status) => (status ?? string.Empty).Trim() switch
    {
        "PendingApproval" => "Pendiente de aprobación",
        "PendingApplication" => "Pendiente de aplicación",
        "Proposed" => "Propuesta",
        "Active" => "Vigente",
        "Revoked" => "Revocada",
        "Expired" => "Vencida",
        "Rejected" => "Rechazada",
        var raw when !string.IsNullOrWhiteSpace(raw) => StatusLabel(raw),
        _ => "—"
    };
}
