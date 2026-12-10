using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class PersonAccessExclusionService
{
    private static async Task<List<Candidate>> CandidatesAsync(SataxisDbContext db, ExclusionContext context,
        PersonAccessExclusion[] existing, CancellationToken ct)
    {
        var key = context.Key;
        var marker = key.New();
        var calculator = new EffectiveAccessCalculationService(db) { ProposedExclusions = [] };
        var raw = context.Inactive ? null : await calculator.CalculateExpectedForNewIdentityAsync(
            new Person { EmploymentStatus = "Active" }, context.At, context.Pair is long pair ? new(pair, null) : null,
            null, context.Agile, ct);
        var actual = key.Person == 0 ? null : await new EffectiveAccessCalculationService(db).CalculateAsync(key.Person, context.At, ct);
        var options = new List<Candidate>();
        if (key.Position.HasValue)
        {
            var general = await db.PositionLaborRoles.AsNoTracking()
                .Where(x => !x.IsDeleted && x.PositionId == key.Position && (x.Status == "" || x.Status == "Active" || x.Status == "Activo"))
                .Select(x => x.LaborRoleId).ToListAsync(ct);
            var contextual = await db.OrganizationUnitPositionLaborRoles.AsNoTracking()
                .Where(x => !x.IsDeleted && x.OrganizationUnitPositionId == context.Pair && (x.Status == "" || x.Status == "Active" || x.Status == "Activo")
                    && (x.ValidFrom == null || x.ValidFrom <= context.At) && (x.ValidTo == null || x.ValidTo > context.At))
                .Select(x => x.LaborRoleId).ToListAsync(ct);
            var ids = general.Concat(contextual).Concat(existing.Select(x => x.LaborRoleId).OfType<long>()).Distinct().ToArray();
            var labor = await db.LaborRoles.AsNoTracking().IgnoreQueryFilters().Where(x => ids.Contains(x.Id)).ToListAsync(ct);
            foreach (var role in labor)
            {
                var labels = new List<string>();
                if (general.Contains(role.Id)) labels.Add("General");
                if (contextual.Contains(role.Id)) labels.Add("Contextual");
                options.Add(new(new("LaborRole", role.PublicId), role.Id, role.Name, role.Code, null,
                    labels.ToArray(), [], !context.Inactive && !role.IsDeleted && labels.Count > 0 && role.Status is "Active" or "Activo" or ""));
            }
        }
        void Add(string type, IReadOnlyList<EffectiveTechnicalAccess>? available, IReadOnlyList<EffectiveTechnicalAccess>? observed)
        {
            foreach (var item in available ?? [])
            {
                var sources = item.ExpectedOrigins.Where(o => AccessExclusionRules.Matches(marker, o))
                    .Select(o => o.SourceName).Distinct().Order().ToArray();
                if (sources.Length == 0) continue;
                var other = observed?.FirstOrDefault(x => x.AccessId == item.AccessId)?.ExpectedOrigins
                    .Where(o => !AccessExclusionRules.Matches(marker, o)).Select(o => o.SourceName).Distinct().Order().ToArray() ?? [];
                var route = item.ExpectedOrigins.Where(o => AccessExclusionRules.Matches(marker, o)).Select(o =>
                {
                    var parent = o.ParentTechnicalRoleId.HasValue
                        ? raw?.Roles.FirstOrDefault(r => r.AccessId == o.ParentTechnicalRoleId)?.Name : null;
                    return parent is null ? o.SourceName : $"{o.SourceName} › {parent}";
                }).Distinct().Order().ToArray();
                options.Add(new(new(type, item.Id), item.AccessId, item.Name, item.Code, item.ApplicationName, route, other, true));
            }
        }
        Add("TechnicalRole", raw?.Roles, actual?.Roles);
        Add("TechnicalPermission", raw?.Permissions, actual?.Permissions);
        var missing = existing.Where(x => !options.Any(c => c.Is(x))).ToArray();
        if (missing.Length > 0)
        {
            var roles = missing.Select(x => x.TechnicalRoleId).OfType<long>().ToArray();
            var permissions = missing.Select(x => x.TechnicalPermissionId).OfType<long>().ToArray();
            foreach (var row in await db.TechnicalRoles.IgnoreQueryFilters().AsNoTracking().Where(x => roles.Contains(x.Id)).ToListAsync(ct))
                options.Add(new(new("TechnicalRole", row.PublicId), row.Id, row.Name, row.Code, null, [], [], false));
            foreach (var row in await db.TechnicalPermissions.IgnoreQueryFilters().AsNoTracking().Where(x => permissions.Contains(x.Id)).ToListAsync(ct))
                options.Add(new(new("TechnicalPermission", row.PublicId), row.Id, row.Name, row.Code, null, [], [], false));
        }
        return options.OrderBy(x => x.Name).ThenBy(x => x.Key.Id).ToList();
    }

    private static async Task<IReadOnlyList<AccessExclusionChange>> ChangesAsync(SataxisDbContext db, long person,
        PolicyAccessReconciliationScope proposed, PolicyAccessReconciliationScope delta,
        IReadOnlyList<Candidate> candidates, CancellationToken ct)
    {
        if (!proposed.HasTechnicalTargets) return [];
        var roles = await db.TechnicalRoles.AsNoTracking().Where(r => proposed.TechnicalRoleIds.Contains(r.Id))
            .Select(r => new { r.Id, r.Name, r.Code, App = r.BusinessApplicationId, Connector = r.ConnectorId,
                Application = r.BusinessApplication!.Name, Channel = r.Connector!.Name, IsRole = true }).ToArrayAsync(ct);
        var permissions = await db.TechnicalPermissions.AsNoTracking().Where(r => proposed.TechnicalPermissionIds.Contains(r.Id))
            .Select(r => new { r.Id, r.Name, r.Code, App = (long?)r.BusinessApplicationId, Connector = (long?)r.ConnectorId,
                Application = r.BusinessApplication!.Name, Channel = r.Connector!.Name, IsRole = false }).ToArrayAsync(ct);
        var recipients = await db.ApplicationConnectorAccountRecipients.AsNoTracking()
            .Where(x => !x.IsDeleted && x.PersonId == person && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
                && !x.AccountTechnicalConnection.IsDeleted && !x.AccountTechnicalConnection.Account!.IsDeleted
                && x.AccountTechnicalConnection.Account.PersonId == person && !x.BusinessApplicationConnector.IsDeleted)
            .Select(x => new { x.BusinessApplicationConnector.BusinessApplicationId, x.BusinessApplicationConnector.ConnectorId,
                x.AccountTechnicalConnection.Account!.Username }).ToListAsync(ct);
        return roles.Concat(permissions).OrderBy(x => x.Name).Select(x =>
        {
            var active = (x.IsRole ? delta.TechnicalRoleIds : delta.TechnicalPermissionIds).Contains(x.Id);
            var grant = (x.IsRole ? delta.GrantTechnicalRoleIds : delta.GrantTechnicalPermissionIds)?.Contains(x.Id) == true;
            var recipientsForTarget = recipients.Where(r => r.BusinessApplicationId == x.App && r.ConnectorId == x.Connector)
                .Select(r => r.Username).Distinct().Order().ToArray();
            var other = candidates.FirstOrDefault(c => c.Id == x.Id && c.Key.Kind == (x.IsRole ? "TechnicalRole" : "TechnicalPermission"));
            return new AccessExclusionChange(!active ? "Se conserva" : grant ? "Alta" : "Retiro",
                x.Name, x.Code, x.Application, x.Channel, recipientsForTarget, other?.OtherSources ?? []);
        }).ToArray();
    }

    public async Task<AccessExclusionPage> PageAsync(Guid personId, AccessExclusionFilter filter, CancellationToken ct)
    {
        var rows = await ListAsync(personId, ct);
        static string State(AccessExclusionRow row) => row.Withdraws ? "Retiro programado" : row.State;
        var culture = System.Globalization.CultureInfo.GetCultureInfo("es-AR").CompareInfo;
        var term = filter.Search?.Trim();
        var matches = rows.Where(r => (string.IsNullOrEmpty(filter.Origin) || filter.Origin == r.Origin)
            && (string.IsNullOrEmpty(filter.Kind) || filter.Kind == r.Kind)
            && (string.IsNullOrEmpty(filter.Context) || filter.Context == r.Context)
            && (string.IsNullOrEmpty(filter.State) || filter.State == State(r))
            && (string.IsNullOrEmpty(term) || culture.IndexOf($"{r.Name} {r.Code} {r.Context} {(r.Origin == "Position" ? "Puesto" : r.Origin)}",
                term, System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0)).ToArray();
        var ordered = filter.Descending ? matches.OrderByDescending(r => r.Name) : matches.OrderBy(r => r.Name);
        var size = Math.Clamp(filter.PageSize, 1, 100);
        var page = Math.Clamp(filter.Page, 1, Math.Max(1, (matches.Length + size - 1) / size));
        string[] Values(Func<AccessExclusionRow, string> selector) => rows.Select(selector).Distinct().Order().ToArray();
        return new(ordered.ThenBy(x => x.Context).ThenBy(x => x.Id).Skip((page - 1) * size).Take(size).ToArray(),
            page, matches.Length, rows.Count, rows.Count(x => x.Incident != null),
            Values(x => x.Origin), Values(x => x.Kind), Values(x => x.Context), Values(State),
            rows.Count == 0 ? [] : await SummariesAsync(personId, rows, ct))
        {
            ActiveOperations = filter.IncludeOperations ? await ActiveOperationsAsync(personId, ct) : []
        };
    }

    private async Task<IReadOnlyList<AccessExclusionSummary>> SummariesAsync(Guid personId,
        IReadOnlyList<AccessExclusionRow> rows, CancellationToken ct)
    {
        var person = await PersonAsync(personId, ct);
        var now = DateTimeOffset.UtcNow;
        var rules = await db.PersonAccessExclusions.AsNoTracking()
            .Where(r => r.PersonId == person && !r.IsDeleted && r.WithdrawsId == null).ToListAsync(ct);
        var byKey = rules.ToLookup(ExclusionKey.Of, r => r.PublicId);
        var byId = rows.ToDictionary(r => r.Id);
        var summaries = new List<AccessExclusionSummary>();
        void Add(Guid id, ExclusionKey key)
        {
            var related = byKey[key].Select(x => byId.GetValueOrDefault(x)).OfType<AccessExclusionRow>()
                .Where(r => r.State != "Programada" || r.AssignmentId == id).ToArray();
            if (related.Length == 0) return;
            summaries.Add(new(id, related.Length, related.Count(r => r.State == "Sin aporte actual"),
                related.Count(r => r.State == "Programada"),
                related.Count(r => r.Withdraws && r.AssignmentId == id)));
        }
        if (rules.Any(r => r.PositionId.HasValue))
        {
            var positions = await (from a in db.PersonOrganizationalAssignments.AsNoTracking()
                join p in db.OrganizationUnitPositions on a.OrganizationUnitPositionId equals p.Id
                where a.PersonId == person && !a.IsDeleted && (a.ValidTo == null || a.ValidTo > now)
                select new { a.PublicId, p.OrganizationUnitId, p.PositionId }).ToListAsync(ct);
            foreach (var a in positions)
                Add(a.PublicId, new(person, a.OrganizationUnitId, a.PositionId, null, null, null, null, null));
        }
        if (rules.Any(r => r.AgileRoleId.HasValue))
        {
            var agile = await db.PersonAgileRoleAssignments.AsNoTracking()
                .Where(a => a.PersonId == person && !a.IsDeleted && (a.EndDate == null || a.EndDate > now)
                    && (a.Status == "Active" || a.Status == "Activo" || a.Status == "Temporal")).ToListAsync(ct);
            foreach (var a in agile) Add(a.PublicId, ExclusionKey.Of(a));
        }
        return summaries;
    }

    public async Task<IReadOnlyList<AccessExclusionRow>> ListAsync(Guid personId, CancellationToken ct)
    {
        var person = await PersonAsync(personId, ct);
        var now = DateTimeOffset.UtcNow;
        var rows = await db.PersonAccessExclusions.AsNoTracking().Where(r => !r.IsDeleted && r.PersonId == person)
            .OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id)
            .Select(r => new
            {
                Row = r,
                Author = db.SysUsers.IgnoreQueryFilters().Where(u => u.Id == r.CreatedBySysUserId).Select(u => u.Username).FirstOrDefault(),
                Unit = db.OrganizationUnits.IgnoreQueryFilters().Where(x => x.Id == r.OrganizationUnitId).Select(x => x.Name).FirstOrDefault(),
                Position = db.Positions.IgnoreQueryFilters().Where(x => x.Id == r.PositionId).Select(x => x.Name).FirstOrDefault(),
                Agile = db.AgileRoles.IgnoreQueryFilters().Where(x => x.Id == r.AgileRoleId).Select(x => x.Name).FirstOrDefault(),
                Structure = db.AgileTribes.IgnoreQueryFilters().Where(x => x.Id == r.TribeId).Select(x => x.Name).FirstOrDefault()
                    ?? db.AgileSquads.IgnoreQueryFilters().Where(x => x.Id == r.SquadId).Select(x => x.Name).FirstOrDefault()
                    ?? db.AgileChapters.IgnoreQueryFilters().Where(x => x.Id == r.ChapterId).Select(x => x.Name).FirstOrDefault()
                    ?? db.AgileGuilds.IgnoreQueryFilters().Where(x => x.Id == r.GuildId).Select(x => x.Name).FirstOrDefault(),
                Labor = db.LaborRoles.IgnoreQueryFilters().Where(x => x.Id == r.LaborRoleId).Select(x => new { x.PublicId, x.Name, x.Code }).FirstOrDefault(),
                Role = db.TechnicalRoles.IgnoreQueryFilters().Where(x => x.Id == r.TechnicalRoleId).Select(x => new { x.PublicId, x.Name, x.Code }).FirstOrDefault(),
                Permission = db.TechnicalPermissions.IgnoreQueryFilters().Where(x => x.Id == r.TechnicalPermissionId).Select(x => new { x.PublicId, x.Name, x.Code }).FirstOrDefault(),
                FormalStart = db.PersonOrganizationalAssignments.Where(x => x.Id == r.PendingPositionAssignmentId)
                    .Select(x => (DateTimeOffset?)x.ValidFrom).FirstOrDefault(),
                Assignment = db.PersonOrganizationalAssignments.Where(x => x.Id == r.PendingPositionAssignmentId)
                    .Select(x => (Guid?)x.PublicId).FirstOrDefault() ?? db.PersonAgileRoleAssignments.Where(x => x.Id == r.PendingAgileAssignmentId)
                    .Select(x => (Guid?)x.PublicId).FirstOrDefault()
            }).ToListAsync(ct);
        if (rows.Count == 0) return [];
        var pendingAgile = rows.Select(x => x.Row.PendingAgileAssignmentId).OfType<long>().Distinct().ToArray();
        var starts = await AgileEnterpriseService.ReadAssignmentStartsAsync(db, person, pendingAgile, ct);
        var current = await AccessExclusionRules.AtAsync(db, person, now, ct);
        var raw = await new EffectiveAccessCalculationService(db) { ProposedExclusions = [] }.CalculateAsync(person, now, ct);
        var actual = await new EffectiveAccessCalculationService(db).CalculateAsync(person, now, ct);
        var impact = await ExclusionImpact.ResolveAsync(db, actual, ct);
        var result = new List<AccessExclusionRow>();
        foreach (var item in rows.Where(x => x.Row.WithdrawsId is null))
        {
            var r = item.Row;
            var key = ExclusionKey.Of(r);
            var target = item.Labor ?? item.Role ?? item.Permission;
            if (target is null) continue;
            var withdrawal = rows.FirstOrDefault(x => x.Row.WithdrawsId == r.Id);
            var applied = current.Any(x => x.Id == r.Id);
            if (!applied && withdrawal is not null) continue;
            var scheduled = !applied && item.Assignment.HasValue;
            var contributes = raw is not null && raw.Roles.Concat(raw.Permissions).Any(x =>
                (r.LaborRoleId.HasValue || x.Id == target.PublicId) && x.ExpectedOrigins.Any(o =>
                    AccessExclusionRules.Matches(r, o) && (!r.LaborRoleId.HasValue || o.LaborRoleId == r.LaborRoleId)));
            var state = scheduled ? "Programada" : contributes ? "Aplicada" : "Sin aporte actual";
            var warning = r.TechnicalPermissionId is long pid && impact.Blocked.TryGetValue(pid, out var parent)
                ? $"El rol físico {parent} incluye este permiso. Revise la composición." : null;
            var derived = raw?.Roles.Concat(raw.Permissions).Where(x => r.LaborRoleId.HasValue && x.ExpectedOrigins.Any(o =>
                o.LaborRoleId == r.LaborRoleId && AccessExclusionRules.Matches(r, o))).Select(x => x.Id).ToHashSet() ?? [];
            var otherSources = actual?.Roles.Concat(actual.Permissions)
                .Where(x => x.Id == target.PublicId || derived.Contains(x.Id)).SelectMany(x => x.ExpectedOrigins)
                .Where(o => !AccessExclusionRules.Matches(r, o)).Select(o => o.SourceName).Distinct().Order().ToArray() ?? [];
            result.Add(new(r.PublicId, key.Origin, withdrawal?.Assignment ?? item.Assignment, $"{item.Unit ?? item.Structure} / {item.Position ?? item.Agile}",
                item.Labor != null ? "LaborRole" : item.Role != null ? "TechnicalRole" : "TechnicalPermission",
                target.PublicId, target.Name, target.Code, state, r.Reason, item.Author ?? "Sistema", r.CreatedAt,
                (withdrawal?.Row.PendingAgileAssignmentId ?? item.Row.PendingAgileAssignmentId) is long aid
                    ? starts.GetValueOrDefault(aid) : withdrawal?.FormalStart ?? item.FormalStart, withdrawal != null, warning, otherSources));
        }
        return result;
    }
}
