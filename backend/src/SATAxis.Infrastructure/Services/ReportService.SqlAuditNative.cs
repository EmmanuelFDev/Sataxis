using System.Globalization;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task<SqlProjectionSelection?> TryAuditNativeProjectionAsync(string code, IReadOnlyDictionary<string,string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct, bool exporting)
    {
        // Estas columnas se calculan mediante los formateadores de dominio. Cuando son
        // un criterio global, conservar el proveedor canónico hasta trasladar esa regla.
        var derived = new HashSet<string>("solicitado_por autor_motivo tarea_origen registro campos_modificados antes despues cambio detalle_tecnico".Split(' '),StringComparer.OrdinalIgnoreCase);
        foreach (var pair in filters.Where(x => !string.IsNullOrWhiteSpace(x.Value)))
        {
            var key = pair.Key.Trim();
            if (key.StartsWith("column_",StringComparison.OrdinalIgnoreCase)) key = key[7..];
            else if (key.StartsWith("field_",StringComparison.OrdinalIgnoreCase)) key = key[6..];
            else if (IsIgnoredFilter(key)) continue;
            if (derived.Contains(key) || !AuditProjectionColumns.Contains(key,StringComparer.OrdinalIgnoreCase)) return null;
        }
        var sort = OptionalReportFilter(filters,"sortBy")?.Trim().ToLowerInvariant();
        if (sort is not null && derived.Contains(sort)) return null;
        var roots = _db.AuditLogs.AsNoTracking().IgnoreQueryFilters().Where(x => !x.IsDeleted);
        if (code.Equals("AUD_ACTIVITY",StringComparison.OrdinalIgnoreCase)) roots = AuditLogApplicationService.ApplyBusinessVisibility(roots,false);
        if (from.HasValue) roots = roots.Where(x => x.Timestamp >= from.Value);
        if (to.HasValue) roots = roots.Where(x => x.Timestamp <= to.Value);
        await using var command = roots.CreateDbCommand();
        var parameters = command.Parameters.Cast<System.Data.Common.DbParameter>().ToDictionary(x => x.ParameterName,x => x.Value is DBNull ? null : x.Value);
        var zone = RequiredReportTimeZone().Id;
        if (TimeZoneInfo.TryConvertIanaIdToWindowsId(zone,out var windows)) zone = windows;
        parameters["@reportTimeZone"] = zone;
        static string ScalarValue(string expression) => $"CASE WHEN NULLIF({ReportSqlTrim(expression)},N'') IS NULL THEN N'—' ELSE {expression} END";
        string ResolveUsername(string historical) => "CASE WHEN NULLIF("+ReportSqlTrim(historical)+",N'') IS NULL THEN COALESCE(ui.Username,un.Username) ELSE "+historical+" END";
        var username = ResolveUsername("e.Username");
        var actor = ReportSqlUserPresentation(username,"CONCAT(p.FirstName,N' ',p.LastName)","Sistema");
        string ExactCases(string expression,IEnumerable<string> values,Func<string,string> format,string fallback)
            => "CASE "+string.Join(' ',values.Select(x => "WHEN "+expression+" COLLATE Latin1_General_100_BIN2="+ReportSqlLiteral(x)
                +" AND DATALENGTH("+expression+")=DATALENGTH("+ReportSqlLiteral(x)+") THEN "+ReportSqlLiteral(format(x))))+" ELSE "+fallback+" END";
        var message = $"CASE WHEN NULLIF({ReportSqlTrim("e.Message")},N'') IS NOT NULL THEN e.Message WHEN NULLIF({ReportSqlTrim("e.Justification")},N'') IS NOT NULL THEN e.Justification WHEN e.Result COLLATE Latin1_General_100_CI_AS=N'Failed' THEN N'La operación falló sin un mensaje funcional registrado. Use la correlación técnica para soporte.' ELSE N'—' END";
        var fields = AuditProjectionColumns.ToDictionary(x => x,_ => "N'—'",StringComparer.OrdinalIgnoreCase);
        fields["__sort_id"] = "RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),e.Id),20)";
        fields["__audit_timestamp"] = "e.Timestamp"; fields["__audit_id"] = "e.Id";
        fields["__audit_user_public_id"] = "e.SysUserPublicId"; fields["__audit_username"] = "e.Username";
        fields["__audit_result"] = "e.Result"; fields["__audit_module"] = "e.Module";
        fields["fecha"] = ReportSqlDate("e.Timestamp"); fields["usuario"] = actor;
        fields["categoria"] = $"CASE WHEN NULLIF({ReportSqlTrim("e.Category")},N'') IS NULL THEN N'Auditoría' ELSE e.Category END";
        fields["accion"] = ExactCases("e.Action",["CertificationProcessExecuted","ReportGenerated","ReportDeleted","RemediationExecuted","LoginSuccess","LoginFailed"],TranslateAuditAction,
            $"CASE WHEN NULLIF({ReportSqlTrim("e.Action")},N'') IS NULL THEN N'Acción registrada' ELSE e.Action END");
        string ResultValue(string expression) => ExactCases(expression,["Success","Completed","Failed"],TranslateResult,ScalarValue(expression));
        fields["resultado"] = ResultValue("e.Result");
        foreach (var (field,property) in new[] { ("modulo","Module"),("entidad","TargetEntityType"),("motivo","Justification"),("justificacion","Justification"),
            ("severidad","Severity"),("ip","IpAddress"),("ruta","RequestPath"),("metodo","HttpMethod"),("codigo","EventCode"),("error_code","ErrorCode"),
            ("fuente","Source"),("tipo_evento","EventType"),("correlacion_tecnica","CorrelationId") }) fields[field] = ScalarValue("e."+property);
        fields["mensaje"] = message;
        // El presentador común ya convierte un texto vacío en «—». Para una
        // búsqueda ordinaria no hace falta normalizarlo varias veces en SQL.
        fields["fuente"] = "e.Source";
        fields["detalle_error"] = $"CASE WHEN e.Result COLLATE Latin1_General_100_CI_AS=N'Failed' OR NULLIF({ReportSqlTrim("e.ErrorCode")},N'') IS NOT NULL THEN {fields["error_code"]}+N': '+({message}) ELSE N'—' END";
        var family = "1=1";
        if (code.Equals("AUD_LOGIN",StringComparison.OrdinalIgnoreCase))
            family = "("+string.Join(" OR ",new[] { ("Action",new[]{"login","auth","sesion","sesión"}),("EventType",new[]{"login","auth"}),("Category",new[]{"login","auth"}) }
                .SelectMany(pair => pair.Item2.Select(word => "CHARINDEX("+ReportSqlLiteral(word)+",e."+pair.Item1+" COLLATE Latin1_General_100_CI_AS)>0")))+")";
        string QueryFor(IReadOnlyDictionary<string,string> values,bool includeFamily=true) =>
            "SELECT "+string.Join(',',values.Select(x => x.Value+" AS "+ReportSqlName(x.Key)))+" FROM ("+command.CommandText+") e "
            +"LEFT JOIN sataxis.SysUser ui ON e.SysUserPublicId=ui.PublicId LEFT JOIN sataxis.SysUser un ON e.SysUserPublicId IS NULL AND e.Username=un.Username AND DATALENGTH(e.Username)=DATALENGTH(un.Username) "
            +"LEFT JOIN sataxis.Person p ON p.Id=COALESCE(ui.PersonId,un.PersonId) WHERE "+(includeFamily ? family : "1=1");
        var query=QueryFor(fields);
        var aggregates = new Dictionary<string,string> { ["Eventos"]="COUNT_BIG(*)",["Correctos"]="COUNT_BIG(CASE WHEN "+SqlPositiveReportValue("resultado")+" THEN 1 END)",
            ["Errores"]="COUNT_BIG(CASE WHEN "+SqlNegativeReportValue("resultado")+" THEN 1 END)",
            ["Usuarios"]="COUNT_BIG(DISTINCT CASE WHEN usuario<>N'—' THEN UPPER(usuario) COLLATE Latin1_General_100_BIN2 END)",
            ["Módulos"]="COUNT_BIG(DISTINCT CASE WHEN modulo<>N'—' THEN UPPER(modulo) COLLATE Latin1_General_100_BIN2 END)" };
        var source = new SqlProjection(query,fields.Keys.ToArray(),"__audit_timestamp DESC,__audit_id",aggregates,AuditProjectionColumns)
            { UnformattedTextColumns = new HashSet<string>(["fuente"],StringComparer.OrdinalIgnoreCase) };
        var selection = SelectProjection(code,source,filters,parameters);
        if (sort is null or "fecha")
        {
            var descending = sort is null || OptionalReportFilter(filters,"sortDir")?.Equals("desc",StringComparison.OrdinalIgnoreCase)==true;
            selection = selection with {
                Order = "__audit_timestamp "+(descending ? "DESC" : "ASC")+",__audit_id",
                ReversePageOrder = "__audit_timestamp "+(descending ? "ASC" : "DESC")+",__audit_id DESC"
            };
        }
        if (exporting) selection = await PrepareAuditExportKeysAsync(selection,ct);
        var summaryRows = selection.CanonicalKeysTable is { } exportKeys
            ? "WITH ReportRows AS (SELECT __audit_user_public_id,__audit_username,__audit_result,__audit_module FROM "+exportKeys+") "
            : ProjectionCte(selection);
        // Contar nombres formateados sobre todos los eventos produce agrupaciones muy
        // anchas y estimaciones excesivas. La temporal guarda sólo referencias distintas
        // del conjunto filtrado; sus estadísticas acotan el formato y DISTINCT final.
        // Todo el lote vive en el mismo RPC, incluso cuando SqlClient usa sp_executesql.
        var actorKeys = ReportSqlName("#AuditActorKeys_"+Guid.NewGuid().ToString("N"));
        var summaryGroups = ReportSqlName("#AuditSummaryGroups_"+Guid.NewGuid().ToString("N"));
        var summaryActor = ReportSqlUserPresentation(ResolveUsername("ak.__audit_username"),"CONCAT(p.FirstName,N' ',p.LastName)","Sistema");
        var actorCount = "(SELECT COUNT_BIG(DISTINCT CASE WHEN ca.actor<>N'—' THEN UPPER(ca.actor) COLLATE Latin1_General_100_BIN2 END) FROM "+actorKeys
            +" ak LEFT JOIN sataxis.SysUser ui ON ak.__audit_user_public_id=ui.PublicId "
            +"LEFT JOIN sataxis.SysUser un ON ak.__audit_user_public_id IS NULL AND ak.__audit_username=un.Username AND DATALENGTH(ak.__audit_username)=DATALENGTH(un.Username) "
            +"LEFT JOIN sataxis.Person p ON p.Id=COALESCE(ui.PersonId,un.PersonId) CROSS APPLY(SELECT "+summaryActor+" AS actor) ca)";
        var summary = "BEGIN TRY; CREATE TABLE "+actorKeys+"(__audit_user_public_id uniqueidentifier NULL,"
            +"__audit_username nvarchar(256) COLLATE DATABASE_DEFAULT NULL,INDEX IX_AuditActorKeys NONCLUSTERED(__audit_user_public_id)); "+summaryRows
            +"INSERT INTO "+actorKeys+" SELECT __audit_user_public_id,__audit_username COLLATE Latin1_General_100_BIN2 FROM ReportRows "
            +"GROUP BY __audit_user_public_id,__audit_username COLLATE Latin1_General_100_BIN2,DATALENGTH(__audit_username); "+summaryRows
            // Clasificar textos por evento repetía TRIM/UPPER/CASE millones de veces.
            // Agrupar valores originales conserva espacios/caso antes de aplicar la
            // misma presentación y ponderar cada indicador por su cantidad de eventos.
            +"SELECT __audit_result COLLATE Latin1_General_100_BIN2 AS __audit_result,"
            +"__audit_module COLLATE Latin1_General_100_BIN2 AS __audit_module,COUNT_BIG(*) AS Quantity INTO "+summaryGroups
            +" FROM ReportRows GROUP BY __audit_result COLLATE Latin1_General_100_BIN2,DATALENGTH(__audit_result),"
            +"__audit_module COLLATE Latin1_General_100_BIN2,DATALENGTH(__audit_module); "
            +"SELECT COALESCE(SUM(Quantity),0) AS [Total],COALESCE(SUM(Quantity),0) AS [Eventos],"
            +"COALESCE(SUM(CASE WHEN "+SqlPositiveReportValue("resultado")+" THEN Quantity ELSE 0 END),0) AS [Correctos],"
            +"COALESCE(SUM(CASE WHEN "+SqlNegativeReportValue("resultado")+" THEN Quantity ELSE 0 END),0) AS [Errores],"
            +actorCount+" AS [Usuarios],COUNT_BIG(DISTINCT CASE WHEN modulo<>N'—' THEN UPPER(modulo) COLLATE Latin1_General_100_BIN2 END) AS [Módulos]"
            +" FROM (SELECT sg.Quantity,"+ResultValue("sg.__audit_result")+" AS resultado,"+ScalarValue("sg.__audit_module")+" AS modulo FROM "+summaryGroups+" sg) formatted; "
            +"DROP TABLE "+summaryGroups+"; DROP TABLE "+actorKeys+"; END TRY BEGIN CATCH IF XACT_STATE()<>-1 BEGIN DROP TABLE IF EXISTS "+summaryGroups
            +"; DROP TABLE IF EXISTS "+actorKeys+"; END; THROW; END CATCH;";
        var exportColumns = ResolveReportColumns(code,ProjectionColumnDescriptors(selection),ReadSelectedColumns(filters));
        if (exporting && exportColumns.All(column => !derived.Contains(column)))
        {
            // Las celdas escalares ya tienen su presentación SQL canónica. Leerlas en
            // un solo cursor evita reconstruir eventos/JSON que el archivo no solicita.
            // Los filtros locales de fecha ya fueron aplicados al elegir las claves.
            // Transportar el instante ISO permite que el presentador común convierta
            // la zona una sola vez, sin repetir AT TIME ZONE por cada celda exportada.
            var scalarFields=new Dictionary<string,string>(fields) { ["fecha"]="CONVERT(nvarchar(48),e.Timestamp,127)" };
            var scalarSource = selection.Source with {
                Query = "SELECT n.*,k.Ordinal AS __export_ordinal FROM ("+QueryFor(scalarFields,includeFamily:false)+") n JOIN "+selection.CanonicalKeysTable
                    +" k ON k.AuditId=n.__audit_id",
                Columns = selection.Source.Columns.Concat(["__export_ordinal"]).ToArray()
            };
            return selection with { Source=scalarSource,Predicate="1=1",Order="__export_ordinal",SummarySql=summary,
                ExportOrdinalColumn="__export_ordinal" };
        }
        // La ventana sigue limitada por bytes y se reduce ante filas anchas.
        // Un máximo mayor evita repetir las lecturas auxiliares cada 512 eventos.
        return selection with { SummarySql = summary, RebuildRowsFromKeys = true, CanonicalWindowSize = 2048, PageEnricher = async (rows,token) => {
            if (rows.Count == 0) return;
            var ids = rows.Select(x => long.Parse(x["__sort_id"],CultureInfo.InvariantCulture)).ToArray();
            var canonical = await BuildAuditRowsAsync(code,new Dictionary<string,string>(),null,null,int.MaxValue,token,ids,includeDetails:false);
            var byId = canonical.ToDictionary(x => long.Parse(x["__sort_id"],CultureInfo.InvariantCulture));
            for (var i=0;i<rows.Count;i++) rows[i] = byId[ids[i]];
        }};
    }

    // La exportación recorre todo el conjunto: seleccionar y ordenar sus claves
    // una sola vez permite reutilizar los filtros costosos para KPIs y recorrido.
    // Se guardan claves y escalares acotados, nunca las celdas completas en .NET.
    private async Task<SqlProjectionSelection> PrepareAuditExportKeysAsync(SqlProjectionSelection selection,CancellationToken ct)
    {
        var table = ReportSqlName("#AuditExportKeys_"+Guid.NewGuid().ToString("N"));
        var previousRelease = selection.Release;
        async ValueTask Release()
        {
            try
            {
                await using var drop = ProjectionCommand("DROP TABLE IF EXISTS "+table+";",new Dictionary<string,object?>());
                drop.CommandTimeout=5; await drop.ExecuteNonQueryAsync(CancellationToken.None);
            }
            catch { /* El rollback o el cierre también eliminan la temporal sin ocultar el error original. */ }
            finally { if(previousRelease is not null) await previousRelease(); }
        }
        try
        {
            await using(var create=ProjectionCommand("CREATE TABLE "+table+"(Ordinal bigint NOT NULL PRIMARY KEY,RowKey nvarchar(128) NOT NULL,AuditId bigint NOT NULL,"
                +"__audit_user_public_id uniqueidentifier NULL,__audit_username nvarchar(256) COLLATE DATABASE_DEFAULT NULL,"
                +"__audit_result nvarchar(32) COLLATE DATABASE_DEFAULT NULL,__audit_module nvarchar(64) COLLATE DATABASE_DEFAULT NULL);",new Dictionary<string,object?>()))
                await create.ExecuteNonQueryAsync(ct);
            await using(var insert=ProjectionCommand(ProjectionCte(selection)+"INSERT INTO "+table
                +"(Ordinal,RowKey,AuditId,__audit_user_public_id,__audit_username,__audit_result,__audit_module) SELECT ROW_NUMBER() OVER(ORDER BY "+selection.Order
                +"),__sort_id,__audit_id,__audit_user_public_id,__audit_username,__audit_result,__audit_module FROM ReportRows;",selection.Parameters))
                await insert.ExecuteNonQueryAsync(ct);
            return selection with { CanonicalKeysTable=table,Release=Release };
        }
        catch { await Release(); throw; }
    }
}
