using System.Runtime.CompilerServices;
using SATAxis.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using System.Globalization;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Operations;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static readonly string[] ChangeTaskReportColumns = ("__sort_id __order_id operacion id_publico accion entidad progreso creado inicio estado "
        + "__sort_creado __sort_inicio __sort_started __sort_finished __sort_status __sort_identity __sort_entity __sort_phase").Split(' ');

    private Dictionary<string, string> ChangeTaskReportRow(AccessChangeTaskDto task) => new(StringComparer.OrdinalIgnoreCase)
    {
        ["__sort_id"] = task.Id.ToString(), ["__order_id"] = task.InternalId.ToString(CultureInfo.InvariantCulture),
        ["__sort_creado"] = task.CreatedAt.ToString("O", CultureInfo.InvariantCulture),
        ["__sort_inicio"] = task.AvailableAt.ToString("O", CultureInfo.InvariantCulture),
        ["__sort_started"] = task.StartedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
        ["__sort_finished"] = task.FinishedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
        ["__sort_status"] = AccessChangeTaskDisplayOrdering.StatusLabel(task), ["__sort_identity"] = task.OperationLabel,
        ["__sort_entity"] = AccessChangeTaskDisplayOrdering.EntitySortLabel(task),
        ["__sort_phase"] = task.Status == "Paused" ? "0" : task.Status == "Scheduled" ? "1" : "2",
        ["operacion"] = string.IsNullOrWhiteSpace(task.Summary) ? task.JobType : task.Summary,
        ["id_publico"] = task.Id.ToString(), ["accion"] = GovernanceOperationLabel(task.OperationType),
        ["entidad"] = GovernanceEntityLabel(task.EntityType), ["progreso"] = $"{task.ProgressPercent}%",
        ["creado"] = FormatDate(task.CreatedAt), ["inicio"] = FormatDate(task.AvailableAt),
        ["estado"] = task.ApplicationStatus switch
        {
            "Applied" => "Aplicada", "Accepted" => "Pendiente de aplicación", "Withdrawn" => "Retirada",
            _ => GovernanceTaskStatusLabel(task.Status)
        }
    };

    private async Task<ReportPageDto> QueryChangeTasksServicePageAsync(ReportQueryRequest request,
        IReadOnlyDictionary<string, string> filters, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct)
    {
        const string code = "LIST_ACCESS_CHANGE_TASKS";
        var sort = OptionalReportFilter(filters, "sortBy");
        var status = OptionalReportFilter(filters, "status");
        if (string.Equals(status, "all", StringComparison.OrdinalIgnoreCase)) status = null;
        var page = await _tasks!.ListAsync(request.Page, Math.Clamp(request.PageSize, 1, 200),
            OptionalReportFilter(filters, "search"), status, OptionalReportFilter(filters, "entityType"), ct,
            sortBy: string.IsNullOrWhiteSpace(sort) ? "createdAt" : sort,
            sortDir: string.Equals(OptionalReportFilter(filters, "sortDir"), "asc", StringComparison.OrdinalIgnoreCase) ? "asc" : "desc");
        List<Dictionary<string, string>> descriptors = [ChangeTaskReportColumns.ToDictionary(column => column, _ => "—", StringComparer.OrdinalIgnoreCase)];
        var columns = ResolveReportColumns(code, descriptors, ReadSelectedColumns(filters));
        var items = new List<IReadOnlyDictionary<string, string>>(page.Items.Count);
        long characters = 0;
        foreach (var task in page.Items)
        {
            var row = _valuePresenter.PresentRow(code, ChangeTaskReportRow(task), columns, RequiredReportTimeZone());
            characters += row.Values.Sum(value => (long)value.Length);
            if (characters > 1_048_576) throw new InvalidOperationException("La página supera la capacidad de lectura. Reduzca su tamaño o solicite la exportación completa.");
            items.Add(row);
        }
        var kpis = new Dictionary<string, string> { ["Filas"] = page.Total.ToString(CultureInfo.InvariantCulture),
            ["Identidades"] = "0", ["Cuentas"] = "0", ["Privilegiadas"] = "0", ["Plataformas Técnicas"] = "0" };
        var title = filters.TryGetValue("customReportName", out var custom) && !string.IsNullOrWhiteSpace(custom) ? custom : TitleFromCode(code);
        return new ReportPageDto(code, title, DateTimeOffset.UtcNow, RequiredReportTimeZone().Id, from, to, kpis,
            columns.Select(column => _valuePresenter.Column(code, column)).ToList(),
            ResolveAvailableReportColumns(code, descriptors).Select(column => _valuePresenter.Column(code, column)).ToList(),
            items, page.Total, page.Page, page.PageSize, ReportExportCapacity.Evaluate(page.Total, columns.Count));
    }

    private Task<SqlProjectionSelection> ChangeTasksProjectionAsync(IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        var source = ModelChangeHistory.StandaloneJobs(_db,
            _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters().Where(item => !item.IsDeleted));
        if (_tasks is not null)
        {
            var jobTypes = GovernedExecutionQueueJobTypes.All.ToArray();
            source = source.Where(item => jobTypes.Contains(item.JobType));
        }
        var columns = ChangeTaskReportColumns;
        var requested = OptionalReportFilter(filters, "sortBy")?.Trim().ToLowerInvariant() ?? "createdat";
        var direction = string.Equals(OptionalReportFilter(filters, "sortDir"), "asc", StringComparison.OrdinalIgnoreCase) ? "ASC" : "DESC";
        var order = "TRY_CONVERT(datetimeoffset,__sort_creado) " + direction;
        var idDirection = "";
        if (_tasks is not null)
        {
            string TextOrder(string field) => "CASE WHEN DATALENGTH(" + field + ")=0 THEN 1 ELSE 0 END," + field + " COLLATE Modern_Spanish_100_CI_AS " + direction;
            if (requested is "startedat" or "finishedat")
            {
                var field = requested == "startedat" ? "__sort_started" : "__sort_finished";
                order = "CASE WHEN NULLIF(" + field + ",N'') IS NULL THEN 1 ELSE 0 END,TRY_CONVERT(datetimeoffset," + field + ") " + direction;
            }
            else if (requested == "status") order = TextOrder("__sort_status");
            else if (requested == "identity") order = TextOrder("__sort_identity") + "," + TextOrder("__sort_entity");
            else if (requested != "createdat")
            {
                var statuses = (OptionalReportFilter(filters, "status") ?? "").Trim().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (statuses.Length == 0 || statuses.All(status => status is "Completed" or "Cancelled" or "Rejected"))
                {
                    order = "TRY_CONVERT(datetimeoffset,__sort_creado) DESC";
                    idDirection = " DESC";
                }
                else order = "TRY_CONVERT(int,__sort_phase),TRY_CONVERT(datetimeoffset,__sort_inicio),TRY_CONVERT(datetimeoffset,__sort_creado)";
            }
        }
        else if (requested is "status" or "estado" or "operationtype" or "accion")
            order = ReportSqlTrim(requested is "status" or "estado" ? "estado" : "accion") + " COLLATE Modern_Spanish_100_CI_AI " + direction;
        else if (requested is "progresspercent" or "progreso") order = "TRY_CONVERT(int,REPLACE(progreso,N'%',N'')) " + direction;
        order += ",TRY_CONVERT(bigint,__order_id)" + idDirection + ",TRY_CONVERT(uniqueidentifier,id_publico)";
        var columnFilters = filters.Where(pair => pair.Key.StartsWith("field_", StringComparison.OrdinalIgnoreCase)
            || pair.Key.StartsWith("column_", StringComparison.OrdinalIgnoreCase))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        return StageCanonicalProjectionAsync("LIST_ACCESS_CHANGE_TASKS", columns, ChangeTaskWindowsAsync(source, filters, ct),
            DefaultStagedListAggregates(columns), order, columnFilters, ct);
    }

    private async IAsyncEnumerable<List<Dictionary<string, string>>> ChangeTaskWindowsAsync(
        IQueryable<ExecutionQueueItem> jobs, IReadOnlyDictionary<string, string> filters, [EnumeratorCancellation] CancellationToken ct)
    {
        // Las claves internas de solicitudes y trabajos tienen secuencias independientes.
        await foreach (var batch in CanonicalRootWindowsAsync(jobs,
            ids => BuildAccessChangeTasksListRowsAsync(filters, int.MaxValue, ct, ids), ct))
            yield return batch;

        var status = OptionalReportFilter(filters, "status")?.Trim();
        var statuses = string.Equals(status, "all", StringComparison.OrdinalIgnoreCase) ? []
            : (status ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var requests = AccessChangeTaskApplicationService.FilteredRequests(_db, statuses,
            OptionalReportFilter(filters, "entityType"), OptionalReportFilter(filters, "search"));
        await foreach (var batch in CanonicalRootWindowsAsync(requests, async ids =>
        {
            var rows = await AccessChangeTaskApplicationService.ReadRequestRowsAsync(_db,
                requests.Where(request => ids.Contains(request.Id)), ct);
            return rows.Select(ChangeTaskReportRow).ToList();
        }, ct))
            yield return batch;
    }
}
