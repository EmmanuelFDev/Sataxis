using System.Globalization;
using System.Runtime.CompilerServices;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private ReportWorkbookBuilder.CertificationDetailsStreams CertificationWorkbookStreams(SqlProjectionSelection selection, CancellationToken ct)
    {
        if (selection.RebuildRowsFromKeys)
        {
            if (selection.CertificationWorkbookSources is null)
                throw new InvalidOperationException("La selección de Certificación no conserva sus fuentes históricas.");
            return new(EmptyWorkbookRows(), EmptyWorkbookRows(), EmptyWorkbookRows(),
                selection.CertificationWorkbookSources(ct), DetailsFromMainRows: true);
        }
        IAsyncEnumerable<Dictionary<string, string>> Rows(string predicate, string keys) => ReadProjectionRowsAsync(
            selection with { Predicate = "(" + selection.Predicate + ") AND(" + predicate + ")" }, keys.Split(' '), ct);
        var snapshot = ReportSqlName(ReportWorkbookBuilder.CertificationCapabilitiesSnapshotKey);
        return new(
            // Prefiltro barato: el lector canónico sigue decidiendo si el JSON
            // contiene capacidades válidas. No se interpreta cada LOB en SQL.
            Rows(snapshot + " COLLATE Latin1_General_100_BIN2+NCHAR(31)<>N'[]'+NCHAR(31)", ReportWorkbookBuilder.CertificationCapabilitiesSnapshotKey
                + " persona legajo cuenta plataforma_tecnica aplicacion tipo_objetivo codigo_objetivo objetivo_certificable acceso estado_evidencia version_evaluacion"),
            Rows("__cert_workbook_orphan=N'1'", "tipo_fila plataforma_tecnica aplicacion cuenta acceso resultado hallazgo severidad evidencia"),
            Rows("__cert_workbook_finding=N'1'", "tipo_fila plataforma_tecnica aplicacion persona legajo cuenta acceso resultado resultado_codigo hallazgo severidad accion_recomendada"),
            ReadCertificationWorkbookSourcesAsync(selection, ct));
    }

    private static async IAsyncEnumerable<Dictionary<string, string>> EmptyWorkbookRows()
    {
        await Task.CompletedTask;
        yield break;
    }

    private async IAsyncEnumerable<Dictionary<string, string>> ReadCertificationKeyWorkbookSourcesAsync(
        CertificationSqlState state, SqlProjectionSelection selection, [EnumeratorCancellation] CancellationToken ct)
    {
        // La deduplicación usa la clave numérica de ejecución. No agrupar el
        // texto de fuentes repetido en todas las evaluaciones del reporte.
        var sql = ProjectionCte(selection) + "SELECT LOWER(CONVERT(nvarchar(36),run.PublicId)),run.SourceNames FROM "
            + state.Table("RunMetadata") + " run WHERE EXISTS(SELECT 1 FROM ReportRows rr WHERE "
            + "TRY_CONVERT(bigint,rr.__cert_run_id)=run.Id) ORDER BY UPPER(CONVERT(nvarchar(36),run.PublicId)) COLLATE Latin1_General_100_BIN2,"
            + "UPPER(run.SourceNames) COLLATE Latin1_General_100_BIN2;";
        await using var command = ProjectionCommand(sql, selection.Parameters);
        await using var reader = await ReportReadBudget.ExecuteRowStreamAsync(command, ct);
        while (await reader.ReadAsync(ct))
            yield return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                { ["runId"] = reader.GetString(0), ["fuentes_ejecucion"] = reader.GetString(1) };
    }

    private async IAsyncEnumerable<Dictionary<string, string>> ReadCertificationWorkbookSourcesAsync(SqlProjectionSelection selection,
        [EnumeratorCancellation] CancellationToken ct)
    {
        // Se abre después de cerrar el lector de Resultados. SQL conserva la
        // deduplicación global sin un HashSet cuyo tamaño dependa del reporte.
        var sql = ProjectionCte(selection) + "SELECT runId,fuentes_ejecucion FROM(SELECT DISTINCT runId,fuentes_ejecucion FROM ReportRows) sources "
            + "ORDER BY UPPER(runId) COLLATE Latin1_General_100_BIN2,UPPER(fuentes_ejecucion) COLLATE Latin1_General_100_BIN2;";
        await using var command = ProjectionCommand(sql, selection.Parameters);
        await using var reader = await ReportReadBudget.ExecuteRowStreamAsync(command, ct);
        while (await reader.ReadAsync(ct))
            yield return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                { ["runId"] = reader.IsDBNull(0) ? "—" : reader.GetString(0), ["fuentes_ejecucion"] = reader.IsDBNull(1) ? "—" : reader.GetString(1) };
    }

    private static readonly string[] CertificationProjectionColumns = ("__sort_id __cert_item_id __cert_run_id __cert_phase __cert_created_at __cert_app_ordinal __cert_person_ordinal "
        + "__cert_reviewed __cert_without_deviation __cert_deviation __cert_not_evaluable __cert_remediated __cert_identity_key "
        + "__cert_workbook_orphan __cert_workbook_finding "
        + "estado campaña campaignName campaign_id campaignId runId run_id fuentes_ejecucion codigo_campaña item tipo_fila persona legajo email unidad_organizativa "
        + "puesto_laboral posiciones_laborales roles_laborales jerarquias_organizativas cuenta conector origen_acceso plataforma_tecnica aplicacion acceso rol_permiso "
        + "tipo_acceso tipo_objetivo codigo_objetivo objetivo_certificable modo_materializacion alcance_consulta rol_solicitado cantidad_cuentas_evaluadas "
        + "cantidad_capacidades_efectivas capacidades_efectivas estado_evidencia motivo_cobertura version_evaluacion resultado resultado_codigo hallazgo severidad "
        + "estado_tecnico accion_recomendada estado_remediacion evidencia inicio_ejecucion fin_ejecucion creado finalizacion_tecnica decision justificacion").Split(' ');

    private async Task<SqlProjectionSelection> CertificationProjectionAsync(IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct, bool exporting, string? exportFormat)
    {
        if (filters.TryGetValue("sortBy", out var requestedSort) && !string.IsNullOrWhiteSpace(requestedSort))
            ReportRowOrdering.EnsureSortable("CERT_CAMPAIGN_RESULTS", requestedSort.Trim().ToLowerInvariant());
        var state = await PrepareCertificationKeysAsync(filters, from, to, ct);
        SqlProjectionSelection? items = null;
        try
        {
            await PrepareCertificationSourcesAsync(state, ct);
            await PrepareCertificationScopesAsync(state, ct);
            await PrepareCertificationRunMetadataAsync(state, ct);
            var keySelection = !exporting || exportFormat is "CSV" or "EXCEL"
                ? await TryCertificationKeyProjectionAsync(state, filters, from, to, ct) : null;
            if (keySelection is not null)
                return keySelection with { Release = () => DropCertificationTablesAsync(state) };
            items = await StageCanonicalProjectionAsync("CERT_CAMPAIGN_RESULTS", CertificationProjectionColumns,
                CertificationItemWindowsAsync(state, filters, from, to, ct), new Dictionary<string, string>(), "__sort_id", new Dictionary<string, string>(), ct);
            var itemTable = items.TemporaryTable ?? throw new InvalidOperationException("No se pudieron preparar los ítems de Certificación.");
            var capabilities = ReportSqlName(ReportWorkbookBuilder.CertificationCapabilitiesSnapshotKey);
            var coverage = CertificationCoverageExpressions();
            var coverageFrom = " FROM " + state.Table("Contexts") + " person JOIN " + state.Table("Applications") + " app ON app.RunId=person.RunId JOIN "
                + state.Table("RunMetadata") + " run ON run.Id=person.RunId WHERE NOT EXISTS(SELECT 1 FROM " + state.Table("Items")
                + " item WHERE item.RunId=person.RunId AND item.PersonId=person.PersonId AND(item.ApplicationId=app.ApplicationId OR(item.ApplicationId IS NULL AND app.ApplicationId IS NULL))"
                + " AND(item.PlatformId=app.PlatformId OR(item.PlatformId IS NULL AND app.PlatformId IS NULL)))";
            var query = "SELECT " + string.Join(',', CertificationProjectionColumns.Select(column => "item." + ReportSqlName(column)))
                + ",ISNULL(raw.EffectiveCapabilitiesSnapshotJson,N'[]') AS " + capabilities + " FROM " + itemTable + " item LEFT JOIN "
                + ReportSqlTable<CertificationItem>("raw") + " ON raw.Id=TRY_CONVERT(bigint,item.__cert_item_id) UNION ALL SELECT "
                + string.Join(',', CertificationProjectionColumns.Select(column => "CONVERT(" + CertificationTemporaryColumnType(column) + "," + coverage.GetValueOrDefault(column, "N'—'") + ") AS " + ReportSqlName(column)))
                + ",N'[]' AS " + capabilities + coverageFrom;
            var descriptors = new HashSet<string>(items.Source.DescriptorColumns ?? [], StringComparer.OrdinalIgnoreCase);
            await using (var check = ProjectionCommand("SELECT CASE WHEN EXISTS(SELECT 1" + coverageFrom + ") THEN 1 ELSE 0 END;", new Dictionary<string, object?>()))
                if (Convert.ToInt32(await check.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) != 0)
                    foreach (var column in coverage.Keys) descriptors.Add(column);
            // Reusar los predicados canónicos una vez por ítem al prepararlo.
            // SQL agrega hechos pequeños; no repite normalizaciones de texto LOB
            // en cada indicador ni por cada combinación de cobertura.
            string Count(string? flag = null) => "COUNT_BIG(CASE WHEN __cert_reviewed=N'1'"
                + (flag is null ? "" : " AND " + ReportSqlName(flag) + "=N'1'") + " THEN 1 END)";
            var aggregates = new Dictionary<string, string>
            {
                ["Ítems revisados"] = Count(), ["Sin desvíos"] = Count("__cert_without_deviation"), ["Con desvío"] = Count("__cert_deviation"),
                ["No evaluables"] = Count("__cert_not_evaluable"), ["% sin desvíos"] = "N'0%'", ["Remediaciones"] = Count("__cert_remediated"),
                ["Personas"] = "COUNT_BIG(DISTINCT CASE WHEN __cert_identity_key COLLATE Latin1_General_100_BIN2+NCHAR(31)<>N'—'+NCHAR(31) THEN __cert_identity_key COLLATE Latin1_General_100_BIN2+NCHAR(31) END)"
            };
            var order = "TRY_CONVERT(int,__cert_phase),TRY_CONVERT(datetimeoffset,__cert_created_at) DESC,"
                + "CASE WHEN __cert_phase=N'0' THEN __sort_id END COLLATE Latin1_General_100_BIN2,TRY_CONVERT(bigint,__cert_run_id),"
                + "TRY_CONVERT(bigint,__cert_app_ordinal),TRY_CONVERT(bigint,__cert_person_ordinal)";
            var columns = CertificationProjectionColumns.Concat([ReportWorkbookBuilder.CertificationCapabilitiesSnapshotKey]).ToArray();
            var selection = SelectProjection("CERT_CAMPAIGN_RESULTS", new(query, columns, order, aggregates, columns.Where(descriptors.Contains).ToArray()), filters, new Dictionary<string, object?>());
            if (filters.TryGetValue("sortBy", out var sort) && !string.IsNullOrWhiteSpace(sort))
                selection = selection with { Order = selection.Order + ",TRY_CONVERT(bigint,__cert_run_id),TRY_CONVERT(bigint,__cert_app_ordinal),TRY_CONVERT(bigint,__cert_person_ordinal)" };
            var stagedItems = items;
            return selection with { Release = async () => { await stagedItems.DisposeAsync(); await DropCertificationTablesAsync(state); } };
        }
        catch
        {
            if (items is not null) await items.DisposeAsync();
            await DropCertificationTablesAsync(state); throw;
        }
    }

    private async IAsyncEnumerable<List<Dictionary<string, string>>> CertificationItemWindowsAsync(CertificationSqlState state,
        IReadOnlyDictionary<string, string> filters, DateTimeOffset? from, DateTimeOffset? to, [EnumeratorCancellation] CancellationToken ct)
    {
        // El presupuesto de bytes reduce la ventana si la evidencia es ancha.
        // Un lote mayor evita miles de viajes para exportaciones de Ítems pequeños.
        long cursor = -1; var size = 512;
        while (true)
        {
            var (prepared, nextSize) = await CertificationWindowAsync(size, async take =>
            {
                var ids = new List<long>();
                await using (var command = ProjectionCommand($"SELECT TOP(@take) Id FROM {state.Table("Items")} WHERE Id>@cursor ORDER BY Id;",
                    new Dictionary<string, object?> { ["@take"] = take, ["@cursor"] = cursor }))
                await using (var reader = await ReportReadBudget.ExecuteReaderAsync(command, ct)) while (await reader.ReadAsync(ct)) ids.Add(reader.GetInt64(0));
                if (ids.Count == 0) return (Ids: ids, Rows: new List<Dictionary<string, string>>());
                var window = await ReadCertificationItemWindowAsync(state, ids.ToArray(), ct);
                var rows = await BuildCertificationRowsAsync(filters, from, to, int.MaxValue, ct, window);
                foreach (var row in rows)
                {
                    row["__cert_reviewed"] = !Value(row, "tipo_fila").Equals("Cobertura sin accesos aplicables", StringComparison.OrdinalIgnoreCase) ? "1" : "0";
                    row["__cert_without_deviation"] = IsCertificationWithoutDeviationResult(row) ? "1" : "0";
                    row["__cert_deviation"] = IsCertificationDeviationResult(row) ? "1" : "0";
                    row["__cert_not_evaluable"] = IsNotEvaluableCertificationResult(row) ? "1" : "0";
                    row["__cert_remediated"] = HasLinkedRemediation(row) ? "1" : "0";
                    row["__cert_identity_key"] = CertificationPersonIndicatorKey(row);
                    row["__cert_workbook_orphan"] = ReportWorkbookBuilder.IsOrphan(row) ? "1" : "0";
                    row["__cert_workbook_finding"] = ReportWorkbookBuilder.HasFinding(row) ? "1" : "0";
                }
                return (Ids: ids, Rows: rows);
            }, maximumSize: 2048);
            size = nextSize;
            if (prepared.Ids.Count == 0) yield break;
            yield return prepared.Rows; cursor = prepared.Ids[^1];
        }
    }

    private static string CertificationPersonIndicatorKey(Dictionary<string, string> row) =>
        DistinctPrimaryReportValues([row], "legajo", "persona").FirstOrDefault()?.ToUpperInvariant() ?? "—";

    // Sólo identificadores/fechas/banderas calculados. Los nombres y cuerpos
    // históricos mantienen su tipo de texto; no se mide aquí un cambio de esquema.
    private static string CertificationTemporaryColumnType(string column) => column switch
    {
        "__sort_id" => "nvarchar(128)",
        "__cert_item_id" or "__cert_run_id" or "__cert_phase" or "__cert_created_at" or "__cert_app_ordinal" or "__cert_person_ordinal" => "nvarchar(40)",
        "__cert_reviewed" or "__cert_without_deviation" or "__cert_deviation" or "__cert_not_evaluable" or "__cert_remediated"
            or "__cert_workbook_orphan" or "__cert_workbook_finding" => "nvarchar(1)",
        _ => "nvarchar(max)"
    };

    private static Dictionary<string, string> CertificationCoverageExpressions()
    {
        var available = "app.Available=1";
        var result = "CASE WHEN " + available + " THEN N'Sin accesos aplicables' ELSE N'No evaluable por falta de evidencia' END";
        var runId = "LOWER(CONVERT(nvarchar(36),run.PublicId))";
        var campaignId = "ISNULL(LOWER(CONVERT(nvarchar(36),run.CampaignPublicId)),N'—')";
        return new Dictionary<string, string>
        {
            ["__sort_id"] = "N'coverage:'+RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),run.Id),20)+N':'+RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),person.PersonId),20)+N':'+RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),app.ApplicationId),20)+N':'+ISNULL(RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),app.PlatformId),20),N'')",
            ["__cert_item_id"] = "N''", ["__cert_run_id"] = "run.Id", ["__cert_phase"] = "N'1'", ["__cert_created_at"] = "N''",
            ["__cert_app_ordinal"] = "app.Ordinal", ["__cert_person_ordinal"] = "person.Ordinal", ["estado"] = "run.StatusLabel",
            ["__cert_reviewed"] = "N'0'", ["__cert_identity_key"] = "person.IdentityKey",
            ["__cert_workbook_orphan"] = "N'0'", ["__cert_workbook_finding"] = "CASE WHEN app.Available=1 THEN N'0' ELSE N'1' END",
            ["campaña"] = "run.CampaignName", ["campaignName"] = "run.CampaignName", ["campaign_id"] = campaignId, ["campaignId"] = campaignId,
            ["runId"] = runId, ["run_id"] = runId, ["fuentes_ejecucion"] = "run.SourceNames", ["codigo_campaña"] = "run.CampaignCode",
            ["tipo_fila"] = "N'Cobertura sin accesos aplicables'", ["persona"] = "person.PersonName", ["legajo"] = ReportSqlValue("person.EmployeeNumber"),
            ["unidad_organizativa"] = "person.Organizations", ["puesto_laboral"] = "person.PrimaryPosition", ["posiciones_laborales"] = "person.Positions",
            ["roles_laborales"] = "person.LaborRoles", ["jerarquias_organizativas"] = "person.Hierarchies",
            ["origen_acceso"] = "N'—'", ["plataforma_tecnica"] = "app.PlatformName", ["aplicacion"] = "app.ApplicationName",
            ["acceso"] = "N'Sin accesos aplicables'", ["rol_permiso"] = "N'Sin accesos aplicables'", ["tipo_acceso"] = "N'Cobertura'",
            ["tipo_objetivo"] = "N'Sin objetivo aplicable'", ["objetivo_certificable"] = "N'Sin accesos aplicables'", ["modo_materializacion"] = "N'No aplica'",
            ["alcance_consulta"] = "N'No aplica'", ["rol_solicitado"] = "N'No aplica'", ["cantidad_cuentas_evaluadas"] = "N'0'",
            ["cantidad_capacidades_efectivas"] = "N'0'", ["capacidades_efectivas"] = "N'Sin capacidades derivadas'",
            ["estado_evidencia"] = "CASE WHEN " + available + " THEN N'Disponible' ELSE N'Incompleta' END",
            ["motivo_cobertura"] = "CASE WHEN " + available + " THEN N'—' ELSE N'Fuente de evidencia incompleta' END", ["version_evaluacion"] = "run.EvaluationVersion",
            ["resultado"] = result, ["resultado_codigo"] = "CASE WHEN " + available + " THEN N'NotApplicable' ELSE N'NotEvaluable' END",
            ["hallazgo"] = "CASE WHEN " + available + " THEN N'Sin desvíos' ELSE N'Evidencia incompleta' END", ["estado_tecnico"] = result,
            ["accion_recomendada"] = "CASE WHEN " + available + " THEN N'No requiere acción' ELSE N'Reintentar la fuente de evidencia fallida' END",
            ["estado_remediacion"] = "N'Sin remediación'", ["evidencia"] = "CASE WHEN " + available + " THEN N'Ausencia de acceso confirmada por las fuentes asociadas' ELSE N'—' END",
            ["finalizacion_tecnica"] = "run.FinishedLabel", ["inicio_ejecucion"] = "run.StartedLabel", ["fin_ejecucion"] = "run.FinishedLabel", ["creado"] = "run.CreatedLabel"
        };
    }
}
