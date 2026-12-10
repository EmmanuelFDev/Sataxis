using System.Globalization;
using System.Text.Json;
using SATAxis.Application.Certification;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    // Las claves, el conteo y los indicadores no requieren convertir cada celda
    // del reporte. La página conserva el proyector canónico para su presentación.
    private async Task<SqlProjectionSelection?> TryCertificationKeyProjectionAsync(CertificationSqlState state,
        IReadOnlyDictionary<string, string> filters, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        string[] sortFields = ["persona", "legajo", "campaña", "inicio_ejecucion", "fin_ejecucion", "resultado"];
        var filterFields = sortFields.Concat(["item", "resultado_codigo", "estado", "estado_tecnico"]).ToArray();
        foreach (var (name, value) in filters.Where(pair => !string.IsNullOrWhiteSpace(pair.Value)))
        {
            var key = name.Trim().ToLowerInvariant();
            if (key == "sortby") { if (!sortFields.Contains(value, StringComparer.OrdinalIgnoreCase)) return null; continue; }
            if (key is "sortdir" or "selectedcolumns" or "columns" or "timezone" or "timezoneid"
                or "reporttimezone" or "customreportname" or "sourcecode" or "campaignname" or "limit" or "datefrom" or "dateto"
                or "runid" or "certificationcampaignrunid" or "run" or "campaignid" or "certificationcampaignid") continue;
            var explicitField = key.StartsWith("column_", StringComparison.Ordinal) || key.StartsWith("field_", StringComparison.Ordinal);
            if (key.StartsWith("column_", StringComparison.Ordinal)) key = key[7..];
            else if (key.StartsWith("field_", StringComparison.Ordinal)) key = key[6..];
            if (!filterFields.Contains(key, StringComparer.OrdinalIgnoreCase)) return null;
            if (!explicitField && ReportFilterColumnAliases.TryGetValue(key, out var aliases)
                && aliases.Any(alias => !filterFields.Contains(alias, StringComparer.OrdinalIgnoreCase))) return null;
        }
        var raw = ReportSqlTable<CertificationItem>("raw");
        var remediation = ReportSqlTable<AccessRemediationTask>("task");
        string[] comparisonCodes = [CertificationAccessComparisonResults.Compliant, CertificationAccessComparisonResults.NotApplicable,
            CertificationAccessComparisonResults.Missing, CertificationAccessComparisonResults.Excess, CertificationAccessComparisonResults.Forbidden,
            CertificationAccessComparisonResults.Orphan, CertificationAccessComparisonResults.Unmapped, CertificationAccessComparisonResults.NotEvaluable];
        var known = string.Join(',', comparisonCodes.Select(code => ReportSqlLiteral(code.ToUpperInvariant())));
        // El traductor canónico distingue la escritura exacta del código. Los
        // otros casos conocidos conservan su texto original, también en SQL.
        var outcome = "CASE raw.AccessComparisonResult COLLATE Latin1_General_100_BIN2 "
            + string.Join(' ', comparisonCodes.Select(code => "WHEN " + ReportSqlLiteral(code) + " THEN " + ReportSqlLiteral(TranslateCertificationComparisonResult(code))))
            + " ELSE raw.AccessComparisonResult END";
        // Validar el texto una vez por contexto, no una vez por evaluación.
        var invalidContext = "NULLIF(" + ReportSqlTrim("p.PersonName") + ",N'') IS NULL OR NULLIF(" + ReportSqlTrim("p.EmployeeNumber") + ",N'') IS NULL "
            + "OR UPPER(" + ReportSqlTrim("p.PersonName") + ") IN(N'—',N'-',N'NULL') OR UPPER(" + ReportSqlTrim("p.EmployeeNumber") + ") IN(N'—',N'-',N'NULL')";
        var check = $"SELECT CASE WHEN EXISTS(SELECT 1 FROM {state.Table("Contexts")} p WHERE {invalidContext}) THEN 1 "
            + "WHEN EXISTS(SELECT 1 FROM " + state.Table("Contexts") + " GROUP BY RunId,PersonId HAVING COUNT_BIG(*)>1) THEN 1 "
            + $"WHEN EXISTS(SELECT 1 FROM {state.Table("Items")} i JOIN {raw} ON raw.Id=i.Id "
            + $"LEFT JOIN {remediation} ON task.Id=i.RemediationId WHERE raw.AccessComparisonResult IS NULL "
            + $"OR raw.AccessComparisonResult COLLATE Latin1_General_100_BIN2 LIKE N'%[^a-zA-Z]%' OR UPPER(raw.AccessComparisonResult) COLLATE Latin1_General_100_BIN2 NOT IN({known}) "
            + $"OR i.PersonId IS NULL OR NOT EXISTS(SELECT 1 FROM {state.Table("Contexts")} p WHERE p.RunId=i.RunId AND p.PersonId=i.PersonId) "
            + "OR(task.Id IS NOT NULL AND(task.Status IS NULL OR NULLIF(" + ReportSqlTrim("task.Status")
            + ",N'') IS NULL OR UPPER(task.Status) COLLATE Latin1_General_100_BIN2 IN(N'SIN REMEDIACIÓN',N'SIN REMEDIACION',N'—')))) THEN 1 "
            + "ELSE 0 END;";
        await using (var command = ProjectionCommand(check, new Dictionary<string, object?>()))
            if (Convert.ToInt32(await command.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture) != 0) return null;

        await using (var command = ProjectionCommand($"CREATE TABLE {state.Table("IdentityKeys")}(RunId bigint NOT NULL,PersonId bigint NOT NULL,RankValue bigint NULL,PRIMARY KEY(RunId,PersonId));",
            new Dictionary<string, object?>())) await command.ExecuteNonQueryAsync(ct);
        var identity = "IdentityKey COLLATE Latin1_General_100_BIN2+NCHAR(31)";
        await using (var command = ProjectionCommand($"INSERT INTO {state.Table("IdentityKeys")}(RunId,PersonId,RankValue) SELECT RunId,PersonId,"
            + $"CASE WHEN {identity}=N'—'+NCHAR(31) THEN NULL ELSE DENSE_RANK() OVER(ORDER BY {identity}) END FROM {state.Table("Contexts")};",
            new Dictionary<string, object?>())) await command.ExecuteNonQueryAsync(ct);

        var sortBy = filters.GetValueOrDefault("sortBy")?.Trim().ToLowerInvariant();
        var outcomeSort = sortBy == "resultado";
        var ordered = !string.IsNullOrEmpty(sortBy) && !outcomeSort;
        var columns = CertificationProjectionColumns.Concat(["__cert_identity_rank"])
            .Concat(ordered ? ["__cert_sort_missing", "__cert_sort_rank"] : Array.Empty<string>()).ToArray();
        var fields = columns.ToDictionary(column => column, _ => "N'—'", StringComparer.OrdinalIgnoreCase);
        var sortJoin = "";
        var coverageSortJoin = "";
        if (ordered)
        {
            var byPerson = sortBy is "persona" or "legajo";
            var sortExpression = sortBy switch
            {
                "persona" => "person.PersonName", "legajo" => "person.EmployeeNumber", "campaña" => "run.CampaignName",
                "inicio_ejecucion" => "run.StartedLabel", "fin_ejecucion" => "run.FinishedLabel",
                _ => throw new InvalidOperationException("El orden de claves de Certificación no está disponible.")
            };
            var text = ReportSqlTrim(sortExpression);
            var value = ReportRowOrdering.IsInstant(sortBy!) ? $"TRY_CONVERT(datetimeoffset,{text})"
                : $"REPLACE({text},NCHAR(31),N' · ') COLLATE Modern_Spanish_100_CI_AI";
            var missing = string.Join(',', ReportRowOrdering.MissingValues.Select(ReportSqlLiteral));
            var isMissing = $"NULLIF({text},N'') IS NULL OR {text} IN({missing}) OR {value} IS NULL";
            await using (var command = ProjectionCommand($"CREATE TABLE {state.Table("SortKeys")}(RunId bigint NOT NULL,PersonId bigint NOT NULL,IsMissing bit NOT NULL,RankValue bigint NOT NULL,PRIMARY KEY(RunId,PersonId));",
                new Dictionary<string, object?>())) await command.ExecuteNonQueryAsync(ct);
            var source = byPerson ? state.Table("Contexts") + " person" : state.Table("RunMetadata") + " run";
            var runId = byPerson ? "person.RunId" : "run.Id";
            var personId = byPerson ? "person.PersonId" : "CONVERT(bigint,0)";
            await using (var command = ProjectionCommand($"INSERT INTO {state.Table("SortKeys")}(RunId,PersonId,IsMissing,RankValue) "
                + $"SELECT {runId},{personId},CASE WHEN {isMissing} THEN 1 ELSE 0 END,"
                + $"CASE WHEN {isMissing} THEN CONVERT(bigint,0) ELSE DENSE_RANK() OVER(ORDER BY {value}) END FROM {source};", new Dictionary<string, object?>())) await command.ExecuteNonQueryAsync(ct);
            fields["__cert_sort_missing"] = "sortKey.IsMissing"; fields["__cert_sort_rank"] = "sortKey.RankValue";
            sortJoin = " JOIN " + state.Table("SortKeys") + " sortKey ON sortKey.RunId=i.RunId AND sortKey.PersonId=" + (byPerson ? "i.PersonId" : "0");
            coverageSortJoin = " JOIN " + state.Table("SortKeys") + " sortKey ON sortKey.RunId=person.RunId AND sortKey.PersonId=" + (byPerson ? "person.PersonId" : "0");
        }
        string Render(string column, string expression)
        {
            // Son claves internas de longitud conocida, no límites de los textos
            // de usuario. Un Ítem usa 26 caracteres y una clave de cobertura menos de 128.
            var type = column switch { "__sort_id" => "nvarchar(128)", "__cert_created_at" => "nvarchar(40)",
                "__cert_sort_missing" => "bit", "__cert_sort_rank" or "__cert_identity_rank" => "bigint",
                "resultado" or "estado_tecnico" => "nvarchar(64)", _ => "nvarchar(max)" };
            return "CONVERT(" + type + "," + expression + ") AS " + ReportSqlName(column);
        }
        fields["__sort_id"] = "N'item:'+RIGHT(REPLICATE(N'0',20)+CONVERT(nvarchar(20),i.Id),20)";
        fields["__cert_item_id"] = "i.Id"; fields["__cert_run_id"] = "i.RunId";
        fields["__cert_phase"] = "N'0'"; fields["__cert_created_at"] = "CONVERT(nvarchar(40),raw.CreatedAt,127)";
        fields["__cert_reviewed"] = "N'1'"; fields["__cert_identity_key"] = "ISNULL(person.IdentityKey,N'—')";
        fields["__cert_identity_rank"] = "identityKey.RankValue";
        fields["item"] = "raw.SequenceNumber"; fields["estado"] = "run.StatusLabel";
        fields["persona"] = ReportSqlTrim("person.PersonName"); fields["legajo"] = ReportSqlTrim("person.EmployeeNumber");
        fields["campaña"] = "run.CampaignName";
        fields["inicio_ejecucion"] = "run.StartedLabel"; fields["fin_ejecucion"] = "run.FinishedLabel";
        fields["resultado_codigo"] = "raw.AccessComparisonResult";
        fields["resultado"] = outcome; fields["estado_tecnico"] = outcome;
        fields["__cert_without_deviation"] = "CASE WHEN UPPER(raw.AccessComparisonResult) COLLATE Latin1_General_100_BIN2 IN(N'COMPLIANT',N'NOTAPPLICABLE') THEN N'1' ELSE N'0' END";
        fields["__cert_deviation"] = "CASE WHEN UPPER(raw.AccessComparisonResult) COLLATE Latin1_General_100_BIN2 IN(N'MISSING',N'EXCESS',N'FORBIDDEN',N'ORPHAN',N'UNMAPPED') THEN N'1' ELSE N'0' END";
        fields["__cert_not_evaluable"] = "CASE WHEN UPPER(raw.AccessComparisonResult) COLLATE Latin1_General_100_BIN2=N'NOTEVALUABLE' THEN N'1' ELSE N'0' END";
        fields["__cert_remediated"] = "CASE WHEN i.RemediationId IS NULL THEN N'0' ELSE N'1' END";
        var itemQuery = "SELECT " + string.Join(',', columns.Select(column => Render(column, fields[column])))
            + " FROM " + state.Table("Items") + " i JOIN " + raw + " ON raw.Id=i.Id JOIN " + state.Table("RunMetadata") + " run ON run.Id=i.RunId "
            + "JOIN " + state.Table("Contexts") + " person ON person.RunId=i.RunId AND person.PersonId=i.PersonId "
            + "JOIN " + state.Table("IdentityKeys") + " identityKey ON identityKey.RunId=i.RunId AND identityKey.PersonId=i.PersonId" + sortJoin;
        var coverage = CertificationCoverageExpressions();
        coverage["__cert_identity_rank"] = "identityKey.RankValue";
        if (ordered) { coverage["__cert_sort_missing"] = "sortKey.IsMissing"; coverage["__cert_sort_rank"] = "sortKey.RankValue"; }
        var coverageQuery = "SELECT " + string.Join(',', columns.Select(column => Render(column, coverage.GetValueOrDefault(column, "N'—'"))))
            + " FROM " + state.Table("Contexts") + " person JOIN " + state.Table("Applications") + " app ON app.RunId=person.RunId "
            + "JOIN " + state.Table("RunMetadata") + " run ON run.Id=person.RunId JOIN " + state.Table("IdentityKeys")
            + " identityKey ON identityKey.RunId=person.RunId AND identityKey.PersonId=person.PersonId" + coverageSortJoin + " WHERE NOT EXISTS(SELECT 1 FROM " + state.Table("Items")
            + " i WHERE i.RunId=person.RunId AND i.PersonId=person.PersonId AND(i.ApplicationId=app.ApplicationId OR(i.ApplicationId IS NULL AND app.ApplicationId IS NULL)) "
            + "AND(i.PlatformId=app.PlatformId OR(i.PlatformId IS NULL AND app.PlatformId IS NULL)))";
        string Count(string? flag = null) => "COUNT_BIG(CASE WHEN __cert_reviewed=N'1'"
            + (flag is null ? "" : " AND " + ReportSqlName(flag) + "=N'1'") + " THEN 1 END)";
        var aggregates = new Dictionary<string, string>
        {
            ["Ítems revisados"] = Count(), ["Sin desvíos"] = Count("__cert_without_deviation"), ["Con desvío"] = Count("__cert_deviation"),
            ["No evaluables"] = Count("__cert_not_evaluable"), ["% sin desvíos"] = "N'0%'", ["Remediaciones"] = Count("__cert_remediated"),
            ["Personas"] = "COUNT_BIG(DISTINCT __cert_identity_rank)"
        };
        var order = "TRY_CONVERT(int,__cert_phase),TRY_CONVERT(datetimeoffset,__cert_created_at) DESC,"
            + "CASE WHEN __cert_phase=N'0' THEN __sort_id END COLLATE Latin1_General_100_BIN2,TRY_CONVERT(bigint,__cert_run_id),"
            + "TRY_CONVERT(bigint,__cert_app_ordinal),TRY_CONVERT(bigint,__cert_person_ordinal)";
        var selection = SelectProjection("CERT_CAMPAIGN_RESULTS", new(itemQuery + " UNION ALL " + coverageQuery,
            columns, order, aggregates, CertificationProjectionColumns), filters, new Dictionary<string, object?>());
        if (ordered || outcomeSort)
        {
            var direction = filters.GetValueOrDefault("sortDir")?.Equals("desc", StringComparison.OrdinalIgnoreCase) == true ? "DESC" : "ASC";
            // Los resultados admitidos son etiquetas calculadas, no nombres de
            // usuario ni evidencia. Todos son no vacíos y tienen longitud conocida.
            var primary = outcomeSort ? $"resultado COLLATE Modern_Spanish_100_CI_AI {direction}"
                : $"__cert_sort_missing,__cert_sort_rank {direction}";
            selection = selection with { Order = primary + ",__sort_id COLLATE Latin1_General_100_BIN2,"
                + "TRY_CONVERT(bigint,__cert_run_id),TRY_CONVERT(bigint,__cert_app_ordinal),TRY_CONVERT(bigint,__cert_person_ordinal)" };
        }
        return selection with { RebuildRowsFromKeys = true, CanonicalWindowSize = 2048,
            CertificationWorkbookSources = token => ReadCertificationKeyWorkbookSourcesAsync(state, selection, token),
            PageEnricher = async (rows, token) =>
        {
            var ids = rows.Where(row => row["__sort_id"].StartsWith("item:", StringComparison.Ordinal))
                .Select(row => long.Parse(row["__sort_id"].AsSpan(5), CultureInfo.InvariantCulture)).ToArray();
            var rebuilt = ids.Length == 0 ? new List<Dictionary<string, string>>()
                : await BuildCertificationRowsAsync(filters, from, to, int.MaxValue, token,
                    await ReadCertificationItemWindowAsync(state, ids, token));
            var map = rebuilt.ToDictionary(row => row["__sort_id"], StringComparer.Ordinal);
            var coverageKeys = rows.Where(row => !row["__sort_id"].StartsWith("item:", StringComparison.Ordinal))
                .Select(row => row["__sort_id"]).ToArray();
            if (coverageKeys.Length > 0)
            {
                await using var command = ProjectionCommand("WITH CoverageRows AS(" + coverageQuery + ") SELECT "
                    + string.Join(',', CertificationProjectionColumns.Select(ReportSqlName)) + " FROM CoverageRows WHERE __sort_id IN(SELECT value FROM OPENJSON(@keys));",
                    new Dictionary<string, object?> { ["@keys"] = JsonSerializer.Serialize(coverageKeys) });
                await using var reader = await ReportReadBudget.ExecuteReaderAsync(command, token);
                while (await reader.ReadAsync(token))
                {
                    var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (var index = 0; index < reader.FieldCount; index++) row[reader.GetName(index)] = reader.IsDBNull(index) ? "—" : reader.GetString(index);
                    map.Add(row["__sort_id"], row);
                }
            }
            foreach (var row in rows)
            {
                var key = row["__sort_id"];
                if (!map.TryGetValue(key, out var full)) throw new InvalidOperationException("La página de Certificación perdió una clave de su instantánea.");
                row.Clear(); foreach (var pair in full) row.Add(pair.Key, pair.Value);
            }
        } };
    }
}
