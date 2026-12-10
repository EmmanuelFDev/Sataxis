using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed class AccessDeviationQueryService(SataxisDbContext db, IAccessCatalogPublicBoundaryService boundary) : IAccessDeviationQueryService
{
    public async Task<LogicalAccountRecipientUserOptions> GetRecipientUserOptionsAsync(string? search, int page, int pageSize,
        Guid? selectedUserId, CancellationToken ct = default)
    {
        var size = Math.Clamp(pageSize, 1, 100);
        var currentPage = Math.Clamp(page, 1, int.MaxValue / size);
        var eligible = await new LogicalAccountIncidentAssignment(db).EligibleUsersAsync(ct);
        var query = eligible;
        var term = search?.Trim();
        if (!string.IsNullOrEmpty(term))
            query = SqlServerTextSearch.WhereContains(query, term, db.Database.IsSqlServer(),
                user => user.Username,
                user => user.Person == null ? null : user.Person.FirstName + " " + user.Person.LastName);
        var total = await query.CountAsync(ct);
        var users = await query.OrderBy(user => user.Username).ThenBy(user => user.Id)
            .Skip((currentPage - 1) * size).Take(size)
            .Select(user => new LogicalAccountRecipientUserOption(user.PublicId, user.Username,
                user.Person == null ? null : (user.Person.FirstName + " " + user.Person.LastName).Trim(), true)).ToArrayAsync(ct);
        var selected = users.FirstOrDefault(user => user.Id == selectedUserId);
        if (selected is null && selectedUserId.HasValue && currentPage == 1)
        {
            selected = await db.SysUsers.AsNoTracking().Where(user => user.PublicId == selectedUserId)
                .Select(user => new LogicalAccountRecipientUserOption(user.PublicId, user.Username,
                    user.Person == null ? null : (user.Person.FirstName + " " + user.Person.LastName).Trim(),
                    eligible.Any(candidate => candidate.Id == user.Id))).SingleOrDefaultAsync(ct);
        }
        return new(new PagedResult<LogicalAccountRecipientUserOption>(users, total, currentPage, size), selected);
    }

    public async Task<IReadOnlyList<AccessDeviationLogicalAccountCauseResponse>> GetRecipientCausesAsync(Guid deviationId, CancellationToken ct = default)
    {
        var target = await db.AccessDeviations.AsNoTracking().Where(incident => incident.PublicId == deviationId)
            .Select(incident => new { incident.PersonId, incident.BusinessApplicationConnectorId, incident.DeviationType })
            .SingleOrDefaultAsync(ct);
        if (target?.PersonId is not long personId || target.BusinessApplicationConnectorId is not long relationshipId
            || target.DeviationType is not (AccessDeviationTypes.MissingRecipientAccount or AccessDeviationTypes.AmbiguousRecipientAccount))
            return [];
        var registrations = await FormalLogicalAccountCause.ReadPendingAsync(db, personId, relationshipId, ct);
        if (registrations.Length == 0) return [];
        var originIds = registrations.Select(item => item.ParentExecutionQueueItemId).OfType<long>().Distinct().ToArray();
        var origins = await ExecutionQueueDependencyQuery.ReadCommittedForIds(db, originIds).AsNoTracking()
            .Where(item => !item.IsDeleted).Select(item => new { item.Id, item.PublicId })
            .ToDictionaryAsync(item => item.Id, item => item.PublicId, ct);
        return registrations.Where(item => item.ParentExecutionQueueItemId is long origin && origins.ContainsKey(origin)).Select(item =>
        {
            var cause = FormalLogicalAccountCause.Read(item);
            return new AccessDeviationLogicalAccountCauseResponse(item.PublicId, origins[item.ParentExecutionQueueItemId!.Value],
                cause.EffectiveAt, cause.RoleIds.Length + cause.PermissionIds.Length);
        }).ToArray();
    }

    public async Task<IReadOnlyList<AccessDeviationRecipientAccountResponse>> GetRecipientAccountsAsync(Guid deviationId, CancellationToken ct = default)
    {
        var deviation = await db.AccessDeviations.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == deviationId, ct);
        if (deviation?.PersonId is null || deviation.BusinessApplicationConnectorId is null
            || deviation.DeviationType is not (AccessDeviationTypes.MissingRecipientAccount or AccessDeviationTypes.AmbiguousRecipientAccount)) return [];
        return await (from identity in db.AccountTechnicalConnections.AsNoTracking()
            join account in db.Accounts.AsNoTracking() on identity.AccountId equals account.Id
            join person in db.Persons on account.PersonId equals person.Id
            join platform in db.TechnicalPlatforms on account.TechnicalPlatformId equals platform.Id
            join relation in db.BusinessApplicationConnectors on identity.ConnectorId equals relation.ConnectorId
            where relation.Id == deviation.BusinessApplicationConnectorId && account.PersonId == deviation.PersonId
                && ApplicationConnectorAccountRecipientAccessService.ActiveEntityStatuses.Contains(account.Status) && account.AccountType == "Named"
                && relation.BusinessApplication.Status == "Active"
                && ApplicationConnectorAccountRecipientAccessService.ActiveEntityStatuses.Contains(relation.Connector.Status)
                && account.TechnicalPlatformId == relation.Connector.TechnicalConnection.TechnicalPlatformId
                && identity.TechnicalConnectionId == relation.Connector.TechnicalConnectionId
                && identity.ResolutionStatus != AccountTechnicalConnectionResolutionStatuses.Conflict
            orderby account.Username, account.Domain, account.Id
            select new AccessDeviationRecipientAccountResponse(account.PublicId, person.PublicId, platform.PublicId, account.Username, account.Status,
                relation.Connector.PublicId, relation.Connector.Name, relation.Connector.TechnicalConnection.PublicId,
                relation.Connector.TechnicalConnection.Name, account.Domain)).ToArrayAsync(ct);
    }

    public async Task<AccessDeviationPageResponse> GetPageAsync(AccessDeviationPageQuery query, CancellationToken ct = default)
    {
        if (query.View is not ("pending" or "history")) throw new ValidationException("La vista de desvíos no es válida.");
        if (query.From > query.To) throw new ValidationException("La fecha inicial debe ser anterior a la fecha final.");
        var page = Math.Max(1, query.Page); var size = Math.Clamp(query.PageSize, 1, 100);
        var source = db.AccessDeviationDetections.AsNoTracking()
            .Where(x => !x.Case.IsDeleted && !x.Deviation.IsDeleted);
        if (query.View == "pending") source = source.Where(x => x.Case.Status == AccessDeviationStatuses.Open
            || x.Case.Status == AccessDeviationStatuses.InReview || x.Case.Status == AccessDeviationStatuses.PendingRemediation);
        if (query.From.HasValue) source = source.Where(x => x.DetectedAt >= query.From.Value);
        if (query.To.HasValue) source = source.Where(x => x.DetectedAt < query.To.Value);
        if (query.CompanyId.HasValue) source = source.Where(x => db.Companies.Any(c => c.Id == x.Case.CompanyId && c.PublicId == query.CompanyId));
        if (query.PersonId.HasValue) source = source.Where(x => db.Persons.IgnoreQueryFilters()
            .Any(person => person.Id == x.Deviation.PersonId && person.PublicId == query.PersonId));
        if (query.BusinessApplicationId.HasValue) source = source.Where(x => db.BusinessApplications.IgnoreQueryFilters()
            .Any(application => application.Id == x.Deviation.BusinessApplicationId && application.PublicId == query.BusinessApplicationId));
        if (query.CampaignId.HasValue) source = source.Where(x => db.CertificationCampaigns.IgnoreQueryFilters()
            .Any(campaign => campaign.Id == x.Deviation.CertificationCampaignId && campaign.PublicId == query.CampaignId));
        if (query.RunId.HasValue) source = source.Where(x => db.CertificationCampaignRuns.Any(r => r.Id == x.CertificationCampaignRunId && r.PublicId == query.RunId));
        if (query.CaseId.HasValue) source = source.Where(x => x.Case.PublicId == query.CaseId);
        if (query.DeviationIds is not null) source = source.Where(x => query.DeviationIds.Contains(x.Deviation.PublicId));
        if (!string.IsNullOrWhiteSpace(query.Status) && query.Status != "all") source = source.Where(x => x.Case.Status == query.Status);
        if (!string.IsNullOrWhiteSpace(query.Severity) && query.Severity != "all") source = source.Where(x => (query.View == "pending" ? x.Case.Severity : x.Severity) == query.Severity);
        if (!string.IsNullOrWhiteSpace(query.Category) && query.Category != "all") source = source.Where(x => x.Case.Category == query.Category);
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var search = query.Search.Trim();
            source = db.Database.IsSqlServer()
                ? source.Where(x =>
                    EF.Functions.Collate(x.Case.CaseNumber, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || EF.Functions.Collate(x.Deviation.DeviationNumber, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || EF.Functions.Collate(x.Description, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                    || db.Persons.IgnoreQueryFilters().Any(p => p.Id == x.Deviation.PersonId
                        && EF.Functions.Collate(p.FirstName + " " + p.LastName, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search))
                    || db.Accounts.IgnoreQueryFilters().Any(a => a.Id == x.Deviation.AccountId
                        && EF.Functions.Collate(a.Username, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search))
                    || db.BusinessApplications.IgnoreQueryFilters().Any(a => a.Id == x.Deviation.BusinessApplicationId
                        && EF.Functions.Collate(a.Name, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search))
                    || db.TechnicalRoles.IgnoreQueryFilters().Any(a => a.Id == x.Deviation.TechnicalRoleId
                        && (EF.Functions.Collate(a.Name, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                            || EF.Functions.Collate(a.Code, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)))
                    || db.TechnicalPermissions.IgnoreQueryFilters().Any(a => a.Id == x.Deviation.TechnicalPermissionId
                        && (EF.Functions.Collate(a.Name, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search)
                            || EF.Functions.Collate(a.Code, SqlServerTextSearch.SpanishAccentInsensitiveCollation).Contains(search))))
                : source.Where(x => x.Case.CaseNumber.Contains(search)
                    || x.Deviation.DeviationNumber.Contains(search) || x.Description.Contains(search)
                    || db.Persons.IgnoreQueryFilters().Any(p => p.Id == x.Deviation.PersonId
                        && (p.FirstName + " " + p.LastName).Contains(search))
                    || db.Accounts.IgnoreQueryFilters().Any(a => a.Id == x.Deviation.AccountId && a.Username.Contains(search))
                    || db.BusinessApplications.IgnoreQueryFilters().Any(a => a.Id == x.Deviation.BusinessApplicationId && a.Name.Contains(search))
                    || db.TechnicalRoles.IgnoreQueryFilters().Any(a => a.Id == x.Deviation.TechnicalRoleId
                        && (a.Name.Contains(search) || a.Code.Contains(search)))
                    || db.TechnicalPermissions.IgnoreQueryFilters().Any(a => a.Id == x.Deviation.TechnicalPermissionId
                        && (a.Name.Contains(search) || a.Code.Contains(search))));
        }
        var rows = source;
        if (query.View == "pending" || query.Unique)
            rows = source.Where(x => !source.Any(other => other.AccessDeviationCaseId == x.AccessDeviationCaseId
                && (other.EvidenceAt > x.EvidenceAt || other.EvidenceAt == x.EvidenceAt && other.Id > x.Id)));
        var metrics = query.View == "history" ? source : rows;
        var metricCounts = query.View == "pending" ? await ReadPendingCountsAsync(source, rows, ct)
            : await ReadCountsAsync(metrics, false, ct);
        // Pendientes ya eligió una sola evidencia por caso. Su COUNT es también
        // el total único; no volver a ejecutar el filtro sobre todas las detecciones.
        var detectionCount = metricCounts.Rows;
        var uniqueCount = query.View == "pending" ? detectionCount
            : await source.Select(x => x.AccessDeviationCaseId).Distinct().CountAsync(ct);
        var total = query.View == "pending" || query.Unique ? uniqueCount : detectionCount;
        var kpis = new AccessDeviationPageKpis(
            metricCounts.Pending, metricCounts.Critical, metricCounts.High, metricCounts.Unauthorized, metricCounts.Missing,
            query.View == "pending" ? uniqueCount : detectionCount, uniqueCount,
            metricCounts.Access, metricCounts.Account);
        var asc = query.Direction == "asc";
        IOrderedQueryable<AccessDeviationDetection> ordered = query.Sort switch
        {
            "deviationNumber" => asc ? rows.OrderBy(x => x.Case.CaseNumber) : rows.OrderByDescending(x => x.Case.CaseNumber),
            "deviationType" => asc ? rows.OrderBy(x => x.Deviation.DeviationType) : rows.OrderByDescending(x => x.Deviation.DeviationType),
            "application" => asc ? rows.OrderBy(x => db.BusinessApplications.IgnoreQueryFilters().Where(a => a.Id == x.Deviation.BusinessApplicationId).Select(a => a.Name).FirstOrDefault())
                : rows.OrderByDescending(x => db.BusinessApplications.IgnoreQueryFilters().Where(a => a.Id == x.Deviation.BusinessApplicationId).Select(a => a.Name).FirstOrDefault()),
            "severity" => asc
                ? rows.OrderBy(x => (query.View == "pending" ? x.Case.Severity : x.Severity) == "Critical" ? 4
                    : (query.View == "pending" ? x.Case.Severity : x.Severity) == "High" ? 3
                    : (query.View == "pending" ? x.Case.Severity : x.Severity) == "Medium" ? 2 : 1)
                : rows.OrderByDescending(x => (query.View == "pending" ? x.Case.Severity : x.Severity) == "Critical" ? 4
                    : (query.View == "pending" ? x.Case.Severity : x.Severity) == "High" ? 3
                    : (query.View == "pending" ? x.Case.Severity : x.Severity) == "Medium" ? 2 : 1),
            "status" => asc ? rows.OrderBy(x => x.Case.Status) : rows.OrderByDescending(x => x.Case.Status),
            "dueDate" => asc ? rows.OrderBy(x => x.Case.DueDate) : rows.OrderByDescending(x => x.Case.DueDate),
            "personAccount" => asc ? rows.OrderBy(x => db.Persons.IgnoreQueryFilters().Where(p => p.Id == x.Deviation.PersonId).Select(p => p.LastName).FirstOrDefault()
                    ?? db.Accounts.IgnoreQueryFilters().Where(a => a.Id == x.Deviation.AccountId).Select(a => a.Username).FirstOrDefault())
                : rows.OrderByDescending(x => db.Persons.IgnoreQueryFilters().Where(p => p.Id == x.Deviation.PersonId).Select(p => p.LastName).FirstOrDefault()
                    ?? db.Accounts.IgnoreQueryFilters().Where(a => a.Id == x.Deviation.AccountId).Select(a => a.Username).FirstOrDefault()),
            _ => asc ? rows.OrderBy(x => x.DetectedAt) : rows.OrderByDescending(x => x.DetectedAt)
        };
        page = Math.Min(page, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
        // Ordenar y saltar sólo claves; hidratar los textos e historias de los
        // pocos casos elegidos, no todas las filas anteriores a una página lejana.
        var selectedIds = await ordered.ThenBy(x => x.Id).Skip((page - 1) * size).Take(size).Select(x => x.Id).ToArrayAsync(ct);
        var selectedById = await db.AccessDeviationDetections.AsNoTracking().Where(x => selectedIds.Contains(x.Id))
            .Include(x => x.Deviation).Include(x => x.Case).ToDictionaryAsync(x => x.Id, ct);
        var selected = selectedIds.Where(selectedById.ContainsKey).Select(id => selectedById[id]).ToArray();
        var responses = (await boundary.ToResponsesAsync(selected.Select(x => x.Deviation).DistinctBy(x => x.Id).ToArray(), ct)).ToDictionary(x => x.Id);
        var runIds = selected.Select(x => x.CertificationCampaignRunId).OfType<long>().Distinct().ToArray();
        // Sólo se necesita la referencia pública. ToDictionaryAsync no proyecta
        // sus selectores en SQL y, sin Select, también descarga el alcance congelado.
        var runs = await db.CertificationCampaignRuns.IgnoreQueryFilters().Where(x => runIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId }).ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
        var reconciliationIds = selected.Select(x => x.AccessReconciliationRunId).OfType<long>().Distinct().ToArray();
        var reconciliations = await db.AccessReconciliationRuns.IgnoreQueryFilters().Where(x => reconciliationIds.Contains(x.Id))
            .Select(x => new { x.Id, x.PublicId })
            .ToDictionaryAsync(x => x.Id, x => x.PublicId, ct);
        return new(selected.Select(x => responses[x.Deviation.PublicId] with
        {
            CaseId = x.Case.PublicId, CaseNumber = x.Case.CaseNumber, DetectionId = x.PublicId,
            Category = x.Case.Category, Description = x.Description, Severity = query.View == "pending" ? x.Case.Severity : x.Severity,
            Status = x.Case.Status, FirstDetectedAt = x.Case.FirstDetectedAt, LastDetectedAt = x.Case.LastDetectedAt,
            DetectedAt = x.DetectedAt, EvidenceAt = x.EvidenceAt, ResolvedAt = x.Case.ResolvedAt, DetectionCount = x.Case.DetectionCount,
            CertificationCampaignRunId = x.CertificationCampaignRunId.HasValue ? runs.GetValueOrDefault(x.CertificationCampaignRunId.Value) : null,
            AccessReconciliationRunId = x.AccessReconciliationRunId.HasValue ? reconciliations.GetValueOrDefault(x.AccessReconciliationRunId.Value) : null
        }).ToArray(), total, page, size, query.View, kpis);
    }

    private sealed record DeviationCounts(int Rows, int Pending, int Critical, int High, int Unauthorized,
        int Missing, int Access, int Account);

    private static async Task<DeviationCounts> ReadPendingCountsAsync(IQueryable<AccessDeviationDetection> source,
        IQueryable<AccessDeviationDetection> rows, CancellationToken ct)
    {
        var total = await source.Select(x => x.AccessDeviationCaseId).Distinct().CountAsync(ct);
        return new(total, total,
            await rows.CountAsync(x => x.Case.Severity == "Critical", ct),
            await rows.CountAsync(x => x.Case.Severity == "High", ct),
            await rows.CountAsync(x => x.Deviation.DeviationType == AccessDeviationTypes.UnauthorizedAccess, ct),
            await rows.CountAsync(x => x.Deviation.DeviationType == AccessDeviationTypes.MissingRequiredAccess, ct),
            await rows.CountAsync(x => x.Case.Category == "Access", ct), await rows.CountAsync(x => x.Case.Category == "Account", ct));
    }

    private static async Task<DeviationCounts> ReadCountsAsync(IQueryable<AccessDeviationDetection> source, bool pendingSeverity, CancellationToken ct)
        => await source.GroupBy(_ => 1).Select(group => new DeviationCounts(
            group.Count(),
            group.Count(x => x.Case.Status == AccessDeviationStatuses.Open || x.Case.Status == AccessDeviationStatuses.InReview
                || x.Case.Status == AccessDeviationStatuses.PendingRemediation),
            group.Count(x => (pendingSeverity ? x.Case.Severity : x.Severity) == "Critical"),
            group.Count(x => (pendingSeverity ? x.Case.Severity : x.Severity) == "High"),
            group.Count(x => x.Deviation.DeviationType == AccessDeviationTypes.UnauthorizedAccess),
            group.Count(x => x.Deviation.DeviationType == AccessDeviationTypes.MissingRequiredAccess),
            group.Count(x => x.Case.Category == "Access"), group.Count(x => x.Case.Category == "Account")))
            .SingleOrDefaultAsync(ct) ?? new(0, 0, 0, 0, 0, 0, 0, 0);
}
