using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private string ReportSqlTable<TEntity>(string alias) where TEntity : class
    {
        var entity = _db.Model.FindEntityType(typeof(TEntity)) ?? throw new InvalidOperationException("No se encontró el modelo del reporte.");
        return $"{ReportSqlName(entity.GetSchema() ?? "sataxis")}.{ReportSqlName(entity.GetTableName()!)} {alias}";
    }

    private string ReportSqlReference<TEntity>(string from, string navigationName, string alias) where TEntity : class
    {
        var navigation = _db.Model.FindEntityType(typeof(TEntity))?.FindNavigation(navigationName)
            ?? throw new InvalidOperationException("No se encontró la relación del reporte.");
        var target = navigation.TargetEntityType;
        var dependent = navigation.IsOnDependent ? from : alias;
        var principal = navigation.IsOnDependent ? alias : from;
        var keys = navigation.ForeignKey.Properties.Zip(navigation.ForeignKey.PrincipalKey.Properties,
            (foreign, key) => $"{dependent}.{ReportSqlName(foreign.GetColumnName())}={principal}.{ReportSqlName(key.GetColumnName())}");
        return $" LEFT JOIN {ReportSqlName(target.GetSchema() ?? "sataxis")}.{ReportSqlName(target.GetTableName()!)} {alias} ON {string.Join(" AND ", keys)}";
    }

    private static string ReportSqlFirst(params string[] expressions) => expressions.Reverse().Aggregate("CONVERT(nvarchar(max),N'—')", (next, expression) =>
    {
        var trimmed = ReportSqlTrim(expression);
        var valid = $"CASE WHEN {ReportSqlUpper(trimmed)} IN(N'',N'—',N'-',N'NULL') THEN NULL ELSE {trimmed} END";
        return $"ISNULL({valid},{next})";
    });

    private sealed record ExpectedModelPageKey(long Id, bool IsRole);

    private string ExpectedTargetColumnType(string key)
    {
        int? Length<TEntity>(string property) => _db.Model.FindEntityType(typeof(TEntity))?.FindProperty(property)?.GetMaxLength();
        string Text(params int?[] limits) => limits.Any(limit => !limit.HasValue || limit <= 0 || limit > 4000)
            ? "nvarchar(max)" : $"nvarchar({Math.Max(64, limits.Max()!.Value)})";
        return key switch
        {
            "__kind" => "int NOT NULL",
            "__platform_id" => "nvarchar(36)",
            "plataforma_tecnica" => Text(Length<TechnicalPlatform>(nameof(TechnicalPlatform.Name))),
            "aplicacion" => Text(Length<BusinessApplication>(nameof(BusinessApplication.Name))),
            "acceso_esperado" or "rol_permiso" => Text(Length<TechnicalRole>(nameof(TechnicalRole.Name)), Length<TechnicalPermission>(nameof(TechnicalPermission.Name))),
            "conector" => Text(Length<Connector>(nameof(Connector.Name))),
            "tipo_conector" => Text(Length<TechnicalConnection>(nameof(TechnicalConnection.Type))),
            "criticidad" => Text(Length<TechnicalRole>(nameof(TechnicalRole.Criticality)), Length<TechnicalPermission>(nameof(TechnicalPermission.Criticality))),
            "objeto_tecnico" => Text(Length<TechnicalAccessResource>(nameof(TechnicalAccessResource.ExternalReference)),
                Length<TechnicalAccessResource>(nameof(TechnicalAccessResource.ResourcePath)), Length<TechnicalPermission>(nameof(TechnicalPermission.Code))),
            "alcance" or "tipo" or "tipo_acceso" or "mecanismo_asignacion" or "modo_aplicacion" or "requiere_aprobacion"
                or "dry_run" or "requerido" or "permitido" or "prohibido" or "fuente" or "estado" => "nvarchar(128)",
            _ => "nvarchar(max)"
        };
    }

    private async Task<SqlProjectionSelection> PrepareExpectedModelProjectionAsync(IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        var name = "#ExpectedTargets_" + Guid.NewGuid().ToString("N");
        var selection = ExpectedModelProjection(filters, from, to, targetTable: name, prepareTargets: true);
        async ValueTask Release()
        {
            try
            {
                await using var drop = ProjectionCommand("DROP TABLE IF EXISTS " + ReportSqlName(name), selection.Parameters);
                drop.CommandTimeout = 5;
                await drop.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch { /* El rollback o el cierre de conexión también retiran la temporal. */ }
        }
        try
        {
            // Sin parámetros: la temporal pertenece a la conexión, no al ámbito
            // interno de sp_executesql usado para ejecutar el INSERT parametrizado.
            await using (var create = ProjectionCommand(selection.Source.CreateTemporarySql!, new Dictionary<string, object?>()))
                await create.ExecuteNonQueryAsync(ct);
            await using var prepare = ProjectionCommand(selection.Source.PreparationSql!, selection.Parameters);
            await prepare.ExecuteNonQueryAsync(ct);
            return selection with { Release = Release };
        }
        catch { await Release(); throw; }
    }

    private async IAsyncEnumerable<Dictionary<string, string>> ReadExpectedModelPageAsync(SqlProjectionSelection selection,
        IReadOnlyDictionary<string, string> filters, DateTimeOffset? from, DateTimeOffset? to, IReadOnlyList<string> columns,
        long offset, int size, [EnumeratorCancellation] CancellationToken ct)
    {
        var keys = new List<ExpectedModelPageKey>(size);
        await foreach (var key in ReadProjectionRowsAsync(selection, ["__row_id", "__kind"], ct, offset, size))
            keys.Add(new(long.Parse(key["__row_id"], CultureInfo.InvariantCulture), key["__kind"] == "0"));
        if (keys.Count == 0) yield break;
        // La ventana elige claves antes de consultar comandos y demás detalles.
        // El archivo completo conserva su recorrido SQL secuencial.
        await using var page = ExpectedModelProjection(filters, from, to, keys);
        await foreach (var row in ReadProjectionRowsAsync(page, columns, ct)) yield return row;
    }

    private SqlProjectionSelection ExpectedModelProjection(IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, IReadOnlyList<ExpectedModelPageKey>? pageKeys = null,
        string? targetTable = null, bool prepareTargets = false)
    {
        var parameters = new Dictionary<string, object?>
        {
            ["@dateFrom"] = from, ["@dateTo"] = to,
            ["@laborRole"] = TryGuidFilter(filters, "labor_role_public_id"),
            ["@platform"] = TryGuidFilter(filters, "technical_platform_public_id")
        };
        if (pageKeys is not null)
        {
            parameters["@pageRoleIds"] = JsonSerializer.Serialize(pageKeys.Where(key => key.IsRole).Select(key => key.Id));
            parameters["@pagePermissionIds"] = JsonSerializer.Serialize(pageKeys.Where(key => !key.IsRole).Select(key => key.Id));
        }
        string Window(string parameter) => pageKeys is null ? string.Empty
            : $" AND x.Id IN(SELECT [Id] FROM OPENJSON({parameter}) WITH([Id] bigint '$'))";
        var root = "(SELECT x.Id,x.LaborRoleId,x.TechnicalRoleId TargetId,CAST(1 AS bit) IsRole,x.CreatedAt FROM "
            + ReportSqlTable<LaborRoleTechnicalRoleRequirement>("x") + " WHERE x.IsDeleted=0" + Window("@pageRoleIds")
            + " UNION ALL SELECT x.Id,x.LaborRoleId,x.TechnicalPermissionId,CAST(0 AS bit),x.CreatedAt FROM "
            + ReportSqlTable<LaborRoleTechnicalPermissionRequirement>("x") + " WHERE x.IsDeleted=0" + Window("@pagePermissionIds") + ") requirement";
        var laborJoin = " LEFT JOIN " + ReportSqlTable<LaborRole>("labor") + " ON labor.Id=requirement.LaborRoleId";
        var targetJoins = " LEFT JOIN " + ReportSqlTable<TechnicalRole>("role") + " ON requirement.IsRole=1 AND role.Id=requirement.TargetId"
            + " LEFT JOIN " + ReportSqlTable<TechnicalPermission>("permission") + " ON requirement.IsRole=0 AND permission.Id=requirement.TargetId"
            + " LEFT JOIN " + ReportSqlTable<Connector>("connector") + " ON connector.Id=CASE WHEN requirement.IsRole=1 THEN role.ConnectorId ELSE permission.ConnectorId END AND connector.IsDeleted=0"
            + ReportSqlReference<Connector>("connector", nameof(Connector.TechnicalConnection), "connection")
            + " LEFT JOIN " + ReportSqlTable<TechnicalPlatform>("platform") + " ON platform.Id=connection.TechnicalPlatformId"
            + " LEFT JOIN " + ReportSqlTable<BusinessApplication>("app") + " ON app.Id=CASE WHEN requirement.IsRole=1 THEN role.BusinessApplicationId ELSE permission.BusinessApplicationId END"
            + " LEFT JOIN " + ReportSqlTable<TechnicalAccessResource>("resource") + " ON resource.Id=permission.TechnicalAccessResourceId AND resource.IsDeleted=0";
        var joins = root + laborJoin + targetJoins;
        var operations = ReportSqlTable<TechnicalPermissionOperation>("op");
        var opWhere = "op.TechnicalPermissionId=permission.Id AND op.IsDeleted=0 AND op.Status=N'Active'";
        var material = "LOWER(CONCAT(permission.Action,N' ',resource.ResourceType,N' ',resource.ExternalReferenceType,N' ',resource.ExternalReference,N' ',connection.Type))";
        string Has(params string[] values) => "(" + string.Join(" OR ", values.Select(value => $"CHARINDEX({ReportSqlLiteral(value.ToUpperInvariant())},{ReportSqlUpper(material)})>0")) + ")";
        var mechanism = $"CASE WHEN {Has("active directory", "activedirectory", "ldap", "adgroup", "directorygroup", "grupo ad")} THEN N'Membresía en grupo de Active Directory'"
            + $" WHEN {Has("sql", "grant", "database", "schema", "rolemembership")} THEN N'Rol o permiso SQL'"
            + $" WHEN {Has("sap", "pfcg", "bapi", "authorization")} THEN N'Rol / perfil SAP'"
            + $" WHEN {Has("permission set", "permissionset", "rest", "api", "oauth")} THEN N'Permiso de aplicación mediante API'"
            + " WHEN connector.Id IS NOT NULL AND permission.Id IS NOT NULL THEN N'Acción ejecutada por conector' ELSE N'Asignación manual documentada' END";
        var severity = "CASE WHEN requirement.IsRole=1 THEN ISNULL(role.Criticality,N'Sin clasificar') ELSE ISNULL(permission.Criticality,N'Sin clasificar') END";
        var columns = new Dictionary<string, string>
        {
            ["__sort_id"] = "CASE WHEN requirement.IsRole=1 THEN N'role:' ELSE N'permission:' END+RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),requirement.Id),20)",
            ["__row_id"] = "requirement.Id",
            ["__kind"] = "CASE WHEN requirement.IsRole=1 THEN 0 ELSE 1 END", ["alcance"] = "N'Rol laboral'",
            ["puesto"] = "ISNULL(labor.Name,N'Rol laboral')", ["puesto_laboral"] = "N'—'", ["rol_laboral"] = "ISNULL(labor.Name,N'Rol laboral')",
            ["plataforma_tecnica"] = "ISNULL(platform.Name,N'—')", ["aplicacion"] = "ISNULL(app.Name,N'—')",
            ["tipo"] = "CASE WHEN requirement.IsRole=1 THEN N'Rol' ELSE N'Permiso' END",
            ["tipo_acceso"] = "CASE WHEN requirement.IsRole=1 THEN N'Rol' ELSE N'Permiso' END",
            ["acceso_esperado"] = "CASE WHEN requirement.IsRole=1 THEN ISNULL(role.Name,N'Rol') ELSE ISNULL(permission.Name,N'Permiso') END",
            ["rol_permiso"] = "CASE WHEN requirement.IsRole=1 THEN ISNULL(role.Name,N'Rol') ELSE ISNULL(permission.Name,N'Permiso') END",
            ["mecanismo_asignacion"] = mechanism,
            ["objeto_tecnico"] = ReportSqlFirst("resource.ExternalReference", "resource.ResourcePath", "permission.Code"),
            ["conector"] = "ISNULL(connector.Name,N'Sin conector configurado')", ["tipo_conector"] = "ISNULL(connection.Type,N'—')",
            ["modo_aplicacion"] = $"CASE WHEN NOT EXISTS(SELECT 1 FROM {operations} WHERE {opWhere}) THEN N'Sin operación configurada' WHEN EXISTS(SELECT 1 FROM {operations} WHERE {opWhere} AND op.ExecutionMode IN(N'Automatic',N'InheritConnector')) THEN N'Automático controlado' ELSE N'No disponible' END",
            ["requiere_aprobacion"] = "CASE WHEN permission.Id IS NULL THEN N'No' ELSE N'Según política aplicable' END",
            ["dry_run"] = "N'No aplica'", ["requerido"] = "N'Sí'", ["permitido"] = "N'Sí'", ["prohibido"] = "N'No'",
            ["criticidad"] = $"CASE {severity} WHEN N'Critical' THEN N'Crítica' WHEN N'High' THEN N'Alta' WHEN N'Medium' THEN N'Media' WHEN N'Low' THEN N'Baja' ELSE {ReportSqlValue(severity)} END",
            ["fuente"] = "N'Rol laboral'", ["estado"] = "N'Activo'",
            ["__labor_role_id"] = "LOWER(CONVERT(nvarchar(36),labor.PublicId))", ["__platform_id"] = "LOWER(CONVERT(nvarchar(36),platform.PublicId))"
        };
        foreach (var (key, type) in new[] { ("comando_consulta", "Query"), ("comando_alta", "Grant"), ("comando_baja", "Revoke"), ("comando_validacion", "Verify"), ("comando_reversion", "Rollback") })
            columns[key] = $"ISNULL((SELECT TOP(1) {ReportSqlFirst("op.CommandTemplate", "op.ExecutionMode")} FROM {operations} WHERE {opWhere} AND op.OperationType={ReportSqlLiteral(type)} ORDER BY op.Id),N'No configurado')";
        var predicates = new List<string> { "1=1" };
        if (from.HasValue) predicates.Add("requirement.CreatedAt>=@dateFrom");
        if (to.HasValue) predicates.Add("requirement.CreatedAt<=@dateTo");
        if (parameters["@laborRole"] is Guid) predicates.Add("labor.PublicId=@laborRole");
        var scope = string.Join(" AND ", predicates);
        string? preparation = null;
        string? createTemporary = null;
        if (targetTable is not null)
        {
            var contextColumns = new HashSet<string>(["__sort_id", "__row_id", "puesto", "rol_laboral", "puesto_laboral", "__labor_role_id"], StringComparer.OrdinalIgnoreCase);
            var targetColumns = columns.Keys.Where(key => !contextColumns.Contains(key)).ToArray();
            var unprepared = SelectProjection("EXPECTED_MODEL", new("", columns.Keys.ToArray(), "", new Dictionary<string, string>()), filters,
                new Dictionary<string, object?>(parameters));
            var selected = ResolveReportColumns("EXPECTED_MODEL", [columns.Keys.ToDictionary(key => key, _ => "—")], ReadSelectedColumns(filters));
            var needed = targetColumns.Where(key => selected.Contains(key, StringComparer.OrdinalIgnoreCase)
                || unprepared.Predicate.Contains(ReportSqlName(key), StringComparison.OrdinalIgnoreCase)
                || unprepared.Order.Contains(ReportSqlName(key), StringComparison.OrdinalIgnoreCase)
                || key is "criticidad" or "__kind" || key == "__platform_id" && parameters["@platform"] is Guid).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if (prepareTargets)
            {
                // Resolver cada acceso una sola vez, aunque miles de Roles Laborales
                // lo requieran. Los textos no seleccionados no se copian a tempdb.
                var targetValues = "requirement.TargetId AS [__target_id]," + string.Join(',', needed.Select(key => columns[key] + " AS " + ReportSqlName(key)));
                // CREATE INDEX separado no se admite dentro de Snapshot. Declarar
                // la clave junto con la tabla conserva índice y aislamiento.
                createTemporary = "CREATE TABLE " + ReportSqlName(targetTable) + "([__target_id] bigint NOT NULL,"
                    + string.Join(',', needed.Select(key => ReportSqlName(key) + " " + ExpectedTargetColumnType(key)))
                    + ",PRIMARY KEY CLUSTERED([__kind],[__target_id]));";
                preparation = "INSERT " + ReportSqlName(targetTable) + "([__target_id]," + string.Join(',', needed.Select(ReportSqlName)) + ") SELECT " + targetValues
                    + " FROM (SELECT DISTINCT requirement.IsRole,requirement.TargetId FROM " + root + laborJoin
                    + " WHERE " + scope + ") requirement" + targetJoins + ";";
            }
            foreach (var key in targetColumns) columns[key] = needed.Contains(key) ? "detail." + ReportSqlName(key) : "N'—'";
            joins = root + laborJoin + " INNER JOIN " + ReportSqlName(targetTable)
                + " detail ON detail.__target_id=requirement.TargetId AND detail.__kind=CASE WHEN requirement.IsRole=1 THEN 0 ELSE 1 END";
        }
        if (parameters["@platform"] is Guid) predicates.Add(targetTable is null ? "platform.PublicId=@platform" : "TRY_CONVERT(uniqueidentifier,detail.__platform_id)=@platform");
        var query = "SELECT " + string.Join(',', columns.Select(pair => pair.Value + " AS " + ReportSqlName(pair.Key))) + " FROM " + joins
            + " WHERE " + string.Join(" AND ", predicates);
        var aggregates = new Dictionary<string, string>
        {
            ["Reglas esperadas"] = "COUNT_BIG(*)", ["Requeridas"] = "COUNT_BIG(*)", ["Permitidas"] = "COUNT_BIG(*)", ["Prohibidas"] = "CAST(0 AS bigint)",
            ["Criticidad alta"] = "COUNT_BIG(CASE WHEN CHARINDEX(N'ALTA',UPPER([criticidad]))>0 OR CHARINDEX(N'CRÍTICA',UPPER([criticidad]))>0 OR CHARINDEX(N'HIGH',UPPER([criticidad]))>0 OR CHARINDEX(N'CRITICAL',UPPER([criticidad]))>0 THEN 1 END)"
        };
        return SelectProjection("EXPECTED_MODEL", new(query, columns.Keys.ToArray(), "[__kind],[__sort_id] COLLATE Latin1_General_100_BIN2", aggregates,
            PreparationSql: preparation, CreateTemporarySql: createTemporary), filters, parameters);
    }
}
