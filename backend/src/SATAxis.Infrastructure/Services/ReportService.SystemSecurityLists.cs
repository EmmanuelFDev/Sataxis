using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task<List<Dictionary<string, string>>> BuildSysUsersListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeActiveInactiveFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "title").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var roleFilterGuids = (OptionalReportFilter(filters, "roleIds") ?? string.Empty)
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(raw => Guid.TryParse(raw, out var id) ? id : Guid.Empty)
            .Where(id => id != Guid.Empty)
            .ToHashSet();

        var query = _db.SysUsers.AsNoTracking().IgnoreQueryFilters()
            .Where(user => !user.IsDeleted);
        if (selectedIds is not null) query = query.Where(user => selectedIds.Contains(user.Id));

        if (status.HasValue)
        {
            query = query.Where(user => user.IsActive == status.Value);
        }

        var users = await query
            .Select(user => new
            {
                user.Id,
                user.PublicId,
                user.Username,
                user.Email,
                user.UserType,
                user.IsActive,
                user.PersonId
            })
            .ToListAsync(cancellationToken);

        var personIds = users.Where(u => u.PersonId.HasValue).Select(u => u.PersonId!.Value).Distinct().ToArray();
        var personsById = personIds.Length == 0
            ? new Dictionary<long, string>()
            : (await _db.Persons.AsNoTracking().IgnoreQueryFilters()
                .Where(p => personIds.Contains(p.Id))
                .Select(p => new { p.Id, p.FirstName, p.LastName })
                .ToListAsync(cancellationToken))
                .ToDictionary(p => p.Id, p => $"{p.FirstName} {p.LastName}".Trim());

        var userIds = users.Select(u => u.Id).ToArray();
        var directUserRoles = userIds.Length == 0
            ? []
            : await _db.SysUserRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(ur => !ur.IsDeleted && userIds.Contains(ur.SysUserId))
                .Select(ur => new { ur.SysUserId, ur.SysRoleId })
                .ToListAsync(cancellationToken);

        var userGroups = userIds.Length == 0
            ? []
            : await _db.SysUserGroups.AsNoTracking().IgnoreQueryFilters()
                .Where(ug => !ug.IsDeleted && userIds.Contains(ug.SysUserId))
                .Select(ug => new { ug.SysUserId, ug.SysGroupId })
                .ToListAsync(cancellationToken);

        var groupIds = userGroups.Select(ug => ug.SysGroupId).Distinct().ToArray();
        var groupRoles = groupIds.Length == 0
            ? []
            : await _db.SysGroupRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(gr => !gr.IsDeleted && groupIds.Contains(gr.SysGroupId))
                .Select(gr => new { gr.SysGroupId, gr.SysRoleId })
                .ToListAsync(cancellationToken);

        var allRoleIds = directUserRoles.Select(x => x.SysRoleId)
            .Concat(groupRoles.Select(x => x.SysRoleId))
            .Distinct()
            .ToArray();

        var rolesById = allRoleIds.Length == 0
            ? new Dictionary<long, (Guid PublicId, string Name, string Code)>()
            : (await _db.SysRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(r => !r.IsDeleted && allRoleIds.Contains(r.Id))
                .Select(r => new { r.Id, r.PublicId, r.Name, r.Code })
                .ToListAsync(cancellationToken))
                .ToDictionary(r => r.Id, r => (r.PublicId, Name: string.IsNullOrWhiteSpace(r.Name) ? r.Code : r.Name, r.Code));

        var groupRolesByGroup = groupRoles
            .GroupBy(x => x.SysGroupId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.SysRoleId).ToArray());

        var directRolesByUser = directUserRoles
            .GroupBy(x => x.SysUserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.SysRoleId).ToArray());

        var groupsByUser = userGroups
            .GroupBy(x => x.SysUserId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.SysGroupId).ToArray());

        var items = users
            .Select(user =>
            {
                var roleIdsForUser = new HashSet<long>(directRolesByUser.GetValueOrDefault(user.Id) ?? []);
                foreach (var gid in groupsByUser.GetValueOrDefault(user.Id) ?? [])
                {
                    foreach (var rid in groupRolesByGroup.GetValueOrDefault(gid) ?? [])
                    {
                        roleIdsForUser.Add(rid);
                    }
                }

                var assignedRoleEntries = roleIdsForUser
                    .Where(rid => rolesById.ContainsKey(rid))
                    .Select(rid => rolesById[rid])
                    .OrderBy(r => r.Name, StringComparer.Create(CultureInfo.GetCultureInfo("es-AR"), true))
                    .ToArray();

                var personName = user.PersonId.HasValue ? personsById.GetValueOrDefault(user.PersonId.Value) : null;
                var title = ReportUserPresentation.Format(user.Username, personName, "Sin nombre de usuario");

                return new
                {
                    user.Id,
                    user.PublicId,
                    Title = title,
                    user.Username,
                    user.Email,
                    TypeLabel = string.Equals(user.UserType, "ExternalAd", StringComparison.OrdinalIgnoreCase)
                        ? "Active Directory"
                        : "Interno",
                    AssignedRolePublicIds = assignedRoleEntries.Select(r => r.PublicId).ToHashSet(),
                    AssignedRolesLabel = assignedRoleEntries.Length == 0
                        ? "Sin roles"
                        : string.Join(" · ", assignedRoleEntries.Select(r => r.Name)),
                    user.IsActive,
                    StatusLabel = user.IsActive ? "Activo" : "Inactivo"
                };
            })
            .Where(item => roleFilterGuids.Count == 0 || item.AssignedRolePublicIds.Overlaps(roleFilterGuids))
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Title, search)
                || ContainsInsensitive(item.Username, search)
                || ContainsInsensitive(item.Email, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "email" or "correo" => CompareFormalOrgText(left.Email, right.Email, desc),
                "usertype" or "tipo" => CompareFormalOrgText(left.TypeLabel, right.TypeLabel, desc),
                "status" or "estado" => CompareFormalOrgText(left.StatusLabel, right.StatusLabel, desc),
                _ => CompareFormalOrgText(left.Title, right.Title, desc)
            };
            if (primary != 0) return primary;
            var byTitle = CompareFormalOrgText(left.Title, right.Title, false);
            return byTitle != 0 ? byTitle : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(SysUser),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Title,
            ["usuario"] = item.Title,
            ["email"] = string.IsNullOrWhiteSpace(item.Email) ? "—" : item.Email,
            ["roles_asignados"] = item.AssignedRolesLabel,
            ["tipo"] = item.TypeLabel,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildSysGroupsListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeActiveInactiveFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.SysGroups.AsNoTracking().IgnoreQueryFilters()
            .Where(group => !group.IsDeleted);
        if (selectedIds is not null) query = query.Where(group => selectedIds.Contains(group.Id));

        if (status.HasValue)
        {
            query = query.Where(group => group.IsActive == status.Value);
        }

        var items = (await query
            .Select(group => new
            {
                group.Id,
                group.PublicId,
                group.Code,
                group.Name,
                group.GroupSource,
                group.IsActive,
                group.CreatedAt,
                group.UpdatedAt
            })
            .ToListAsync(cancellationToken))
            .Select(group => new
            {
                group.Id,
                group.PublicId,
                Name = string.IsNullOrWhiteSpace(group.Name) ? group.Code : group.Name,
                group.Code,
                group.GroupSource,
                group.IsActive,
                StatusLabel = group.IsActive ? "Activo" : "Inactivo",
                group.CreatedAt,
                group.UpdatedAt
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Code, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "groupsource" or "origen" => CompareFormalOrgText(left.GroupSource, right.GroupSource, desc),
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
            nameof(SysGroup),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["origen"] = string.IsNullOrWhiteSpace(item.GroupSource) ? "—" : item.GroupSource,
            ["creado"] = FormatDate(item.CreatedAt),
            ["modificado"] = FormatDate(item.UpdatedAt ?? item.CreatedAt),
            ["__sort_creado"] = item.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
            ["__sort_modificado"] = (item.UpdatedAt ?? item.CreatedAt).ToString("O", CultureInfo.InvariantCulture),
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private async Task<List<Dictionary<string, string>>> BuildSysRolesListRowsAsync(
        IReadOnlyDictionary<string, string> filters,
        int limit,
        CancellationToken cancellationToken,
        long[]? selectedIds = null
    )
    {
        var requestedLimit = limit <= 0 ? int.MaxValue : limit;
        var search = OptionalReportFilter(filters, "search")?.Trim();
        var status = NormalizeActiveInactiveFilter(filters);
        var sortBy = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var desc = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);

        var query = _db.SysRoles.AsNoTracking().IgnoreQueryFilters()
            .Where(role => !role.IsDeleted);
        if (selectedIds is not null) query = query.Where(role => selectedIds.Contains(role.Id));

        if (status.HasValue)
        {
            query = query.Where(role => role.IsActive == status.Value);
        }

        var roles = await query
            .Select(role => new
            {
                role.Id,
                role.PublicId,
                role.Code,
                role.Name,
                role.IsSystemRole,
                role.IsActive
            })
            .ToListAsync(cancellationToken);

        var roleIds = roles.Select(r => r.Id).ToArray();
        var userCounts = roleIds.Length == 0
            ? new Dictionary<long, int>()
            : await _db.SysUserRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(ur => !ur.IsDeleted && roleIds.Contains(ur.SysRoleId))
                .GroupBy(ur => ur.SysRoleId)
                .Select(g => new { RoleId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.RoleId, x => x.Count, cancellationToken);

        var groupCounts = roleIds.Length == 0
            ? new Dictionary<long, int>()
            : await _db.SysGroupRoles.AsNoTracking().IgnoreQueryFilters()
                .Where(gr => !gr.IsDeleted && roleIds.Contains(gr.SysRoleId))
                .GroupBy(gr => gr.SysRoleId)
                .Select(g => new { RoleId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.RoleId, x => x.Count, cancellationToken);

        var items = roles
            .Select(role =>
            {
                var usersCount = userCounts.GetValueOrDefault(role.Id, 0);
                var groupsCount = groupCounts.GetValueOrDefault(role.Id, 0);
                var usersText = usersCount == 1 ? "1 usuario" : $"{usersCount} usuarios";
                var groupsText = groupsCount == 1 ? "1 grupo" : $"{groupsCount} grupos";
                return new
                {
                    role.Id,
                    role.PublicId,
                    Name = string.IsNullOrWhiteSpace(role.Name) ? role.Code : role.Name,
                    role.Code,
                    TypeLabel = role.IsSystemRole ? "Sistema" : "Personalizado",
                    Assignments = $"{usersText} · {groupsText}",
                    StatusLabel = role.IsActive ? "Activo" : "Inactivo"
                };
            })
            .Where(item => string.IsNullOrWhiteSpace(search)
                || ContainsInsensitive(item.Name, search)
                || ContainsInsensitive(item.Code, search))
            .ToList();

        items.Sort((left, right) =>
        {
            var primary = sortBy switch
            {
                "status" or "estado" => CompareFormalOrgText(left.StatusLabel, right.StatusLabel, desc),
                "code" or "codigo" => CompareFormalOrgText(left.Code, right.Code, desc),
                _ => CompareFormalOrgText(left.Name, right.Name, desc)
            };
            if (primary != 0) return primary;
            var byName = CompareFormalOrgText(left.Name, right.Name, false);
            return byName != 0 ? byName : left.Id.CompareTo(right.Id);
        });

        var limited = items.Take(requestedLimit).ToList();
        var pendingByEntity = await LoadVisiblePendingOperationsAsync(
            nameof(SysRole),
            limited.ToDictionary(item => item.Id, item => item.PublicId),
            cancellationToken);

        return limited.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(CultureInfo.InvariantCulture),
            ["nombre"] = item.Name,
            ["codigo"] = item.Code,
            ["tipo"] = item.TypeLabel,
            ["asignaciones"] = item.Assignments,
            ["tareas_pendientes"] = pendingByEntity.GetValueOrDefault(item.Id) ?? string.Empty,
            ["estado"] = item.StatusLabel
        }).ToList();
    }

    private static bool? NormalizeActiveInactiveFilter(IReadOnlyDictionary<string, string> filters)
    {
        var raw = OptionalReportFilter(filters, "status")
            ?? OptionalReportFilter(filters, "statusFilter")
            ?? OptionalReportFilter(filters, "estado")
            ?? string.Empty;
        if (string.IsNullOrWhiteSpace(raw) || raw.Equals("all", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return raw.Trim().ToLowerInvariant() switch
        {
            "active" or "activo" or "true" => true,
            "inactive" or "inactivo" or "false" => false,
            _ => null
        };
    }
}
