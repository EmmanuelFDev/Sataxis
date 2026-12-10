using System.ComponentModel.DataAnnotations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task<SqlProjectionSelection> AgileNativeProjectionAsync(string code,
        IReadOnlyDictionary<string, string> filters, bool exporting, CancellationToken ct)
    {
        code = code.ToUpperInvariant();
        var entity = code switch
        {
            "LIST_AGILE_TRIBES" => "AgileTribe", "LIST_AGILE_SQUADS" => "AgileSquad",
            "LIST_AGILE_CHAPTERS" => "AgileChapter", "LIST_AGILE_GUILDS" => "AgileGuild",
            "LIST_AGILE_ROLES" => "AgileRole", "LIST_AGILE_ROLE_CONFIGURATIONS" => "AgileStructureRoleConfiguration",
            _ => throw new ArgumentException("El listado Agile no está disponible.")
        };
        var configuration = entity == "AgileStructureRoleConfiguration";
        var alias = configuration ? "cr" : "e";
        var fields = new Dictionary<string, string>
        {
            ["__sort_id"] = $"CONVERT(nvarchar(32),{alias}.Id)",
            ["__public_id"] = $"LOWER(CONVERT(nvarchar(36),{alias}.PublicId))",
            ["identidades_vigentes"] = "CONVERT(nvarchar(32),COALESCE(memberCounts.MemberCount,0))",
            ["tareas_pendientes"] = "N''", ["__sort_governance"] = "N''"
        };
        var from = "sataxis." + entity + " " + alias;
        var where = new List<string> { alias + ".IsDeleted=0" };
        var searchFields = new List<string>();
        var dimension = configuration ? "ConfigurationId" : entity == "AgileRole" ? "AgileRoleId" : entity[5..] + "Id";
        from += " LEFT JOIN EffectiveAgileMemberCounts memberCounts ON memberCounts.EntityId=" + alias + ".Id";
        if (configuration)
        {
            from += " JOIN sataxis.AgileRole r ON r.Id=cr.AgileRoleId AND r.IsDeleted=0"
                + " LEFT JOIN sataxis.ExecutionQueueItem task ON task.Id=cr.ExecutionQueueItemId AND task.IsDeleted=0"
                + " LEFT JOIN sataxis.AccessChangeEntitySnapshot snapshot ON snapshot.ExecutionQueueItemId=task.Id"
                + " AND snapshot.EntityType=N'AgileStructureRoleConfiguration' AND snapshot.EntityId=cr.Id AND snapshot.IsDeleted=0";
            fields["rol_agile"] = "r.Name";
            fields["codigo_rol_agile"] = "r.Code";
            fields["tipo_estructura"] = "cr.StructureType";
            fields["estructura"] = "COALESCE(" + AgileEffectiveAssignmentQuery.ConfigurationStructureNameSql + ",N'')";
            fields["estado"] = NativeLabel("COALESCE(" + AgileEffectiveAssignmentQuery.ConfigurationDisplayStatusSql + ",N'Activo')", NativeStatuses, StatusLabel);
            from += " CROSS APPLY (SELECT (SELECT COUNT(*) FROM sataxis.AgileStructureRoleTechnicalRole link JOIN sataxis.TechnicalRole technical ON technical.Id=link.TechnicalRoleId WHERE link.AgileStructureRoleConfigurationId=cr.Id) Roles,"
                + " (SELECT COUNT(*) FROM sataxis.AgileStructureRoleTechnicalPermission link JOIN sataxis.TechnicalPermission technical ON technical.Id=link.TechnicalPermissionId WHERE link.AgileStructureRoleConfigurationId=cr.Id) Permissions) technicalCounts";
            fields["acceso_tecnico"] = "CASE WHEN Roles=0 AND Permissions=0 THEN N'Ninguno' ELSE"
                + " CASE WHEN Roles>0 THEN CONVERT(nvarchar(32),Roles)+CASE WHEN Roles=1 THEN N' rol' ELSE N' roles' END ELSE N'' END"
                + " + CASE WHEN Roles>0 AND Permissions>0 THEN N' · ' ELSE N'' END"
                + " + CASE WHEN Permissions>0 THEN CONVERT(nvarchar(32),Permissions)+CASE WHEN Permissions=1 THEN N' permiso' ELSE N' permisos' END ELSE N'' END END";
            searchFields.AddRange(["r.Code", "r.Name", "(" + AgileEffectiveAssignmentQuery.ConfigurationStructureNameSql + ")"]);
        }
        else
        {
            fields["nombre"] = "e.Name"; fields["codigo"] = "e.Code";
            fields["estado"] = NativeLabel("e.Status", NativeStatuses, StatusLabel);
            searchFields.AddRange(["e.Code", "e.Name"]);
            if (entity == "AgileRole")
            {
                searchFields.Add("e.Description");
                fields["configuraciones"] = "CONVERT(nvarchar(32),(SELECT COUNT(*) FROM sataxis.AgileStructureRoleConfiguration config WHERE config.AgileRoleId=e.Id AND config.IsDeleted=0))";
            }
            else
            {
                var owner = entity switch { "AgileTribe" => "TribeOwner", "AgileChapter" => "ChapterLead", "AgileGuild" => "CommunityLead", _ => "ProductOwner" };
                from += " LEFT JOIN sataxis.Person p ON p.Id=e." + owner + "PersonId AND p.IsDeleted=0";
                string Owner(string person, string historical) => $"COALESCE({person}.FirstName+N' '+{person}.LastName,e.{historical}DisplayName,N'')";
                string Presented(string value) => $"CASE WHEN NULLIF({ReportSqlTrim(value)},N'') IS NULL THEN N'Sin responsable' ELSE {value} END";
                fields[entity == "AgileSquad" ? "dueno_producto" : "responsable"] = Presented(Owner("p", owner));
                if (entity == "AgileSquad")
                {
                    from += " LEFT JOIN sataxis.AgileTribe tribe ON tribe.Id=e.TribeId AND tribe.IsDeleted=0"
                        + " LEFT JOIN sataxis.Person tl ON tl.Id=e.TechnicalLeadPersonId AND tl.IsDeleted=0"
                        + " LEFT JOIN sataxis.Person fo ON fo.Id=e.FunctionalOwnerPersonId AND fo.IsDeleted=0";
                    fields["tribe"] = $"CASE WHEN NULLIF({ReportSqlTrim("tribe.Name")},N'') IS NULL THEN N'—' ELSE tribe.Name END";
                    fields["lider_tecnico"] = Presented(Owner("tl", "TechnicalLead"));
                    fields["responsable_funcional"] = Presented(Owner("fo", "FunctionalOwner"));
                }
            }
        }
        var parameters = new Dictionary<string, object?> { ["@effectiveAt"] = ReportReadScope.EffectiveAt ?? DateTimeOffset.UtcNow };
        var status = NormalizeAgileStatusFilter(filters);
        if (!string.IsNullOrWhiteSpace(status))
        {
            var normalized = status.ToLowerInvariant() switch
            {
                "active" or "activo" => "Activo", "inactive" or "inactivo" => "Inactivo",
                _ => throw new ValidationException("El filtro de estado debe ser Activo o Inactivo.")
            };
            where.Add(alias + ".Status=@agileStatus"); parameters["@agileStatus"] = normalized;
        }
        var search = OptionalReportFilter(filters, "search")?.Trim();
        if (!string.IsNullOrWhiteSpace(search))
        {
            // Mismo LIKE que el catálogo; los filtros de columna usan la semántica del Centro de Reportes.
            where.Add("(" + string.Join(" OR ", searchFields.Select(field => field + " LIKE N'%'+@agileSearch+N'%'")) + ")");
            parameters["@agileSearch"] = search;
        }
        var kind = OptionalReportFilter(filters, "structureType") ?? OptionalReportFilter(filters, "tipo_estructura");
        if (configuration && !string.IsNullOrWhiteSpace(kind))
        {
            parameters["@agileKind"] = SATAxis.Application.Agile.AgileStructureKinds.Normalize(kind);
            where.Add("cr.StructureType=@agileKind");
        }
        var direction = OptionalReportFilter(filters, "sortDir")?.Equals("desc", StringComparison.OrdinalIgnoreCase) == true ? "DESC" : "ASC";
        var requested = (OptionalReportFilter(filters, "sortBy") ?? "").Trim().ToLowerInvariant();
        var sort = configuration ? AgileRoleConfigurationListSortField(requested)
            : entity == "AgileRole" ? AgileRoleListSortField(requested) : AgileStructureListSortField(entity[5..], requested);
        var primary = sort switch
        {
            "code" => "codigo", "ownerName" => "responsable", "productOwnerName" => "dueno_producto",
            "technicalLeadName" => "lider_tecnico", "functionalOwnerName" => "responsable_funcional", "tribe" => "tribe",
            "memberCount" or "assignedPeople" => "TRY_CONVERT(int,identidades_vigentes)",
            "structureConfigurationCount" => "TRY_CONVERT(int,configuraciones)", "status" => "estado",
            "structureType" => "tipo_estructura", "structure" => "estructura", "agileRole" => "rol_agile", _ => "nombre"
        };
        if (fields.ContainsKey(requested) && !ReportRowOrdering.IsNumber(requested)) primary = ReportSqlName(requested);
        var tie = configuration ? "TRY_CONVERT(bigint,__sort_id)" : string.Join(',', new[] { "nombre", "codigo" }
            .Where(column => primary != column && primary != ReportSqlName(column)).Append("TRY_CONVERT(bigint,__sort_id)"));
        var order = requested is "governance" or "tareas_pendientes" ? CanonicalListSqlOrder("tareas_pendientes", filters, configuration ? "rol_agile" : "nombre")
            : $"{primary} {direction}," + tie;
        if (sort is "ownerName" or "productOwnerName" or "technicalLeadName" or "functionalOwnerName")
            order = $"CASE WHEN {primary}=N'Sin responsable' THEN 1 ELSE 0 END," + order;
        if (configuration && sort == "agileRole" && requested is not ("codigo_rol_agile" or "acceso_tecnico"))
            order = $"rol_agile {direction},codigo_rol_agile {direction}," + tie;
        if (configuration && sort == "structure") order = $"estructura {direction},tipo_estructura {direction}," + tie;
        var query = "SELECT " + string.Join(',', fields.Select(pair => pair.Value + " AS " + ReportSqlName(pair.Key)))
            + " FROM " + from + " WHERE " + string.Join(" AND ", where);
        var source = new SqlProjection(query, fields.Keys.ToArray(), order, DefaultStagedListAggregates(fields.Keys.ToArray()),
            CteDefinitions: AgileEffectiveAssignmentQuery.WithMemberCounts(dimension)[5..]);
        var extra = filters.Where(pair => pair.Key.StartsWith("field_", StringComparison.OrdinalIgnoreCase) || pair.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        var selection = SelectProjection(code, source, extra.Where(pair => !IsGovernanceColumnFilter(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase), parameters);
        return await WithGovernanceProjectionAsync(code, entity, selection, filters, extra, exporting, ct);
    }
}
