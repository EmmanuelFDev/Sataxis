using System.Text.Json;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task<SqlProjectionSelection> SecurityNativeProjectionAsync(string code,
        IReadOnlyDictionary<string, string> filters, CancellationToken ct, bool exporting)
    {
        code = code.ToUpperInvariant();
        var entity = code switch { "LIST_SYS_USERS" => "SysUser", "LIST_SYS_GROUPS" => "SysGroup", _ => "SysRole" };
        var fields = new Dictionary<string, string>
        {
            ["__sort_id"] = "CONVERT(nvarchar(32),e.Id)", ["__public_id"] = "LOWER(CONVERT(nvarchar(36),e.PublicId))",
            ["nombre"] = "e.Name", ["estado"] = "CASE WHEN e.IsActive=1 THEN N'Activo' ELSE N'Inactivo' END",
            ["tareas_pendientes"] = "N''", ["__sort_governance"] = "N''"
        };
        var parameters = new Dictionary<string, object?>();
        var where = new List<string> { "e.IsDeleted=0" };
        var from = "sataxis." + entity + " e";
        if (entity == "SysUser")
        {
            from += " LEFT JOIN sataxis.Person p ON p.Id=e.PersonId";
            fields["nombre"] = ReportSqlUserPresentation("e.Username", "CONCAT(p.FirstName,N' ',p.LastName)", "Sin nombre de usuario");
            fields["usuario"] = fields["nombre"];
            fields["email"] = "COALESCE(NULLIF(TRIM(e.Email),N''),N'—')";
            fields["tipo"] = "CASE WHEN e.UserType=N'ExternalAd' THEN N'Active Directory' ELSE N'Interno' END";
            var memberships = "SELECT ur.SysRoleId FROM sataxis.SysUserRole ur WHERE ur.SysUserId=e.Id AND ur.IsDeleted=0 UNION "
                + "SELECT gr.SysRoleId FROM sataxis.SysUserGroup ug JOIN sataxis.SysGroupRole gr ON gr.SysGroupId=ug.SysGroupId AND gr.IsDeleted=0 WHERE ug.SysUserId=e.Id AND ug.IsDeleted=0";
            var roleName = "COALESCE(NULLIF(TRIM(r.Name),N''),r.Code)";
            fields["roles_asignados"] = "COALESCE((SELECT STRING_AGG(CONVERT(nvarchar(max)," + roleName + "),N' · ') WITHIN GROUP(ORDER BY "
                + roleName + " COLLATE Modern_Spanish_100_CI_AS,r.Id) FROM (" + memberships + ") m JOIN sataxis.SysRole r ON r.Id=m.SysRoleId AND r.IsDeleted=0),N'Sin roles')";
            var roleIds = (OptionalReportFilter(filters, "roleIds") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(value => Guid.TryParse(value, out var id) ? id : Guid.Empty).Where(id => id != Guid.Empty).Distinct().ToArray();
            if (roleIds.Length > 0)
            {
                parameters["@securityRoleIds"] = JsonSerializer.Serialize(roleIds);
                where.Add("EXISTS(SELECT 1 FROM (" + memberships + ") m JOIN sataxis.SysRole r ON r.Id=m.SysRoleId AND r.IsDeleted=0 JOIN OPENJSON(@securityRoleIds) j ON r.PublicId=TRY_CONVERT(uniqueidentifier,j.value))");
            }
        }
        else
        {
            fields["nombre"] = "COALESCE(NULLIF(TRIM(e.Name),N''),e.Code)";
            fields["codigo"] = "e.Code";
            if (entity == "SysGroup")
            {
                fields["origen"] = "COALESCE(NULLIF(TRIM(e.GroupSource),N''),N'—')";
                fields["creado"] = "CONVERT(nvarchar(48),e.CreatedAt,127)";
                fields["modificado"] = "CONVERT(nvarchar(48),COALESCE(e.UpdatedAt,e.CreatedAt),127)";
            }
            else
            {
                fields["tipo"] = "CASE WHEN e.IsSystemRole=1 THEN N'Sistema' ELSE N'Personalizado' END";
                from += " OUTER APPLY(SELECT COUNT_BIG(*) n FROM sataxis.SysUserRole ur WHERE ur.SysRoleId=e.Id AND ur.IsDeleted=0) uc"
                    + " OUTER APPLY(SELECT COUNT_BIG(*) n FROM sataxis.SysGroupRole gr WHERE gr.SysRoleId=e.Id AND gr.IsDeleted=0) gc";
                fields["asignaciones"] = "CONVERT(nvarchar(32),uc.n)+CASE WHEN uc.n=1 THEN N' usuario' ELSE N' usuarios' END+N' · '+CONVERT(nvarchar(32),gc.n)+CASE WHEN gc.n=1 THEN N' grupo' ELSE N' grupos' END";
            }
        }
        var active = NormalizeActiveInactiveFilter(filters);
        if (active.HasValue) { parameters["@securityActive"] = active.Value; where.Add("e.IsActive=@securityActive"); }
        var search = OptionalReportFilter(filters, "search")?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            parameters["@securitySearch"] = search;
            var searchFields = entity == "SysUser" ? new[] { fields["nombre"], "e.Username", "e.Email" } : ["e.Name", "e.Code"];
            where.Add("(" + string.Join(" OR ", searchFields.Select(field => "CHARINDEX(@securitySearch," + field + " COLLATE Modern_Spanish_100_CI_AI)>0")) + ")");
        }
        var requested = OptionalReportFilter(filters, "sortBy")?.ToLowerInvariant();
        var sort = requested switch
        {
            "email" or "correo" when entity == "SysUser" => "email", "usertype" or "tipo" when entity == "SysUser" => "tipo",
            "groupsource" or "origen" when entity == "SysGroup" => "origen", "createdat" or "creado" when entity == "SysGroup" => "creado",
            "updatedat" or "modificado" when entity == "SysGroup" => "modificado", "code" or "codigo" when entity == "SysRole" => "codigo",
            "status" or "estado" => "estado", "governance" or "tareas_pendientes" => "tareas_pendientes", _ => "nombre"
        };
        var primary = sort is "creado" or "modificado" ? "TRY_CONVERT(datetimeoffset," + ReportSqlName(sort) + ")" : null;
        var missing = sort is "email" or "origen" ? "NULLIF(" + ReportSqlName(sort) + ",N'') IS NULL OR " + ReportSqlName(sort) + "=N'—'" : null;
        var order = CanonicalListSqlOrder(sort, filters, primaryKey: primary, missing: missing);
        var query = "SELECT " + string.Join(',', fields.Select(pair => pair.Value + " AS " + ReportSqlName(pair.Key)))
            + " FROM " + from + " WHERE " + string.Join(" AND ", where);
        var extra = filters.Where(pair => pair.Key.StartsWith("field_", StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        var selection = SelectProjection(code, new(query, fields.Keys.ToArray(), order, DefaultStagedListAggregates(fields.Keys.ToArray())),
            extra.Where(pair => !IsGovernanceColumnFilter(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase), parameters);
        return await WithGovernanceProjectionAsync(code, entity, selection, filters, extra, exporting, ct);
    }
}
