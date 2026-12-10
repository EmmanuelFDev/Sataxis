using System.Data;
using System.Data.Common;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private void RequireBoundedSqlSource(string code)
    {
        if (_db.Database.IsSqlServer() && !code.Equals("PLATFORM_CHANGE_EVIDENCE", StringComparison.OrdinalIgnoreCase)
            && !HasSqlProjection(code) && !IsBoundedList(code))
            throw new ArgumentException("La fuente del reporte no dispone de un proveedor acotado. Seleccione una fuente del catálogo antes de ejecutarlo.");
    }

    private bool HasSqlProjection(string code) => _db.Database.IsSqlServer() && (IsBoundedFormalList(code) || IsBoundedAgile(code) || IsStagedSecurityList(code) || IsStagedTechnicalList(code) || IsStagedGovernanceList(code)
        || code.ToUpperInvariant() is "EXPECTED_MODEL" or "ORG_STRUCTURE" or "APPROVAL_HISTORY" or "SOD_CONFLICTS"
            or "AUD_ACTIVITY" or "AUD_LOGIN" or "LOAD_EVENTS" or "ORG_PERSONNEL_BY_POSITION" or "LIST_APPLICATIONS"
            or "LIST_ACCESS_CHANGE_TASKS" or "LIST_TECHNICAL_ROLES" or "LIST_TECHNICAL_PERMISSIONS" or "LIST_AGILE_OVERVIEW" or "LIST_PERSONS"
            or "ACCESS_BY_PERSON" or "ACCESS_BY_TECHNICAL_PLATFORM" or "CERT_DEVIATIONS" or "REMEDIATION" or "CERT_CAMPAIGN_RESULTS");

    private async Task<SqlProjectionSelection> CreateProjectionAsync(string code, IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct, bool exporting = false, string? exportFormat = null) => code.ToUpperInvariant() switch
    {
        "EXPECTED_MODEL" => exporting ? await PrepareExpectedModelProjectionAsync(filters, from, to, ct) : ExpectedModelProjection(filters, from, to),
        "ORG_STRUCTURE" => OrganizationStructureProjection(filters, from, to),
        "SOD_CONFLICTS" => SoDProjection(filters, from, to),
        "AUD_ACTIVITY" or "AUD_LOGIN" => await AuditProjectionAsync(code, filters, from, to, ct, exporting),
        "LOAD_EVENTS" => await LoadEventsProjectionAsync(filters, from, to, ct),
        "ORG_PERSONNEL_BY_POSITION" => await PersonnelProjectionAsync(filters, ct),
        "LIST_ORGANIZATION_UNITS" or "LIST_ORGANIZATION_UNIT_TYPES" or "LIST_BUSINESS_PROCESSES"
            or "LIST_COST_CENTERS" or "LIST_POSITIONS" or "LIST_LABOR_ROLES" => await FormalNativeProjectionAsync(code, filters, ct, exporting),
        "LIST_APPLICATIONS" => await TechnicalNativeProjectionAsync(code, filters, ct, exporting),
        "LIST_PERSONS" => await PersonsNativeProjectionAsync(filters, exporting, ct),
        "LIST_ACCESS_CHANGE_TASKS" => await ChangeTasksProjectionAsync(filters, ct),
        "LIST_TECHNICAL_ROLES" or "LIST_TECHNICAL_PERMISSIONS" => await TechnicalNativeProjectionAsync(code, filters, ct, exporting),
        "ACCESS_BY_PERSON" or "ACCESS_BY_TECHNICAL_PLATFORM" => await AccessProjectionAsync(code, filters, from, to, ct),
        "CERT_DEVIATIONS" or "REMEDIATION" => await RiskProjectionAsync(code, filters, from, to, ct, exporting),
        "CERT_CAMPAIGN_RESULTS" => await CertificationProjectionAsync(filters, from, to, ct, exporting, exportFormat),
        "LIST_AGILE_OVERVIEW" => await AgileOverviewProjectionAsync(filters, ct),
        "LIST_AGILE_TRIBES" or "LIST_AGILE_SQUADS" or "LIST_AGILE_CHAPTERS" or "LIST_AGILE_GUILDS"
            or "LIST_AGILE_ROLES" or "LIST_AGILE_ROLE_CONFIGURATIONS" => await AgileNativeProjectionAsync(code, filters, exporting, ct),
        "LIST_CERTIFICATION_CAMPAIGNS" or "LIST_CERTIFICATION_RUNS" or "LIST_ACCESS_DEVIATIONS" or "LIST_ACCESS_POLICY_EXCEPTIONS"
            or "LIST_ACTION_GOVERNANCE_POLICIES" or "LIST_ACCESS_GOVERNANCE_POLICIES" or "LIST_ACCESS_REMEDIATION_TASKS" => await GovernanceListProjectionAsync(code, filters, from, to, ct, exporting),
        "LIST_SYS_USERS" or "LIST_SYS_GROUPS" or "LIST_SYS_ROLES" => await SecurityNativeProjectionAsync(code, filters, ct, exporting),
        "LIST_TECHNICAL_PLATFORMS" or "LIST_ACCOUNTS" or "LIST_TECHNICAL_CONNECTIONS" or "LIST_CONNECTORS" => await TechnicalNativeProjectionAsync(code, filters, ct, exporting),
        "APPROVAL_HISTORY" => await ApprovalProjectionAsync(filters, from, to, ct),
        _ => throw new ArgumentException("La proyección SQL del reporte no está disponible.")
    };

    private static List<Dictionary<string, string>> ProjectionColumnDescriptors(SqlProjectionSelection selection)
        => [(selection.Source.DescriptorColumns ?? selection.Source.Columns).ToDictionary(column => column, _ => "—", StringComparer.OrdinalIgnoreCase)];

    private Task<ReportPageDto> QueryProjectionAsync(ReportQueryRequest request, string code, IReadOnlyDictionary<string, string> filters,
        DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
        => SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async token =>
        {
            if (code.Equals("LIST_ACCESS_CHANGE_TASKS", StringComparison.OrdinalIgnoreCase) && _tasks is not null
                && !filters.Any(pair => !string.IsNullOrWhiteSpace(pair.Value) && (pair.Key.StartsWith("field_", StringComparison.OrdinalIgnoreCase)
                    || pair.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase))))
                return await QueryChangeTasksServicePageAsync(request, filters, from, to, token);
            await using var selection = await CreateProjectionAsync(code, filters, from, to, token);
            var descriptors = ProjectionColumnDescriptors(selection);
            var columns = ResolveReportColumns(code, descriptors, ReadSelectedColumns(filters));
            var summary = await ReadProjectionSummaryAsync(selection, token);
            var size = Math.Clamp(request.PageSize, 1, 200);
            var page = Math.Clamp(request.Page, 1, Math.Max(1, (int)Math.Ceiling(summary.Total / (double)size)));
            var offset = (long)(page - 1) * size;
            var pageRowsCount = Math.Min(size, summary.Total - checked((int)offset));
            var offsetFromEnd = summary.Total - offset - pageRowsCount;
            var reversePage = selection.ReversePageOrder is not null && offsetFromEnd < offset;
            var take = reversePage ? pageRowsCount : size;
            var pageSelection = reversePage ? selection with { Order = selection.ReversePageOrder! } : selection;
            if (reversePage) offset = offsetFromEnd;
            var items = new List<IReadOnlyDictionary<string, string>>(size);
            var auditDetails = new List<(long Id, Dictionary<string, string> Item)>();
            var isAuditActivity = code.Equals("AUD_ACTIVITY", StringComparison.OrdinalIgnoreCase);
            var presentationColumns = isAuditActivity ? columns.Concat(["categoria", "codigo"]).Distinct(StringComparer.OrdinalIgnoreCase).ToList() : columns;
            var readColumns = isAuditActivity ? presentationColumns.Concat(["__sort_id"]).ToList() : columns;
            long characters = 0;
            var pageRows = code.Equals("EXPECTED_MODEL", StringComparison.OrdinalIgnoreCase)
                ? ReadExpectedModelPageAsync(selection, filters, from, to, columns, (long)(page - 1) * size, size, token)
                : ReadProjectionRowsAsync(pageSelection, readColumns, token, offset, take);
            await foreach (var row in pageRows)
            {
                var presented = new Dictionary<string, string>(_valuePresenter.PresentRow(code, row, presentationColumns, RequiredReportTimeZone()), StringComparer.OrdinalIgnoreCase);
                characters += presented.Values.Sum(value => (long)value.Length);
                if (characters > 1_048_576)
                    throw new InvalidOperationException("La página supera la capacidad de lectura. Reduzca su tamaño o solicite la exportación completa.");
                items.Add(presented);
                if (isAuditActivity) auditDetails.Add((long.Parse(row["__sort_id"], CultureInfo.InvariantCulture), presented));
            }
            if (reversePage) items.Reverse();
            if (auditDetails.Count > 0)
            {
                using var budget = ReportReadBudget.Begin();
                var details = await BuildAuditRowsAsync(code, new Dictionary<string, string>(), null, null, int.MaxValue, token,
                    auditDetails.Select(item => item.Id).ToArray());
                var byId = details.ToDictionary(row => long.Parse(row["__sort_id"], CultureInfo.InvariantCulture));
                foreach (var item in auditDetails)
                {
                    var detail = byId[item.Id]["__audit_detail"];
                    characters += detail.Length;
                    if (characters > 1_048_576) throw new InvalidOperationException("La página supera la capacidad de lectura. Reduzca su tamaño o solicite la exportación completa.");
                    item.Item["__audit_detail"] = detail;
                }
            }
            var title = filters.TryGetValue("customReportName", out var custom) && !string.IsNullOrWhiteSpace(custom) ? custom : TitleFromCode(code);
            return new ReportPageDto(code, title, DateTimeOffset.UtcNow, RequiredReportTimeZone().Id, from, to, summary.Kpis,
                columns.Select(column => _valuePresenter.Column(code, column)).ToList(),
                ResolveAvailableReportColumns(code, descriptors).Select(column => _valuePresenter.Column(code, column)).ToList(),
                items, summary.Total, page, size, ReportExportCapacity.Evaluate(summary.Total, columns.Count));
        }, ct, IsolationLevel.Snapshot);

    private Task<BoundedReportDocument> ReadProjectionDocumentAsync(string code, string format,
        IReadOnlyDictionary<string, string> filters, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
        => SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async token =>
        {
            await using var selection = await CreateProjectionAsync(code, filters, from, to, token, exporting: true, exportFormat: format);
            var columns = ResolveReportColumns(code, ProjectionColumnDescriptors(selection), ReadSelectedColumns(filters));
            var summary = await ReadProjectionSummaryAsync(selection, token);
            ReportExportCapacity.EnsureAvailable(format, summary.Total, columns.Count);
            var rows = new List<Dictionary<string, string>>();
            long characters = 0;
            await foreach (var row in ReadProjectionRowsAsync(selection, columns, token))
            {
                characters += row.Values.Sum(value => (long)value.Length);
                if (characters > 1_048_576) throw new InvalidOperationException("El documento supera la capacidad de lectura. Seleccione CSV o Excel.");
                rows.Add(row);
            }
            return new BoundedReportDocument(rows, columns, summary.Kpis);
        }, ct, IsolationLevel.Snapshot);

    private async Task<string> ExportProjectionAsync(ReportRun report, string title, IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        if (_db.Database.CurrentTransaction is { } transaction && transaction.GetDbTransaction().IsolationLevel != IsolationLevel.Snapshot)
            throw new InvalidOperationException("La exportación requiere una transacción Snapshot para conservar el mismo corte en sus datos e indicadores.");
        if (report.Format is not ("CSV" or "EXCEL"))
            return await WriteDocumentArtifactAsync(report, title, await ReadProjectionDocumentAsync(report.ReportCode, report.Format,
                filters, report.DateFrom, report.DateTo, ct), ct);
        return await SataxisEfTransaction.ExecuteReadOnlyAsync(_db, async token =>
        {
            await using var selection = await CreateProjectionAsync(report.ReportCode, filters, report.DateFrom, report.DateTo, token, exporting: true, exportFormat: report.Format);
            var columns = ResolveReportColumns(report.ReportCode, ProjectionColumnDescriptors(selection), ReadSelectedColumns(filters));
            var summary = await ReadProjectionSummaryAsync(selection, token);
            var certificationWorkbook = report.ReportCode.Equals("CERT_CAMPAIGN_RESULTS", StringComparison.OrdinalIgnoreCase) && report.Format == "EXCEL";
            return await WriteBulkArtifactAsync(report, title, columns, summary.Kpis, ReadProjectionRowsAsync(selection, columns, token), token,
                certificationWorkbook ? CertificationWorkbookStreams(selection, token) : null);
        }, ct, IsolationLevel.Snapshot, retryOperation: false);
    }

    private sealed record SqlProjection(string Query, IReadOnlyList<string> Columns, string DefaultOrder,
        IReadOnlyDictionary<string, string> Aggregates, IReadOnlyList<string>? DescriptorColumns = null,
        string? PreparationSql = null, string? CreateTemporarySql = null, string? CteDefinitions = null)
    {
        // Su única presentación adicional es sustituir un vacío por «—».
        internal IReadOnlySet<string>? UnformattedTextColumns { get; init; }
    }
    private sealed record SqlProjectionSelection(SqlProjection Source, string Predicate, string Order,
        IReadOnlyDictionary<string, object?> Parameters) : IAsyncDisposable
    {
        internal bool SeparateAggregates { get; init; }
        internal string? SummarySql { get; init; }
        internal string? ReversePageOrder { get; init; }
        internal string? CanonicalKeysTable { get; init; }
        internal string? ExportOrdinalColumn { get; init; }
        internal int CanonicalWindowSize { get; init; } = 512;
        internal Func<List<Dictionary<string, string>>, CancellationToken, Task>? PageEnricher { get; init; }
        internal Func<CancellationToken, IAsyncEnumerable<Dictionary<string, string>>>? CertificationWorkbookSources { get; init; }
        // El enriquecedor reconstruye la fila completa; SQL sólo debe devolver sus claves.
        internal bool RebuildRowsFromKeys { get; init; }
        internal Func<ValueTask>? Release { get; init; }
        internal string? TemporaryTable { get; init; }
        public ValueTask DisposeAsync() => Release?.Invoke() ?? ValueTask.CompletedTask;
    }
    private static string ReportSqlName(string name) => "[" + name.Replace("]", "]]", StringComparison.Ordinal) + "]";
    private static string ReportSqlLiteral(string text) => "N'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";
    private static readonly string SqlWhitespace = new(Enumerable.Range(1, char.MaxValue).Select(i => (char)i).Where(char.IsWhiteSpace).ToArray());
    internal static string ReportSqlTrim(string expression) => $"TRIM({ReportSqlLiteral(SqlWhitespace)} FROM CONVERT(nvarchar(max),{expression}))";
    private static string ReportSqlValue(string expression) => $"CASE WHEN NULLIF({ReportSqlTrim(expression)},N'') IS NULL THEN N'—' ELSE CONVERT(nvarchar(max),{expression}) END";
    private static string ReportSqlUpper(string expression) => $"UPPER({expression}) COLLATE Latin1_General_100_BIN2";

    private static SqlProjectionSelection SelectProjection(string code, SqlProjection source,
        IReadOnlyDictionary<string, string> filters, Dictionary<string, object?> parameters)
    {
        var predicates = new List<string>();
        string Parameter(object value)
        {
            var name = "@filter" + parameters.Count; parameters.Add(name, value); return name;
        }
        foreach (var pair in filters.Where(pair => !string.IsNullOrWhiteSpace(pair.Value)))
        {
            var key = pair.Key.Trim();
            var explicitField = key.StartsWith("column_", StringComparison.OrdinalIgnoreCase) || key.StartsWith("field_", StringComparison.OrdinalIgnoreCase);
            var named = key.StartsWith("column_", StringComparison.OrdinalIgnoreCase);
            if (explicitField) key = key[(named ? 7 : 6)..];
            else if (IsIgnoredFilter(key)) continue;
            var fields = !explicitField && ReportFilterColumnAliases.TryGetValue(key, out var aliases) ? aliases : [key];
            var alternatives = new List<string>();
            foreach (var field in fields)
            {
                var column = source.Columns.Contains(field, StringComparer.OrdinalIgnoreCase) ? ReportSqlName(field) : "N'—'";
                var value = ReportSqlValue(column);
                var schema = ReportColumnSchemaCatalog.TryResolve(code, field, out var resolved) ? resolved : null;
                if (explicitField && schema?.ValueKind is ReportValueKind.Date or ReportValueKind.DateTime)
                {
                    _ = MatchesReportDateFilter("2000-01-01", pair.Value);
                    var bounds = pair.Value.Split("..", StringSplitOptions.None);
                    var date = $"TRY_CONVERT(date,LEFT({value},10),23)";
                    var from = bounds[0].Trim(); var to = bounds.Length == 2 ? bounds[1].Trim() : from;
                    var range = new List<string>();
                    if (from.Length > 0) range.Add(date + ">=" + Parameter(DateOnly.ParseExact(from, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(TimeOnly.MinValue)));
                    if (to.Length > 0) range.Add(date + "<=" + Parameter(DateOnly.ParseExact(to, "yyyy-MM-dd", CultureInfo.InvariantCulture).ToDateTime(TimeOnly.MinValue)));
                    alternatives.Add("(" + string.Join(" AND ", range) + ")");
                    continue;
                }
                var selected = explicitField ? [pair.Value.Trim()] : ReadReportFilterValues(pair.Value.Trim());
                var exact = named && IsNamedEntityReportColumn(code, field) || IsExactReportFilter(code, field, schema);
                foreach (var candidate in selected.SelectMany(text => FilterCandidates(text, schema?.ValueDomain)).Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    var parameter = Parameter(candidate);
                    var candidateValue = source.UnformattedTextColumns?.Contains(field) == true && candidate != "—" ? column : value;
                    var text = named && IsNamedEntityReportColumn(code, field) ? ReportSqlTrim(candidateValue) : candidateValue;
                    alternatives.Add(exact ? $"{ReportSqlUpper(text)}={ReportSqlUpper(parameter)}"
                        : $"CHARINDEX({ReportSqlUpper(parameter)},{ReportSqlUpper(text)})>0");
                }
            }
            predicates.Add(alternatives.Count == 0 ? "1=0" : "(" + string.Join(" OR ", alternatives) + ")");
        }
        var order = source.DefaultOrder;
        if (filters.TryGetValue("sortBy", out var requested) && !string.IsNullOrWhiteSpace(requested))
        {
            var field = requested.Trim().ToLowerInvariant();
            ReportRowOrdering.EnsureSortable(code, field);
            if (!source.Columns.Contains(field, StringComparer.OrdinalIgnoreCase)) throw new ArgumentException("La columna seleccionada no existe en el reporte.");
            var column = ReportSqlTrim(ReportSqlName(field));
            var key = ReportRowOrdering.IsNumber(field) ? $"TRY_CONVERT(decimal(38,8),{column})"
                : ReportRowOrdering.IsInstant(field) ? $"TRY_CONVERT(datetimeoffset,{column})"
                : ReportRowOrdering.IsCalendarDate(field) ? $"TRY_CONVERT(date,{column},23)"
                : $"REPLACE({column},NCHAR(31),N' · ') COLLATE Modern_Spanish_100_CI_AI";
            var missing = string.Join(',', ReportRowOrdering.MissingValues.Select(ReportSqlLiteral));
            var direction = filters.TryGetValue("sortDir", out var sortDirection) && sortDirection.Equals("desc", StringComparison.OrdinalIgnoreCase) ? "DESC" : "ASC";
            order = $"CASE WHEN NULLIF({column},N'') IS NULL OR {column} IN({missing}) OR {key} IS NULL THEN 1 ELSE 0 END,{key} {direction},[__sort_id] COLLATE Latin1_General_100_BIN2";
        }
        return new(source, predicates.Count == 0 ? "1=1" : string.Join(" AND ", predicates), order, parameters);
    }

    private static string ProjectionCte(SqlProjectionSelection selection) =>
        $"WITH {(selection.Source.CteDefinitions is { } definitions ? definitions + ", " : "")}ReportSource AS ({selection.Source.Query}), ReportRows AS (SELECT * FROM ReportSource WHERE {selection.Predicate}) ";

    private DbCommand ProjectionCommand(string sql, IReadOnlyDictionary<string, object?> parameters)
    {
        var command = _db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql; command.CommandTimeout = _db.Database.GetCommandTimeout() ?? 120;
        command.Transaction = _db.Database.CurrentTransaction?.GetDbTransaction();
        foreach (var pair in parameters)
        {
            var parameter = command.CreateParameter(); parameter.ParameterName = pair.Key; parameter.Value = pair.Value ?? DBNull.Value;
            parameter.DbType = pair.Key is "@dateFrom" or "@dateTo" or "@effectiveAt" ? DbType.DateTimeOffset
                : pair.Value is DateTimeOffset ? DbType.DateTimeOffset : pair.Value is DateTime ? DbType.Date : pair.Value is Guid ? DbType.Guid
                : pair.Value is long ? DbType.Int64 : pair.Value is int ? DbType.Int32 : DbType.String;
            if (pair.Value is bool) parameter.DbType = DbType.Boolean;
            else if (pair.Value is byte[]) parameter.DbType = DbType.Binary;
            command.Parameters.Add(parameter);
        }
        return command;
    }

    private async Task<(int Total, IReadOnlyDictionary<string, string> Kpis)> ReadProjectionSummaryAsync(SqlProjectionSelection selection, CancellationToken ct)
    {
        if (selection.SeparateAggregates) return await ReadSeparateProjectionSummaryAsync(selection, ct);
        var sql = selection.SummarySql ?? ProjectionCte(selection) + "SELECT COUNT_BIG(*) AS [Total]" + string.Concat(selection.Source.Aggregates.Select(pair =>
            $",{pair.Value} AS {ReportSqlName(pair.Key)}")) + " FROM ReportRows;";
        await using var command = ProjectionCommand(sql, selection.Parameters);
        await using var reader = await command.ExecuteReaderAsync(ct);
        await reader.ReadAsync(ct);
        var total = checked((int)reader.GetInt64(0));
        var kpis = new Dictionary<string, string>();
        for (var index = 1; index < reader.FieldCount; index++) kpis[reader.GetName(index)] = reader.IsDBNull(index)
            ? "0" : Convert.ToString(reader.GetValue(index), CultureInfo.InvariantCulture) ?? "0";
        if (kpis.ContainsKey("Avance") && kpis.TryGetValue("Remediaciones", out var remediationCount))
        {
            // Mantener Math.Round decimal (empates al par) y la presentación
            // vigente; ROUND de SQL Server usa otra regla de desempate.
            var count = decimal.Parse(remediationCount, CultureInfo.InvariantCulture);
            var done = decimal.Parse(kpis["Ejecutadas"], CultureInfo.InvariantCulture);
            var exceptions = decimal.Parse(kpis["Excepciones"], CultureInfo.InvariantCulture);
            kpis["Avance"] = count == 0 ? "0%" : $"{Math.Round((done + exceptions) * 100m / count, 1)}%";
        }
        if (kpis.ContainsKey("% sin desvíos") && kpis.ContainsKey("Ítems revisados"))
        {
            var compliant = decimal.Parse(kpis["Sin desvíos"], CultureInfo.InvariantCulture);
            var count = compliant + decimal.Parse(kpis["Con desvío"], CultureInfo.InvariantCulture);
            kpis["% sin desvíos"] = $"{(count == 0 ? 0 : Math.Round(compliant * 100m / count, 1))}%";
        }
        return (total, kpis);
    }

    private async IAsyncEnumerable<Dictionary<string, string>> ReadProjectionRowsAsync(SqlProjectionSelection selection,
        IReadOnlyList<string> columns, [EnumeratorCancellation] CancellationToken ct, long? offset = null, int? take = null)
    {
        if (take is null && selection.ExportOrdinalColumn is not null)
        {
            await foreach (var row in ReadScalarProjectionWindowsAsync(selection,columns,ct)) yield return row;
            yield break;
        }
        if (selection.PageEnricher is not null && (selection.RebuildRowsFromKeys || columns.Contains("tareas_pendientes", StringComparer.OrdinalIgnoreCase)))
        {
            if (take is null && selection.RebuildRowsFromKeys)
            {
                await foreach (var row in ReadCanonicalProjectionStreamAsync(selection,ct)) yield return row;
                yield break;
            }
            if (take is null or > 200)
                throw new InvalidOperationException("El enriquecimiento de la vista requiere una página acotada.");
            var batch = new List<Dictionary<string, string>>(take.Value);
            string[] readColumns = selection.RebuildRowsFromKeys ? ["__sort_id"]
                : columns.Concat(["__sort_id", "__public_id"]).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            await foreach (var row in ReadProjectionRowsAsync(selection with { PageEnricher = null }, readColumns, ct, offset, take))
                batch.Add(row);
            // El lector ya se cerró: las consultas auxiliares no requieren MARS.
            using (ReportReadBudget.Begin()) await selection.PageEnricher(batch, ct);
            foreach (var row in batch) yield return row;
            yield break;
        }
        var parameters = selection.Parameters.ToDictionary(pair => pair.Key, pair => pair.Value);
        var sql = ProjectionCte(selection) + "SELECT " + string.Join(',', columns.Select(column =>
            selection.Source.Columns.Contains(column, StringComparer.OrdinalIgnoreCase) ? ReportSqlName(column)
                : "CONVERT(nvarchar(max),N'—') AS " + ReportSqlName(column))) + " FROM ReportRows ORDER BY " + selection.Order;
        if (take.HasValue) { sql += " OFFSET @offset ROWS FETCH NEXT @take ROWS ONLY"; parameters["@offset"] = offset ?? 0; parameters["@take"] = take.Value; }
        await using var command = ProjectionCommand(sql, parameters);
        using var budget = take.HasValue ? ReportReadBudget.Begin() : null;
        await using var reader = take.HasValue ? await ReportReadBudget.ExecuteReaderAsync(command, ct) : await ReportReadBudget.ExecuteRowStreamAsync(command, ct);
        while (await reader.ReadAsync(ct))
        {
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (var index = 0; index < reader.FieldCount; index++) row[reader.GetName(index)] = reader.IsDBNull(index) ? "—"
                : Convert.ToString(reader.GetValue(index), CultureInfo.InvariantCulture) ?? "—";
            yield return row;
        }
    }
}
