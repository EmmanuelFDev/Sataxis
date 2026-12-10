using System.Globalization;
using System.Runtime.CompilerServices;
using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using SATAxis.Application.Agile;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private sealed record BoundedListPage(List<Dictionary<string, string>> Rows, int Total, int Page,
        IReadOnlyDictionary<string, string>? Kpis = null, int? SourcePageSize = null);
    private bool IsBoundedList(string code) => IsBoundedAgile(code) || _db.Database.IsSqlServer()
        && (IsBoundedFormalList(code) || code.Equals("LIST_PERSONS", StringComparison.OrdinalIgnoreCase));

    private async Task<BoundedListPage> ReadBoundedListPageAsync(string code, IReadOnlyDictionary<string, string> filters,
        int page, int size, CancellationToken ct, BoundedListPage? knownSummary = null)
    {
        using var budget = ReportReadBudget.Begin();
        if (code.Equals("LIST_PERSONS", StringComparison.OrdinalIgnoreCase)) return await ReadPersonsListPageAsync(filters, page, size, ct);
        return IsBoundedFormalList(code) ? await ReadFormalListPageAsync(code, filters, page, size, ct, knownSummary)
            : await ReadAgilePageAsync(code, filters, page, size, ct);
    }
    private static bool IsBoundedAgile(string code) => code.ToUpperInvariant() is "LIST_AGILE_TRIBES" or "LIST_AGILE_SQUADS"
        or "LIST_AGILE_CHAPTERS" or "LIST_AGILE_GUILDS" or "LIST_AGILE_ROLES" or "LIST_AGILE_ROLE_CONFIGURATIONS";

    private async Task<BoundedListPage> ReadAgilePageAsync(string code, IReadOnlyDictionary<string, string> filters,
        int page, int size, CancellationToken ct)
    {
        var agile = _agileEnterprise ?? throw new InvalidOperationException("La consulta canónica de Organización Agile no está disponible para el reporte.");
        var search = OptionalReportFilter(filters, "search");
        var status = NormalizeAgileStatusFilter(filters);
        var direction = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc";
        var requestedSort = OptionalReportFilter(filters, "sortBy") ?? "";
        if (code.Equals("LIST_AGILE_ROLES", StringComparison.OrdinalIgnoreCase))
        {
            var result = await agile.SearchRolesAsync(search, page, size, ct, status: status,
                sortBy: AgileRoleListSortField(requestedSort), sortDir: direction);
            return new(result.Items.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["__sort_id"] = item.Id.ToString(), ["nombre"] = item.Name, ["codigo"] = item.Code,
                ["configuraciones"] = item.StructureConfigurationCount.ToString(CultureInfo.InvariantCulture),
                ["identidades_vigentes"] = item.AssignedPeople.ToString(CultureInfo.InvariantCulture),
                ["tareas_pendientes"] = FormatAgilePendingOperations(item.PendingOperations, item.GovernedOperations),
                ["estado"] = StatusLabel(item.Status)
            }).ToList(), result.Total, result.Page);
        }
        if (code.Equals("LIST_AGILE_ROLE_CONFIGURATIONS", StringComparison.OrdinalIgnoreCase))
        {
            var kind = OptionalReportFilter(filters, "structureType") ?? OptionalReportFilter(filters, "tipo_estructura");
            var result = await agile.SearchStructureRoleConfigurationsAsync(string.IsNullOrWhiteSpace(kind) ? null : kind,
                null, null, search, page, size, ct, sortBy: AgileRoleConfigurationListSortField(requestedSort), sortDir: direction, status: status);
            return new(result.Items.Select(item => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["__sort_id"] = item.Id.ToString(), ["rol_agile"] = item.AgileRoleName, ["codigo_rol_agile"] = item.AgileRoleCode,
                ["tipo_estructura"] = AgileStructureLabel(item.StructureType), ["estructura"] = item.StructureName,
                ["acceso_tecnico"] = FormatAgileTechnicalAccessSummary(item.TechnicalRoleCount, item.TechnicalPermissionCount),
                ["identidades_vigentes"] = item.AssignedPeople.ToString(CultureInfo.InvariantCulture),
                ["tareas_pendientes"] = FormatAgilePendingOperations(item.PendingOperations, item.GovernedOperations),
                ["estado"] = StatusLabel(item.Status)
            }).ToList(), result.Total, result.Page);
        }
        var structureKind = code.ToUpperInvariant() switch
        {
            "LIST_AGILE_TRIBES" => AgileStructureKinds.Tribe, "LIST_AGILE_SQUADS" => AgileStructureKinds.Squad,
            "LIST_AGILE_CHAPTERS" => AgileStructureKinds.Chapter, "LIST_AGILE_GUILDS" => AgileStructureKinds.Guild,
            _ => throw new ArgumentException("El proveedor Agile del reporte no está disponible.")
        };
        var structures = await agile.SearchStructuresAsync(structureKind, search, page, size, ct, status: status,
            sortBy: AgileStructureListSortField(structureKind, requestedSort), sortDir: direction);
        return new(structures.Items.Select(item => MapAgileReportRow(item, structureKind)).ToList(), structures.Total, structures.Page);
    }

    private static Dictionary<string, string> MapAgileReportRow(AgileStructureListItem item, string kind)
    {
        var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = item.Id.ToString(), ["nombre"] = item.Name, ["codigo"] = item.Code,
            ["identidades_vigentes"] = item.MemberCount.ToString(CultureInfo.InvariantCulture),
            ["tareas_pendientes"] = FormatAgilePendingOperations(item.PendingOperations, item.GovernedOperations), ["estado"] = StatusLabel(item.Status)
        };
        if (kind == AgileStructureKinds.Squad)
        {
            row["tribe"] = string.IsNullOrWhiteSpace(item.ParentName) ? "—" : item.ParentName;
            row["dueno_producto"] = string.IsNullOrWhiteSpace(item.ProductOwnerName) ? "Sin responsable" : item.ProductOwnerName;
            row["lider_tecnico"] = string.IsNullOrWhiteSpace(item.TechnicalLeadName) ? "Sin responsable" : item.TechnicalLeadName;
            row["responsable_funcional"] = string.IsNullOrWhiteSpace(item.FunctionalOwnerName) ? "Sin responsable" : item.FunctionalOwnerName;
        }
        else row["responsable"] = string.IsNullOrWhiteSpace(item.OwnerName) ? "Sin responsable" : item.OwnerName;
        return row;
    }

    private async Task<BoundedListPage> ReadListWindowAsync(string code, IReadOnlyDictionary<string, string> filters,
        int requestedPage, int size, CancellationToken ct)
    {
        var sourceSize = Math.Min(100, size);
        var offset = ((long)Math.Max(1, requestedPage) - 1) * size;
        var sourcePage = offset / sourceSize + 1;
        // Consultar primero el total con una página válida evita desbordamientos del OFFSET.
        var first = await ReadBoundedListPageAsync(code, filters, offset > int.MaxValue ? 1 : (int)sourcePage, sourceSize, ct);
        var pageCount = Math.Max(1, (int)Math.Ceiling(first.Total / (double)size));
        var page = Math.Clamp(requestedPage, 1, pageCount);
        var actualOffset = (long)(page - 1) * size;
        if (actualOffset != offset)
        {
            offset = actualOffset;
            sourcePage = offset / sourceSize + 1;
            first = await ReadBoundedListPageAsync(code, filters, (int)sourcePage, sourceSize, ct);
        }
        var rows = first.Rows.Skip((int)(offset % sourceSize)).Take(size).ToList();
        while (rows.Count < size && sourcePage * sourceSize < first.Total)
        {
            var next = await ReadBoundedListPageAsync(code, filters, checked((int)++sourcePage), sourceSize, ct);
            if (next.Rows.Count == 0) break;
            rows.AddRange(next.Rows.Take(size - rows.Count));
        }
        EnsureListCharacters(rows);
        return new(rows, first.Total, page, first.Kpis);
    }

    private async IAsyncEnumerable<Dictionary<string, string>> ReadListRowsAsync(string code, IReadOnlyDictionary<string, string> filters,
        [EnumeratorCancellation] CancellationToken ct, BoundedListPage? knownSummary = null)
    {
        if (code.Equals("LIST_PERSONS", StringComparison.OrdinalIgnoreCase))
        {
            await foreach (var row in ReadPersonExportRowsAsync(filters, ct)) yield return row;
            yield break;
        }
        var page = 1;
        while (true)
        {
            var result = await ReadBoundedListPageAsync(code, filters, page, 100, ct, knownSummary);
            foreach (var row in result.Rows)
            {
                if (row.Values.Sum(value => (long)value.Length) > 4_194_304)
                    throw new InvalidOperationException("Un registro del reporte supera la capacidad de lectura.");
                yield return row;
            }
            if (result.Rows.Count == 0 || (long)page * 100 >= result.Total) yield break;
            page++;
        }
    }

    private static void EnsureListCharacters(IReadOnlyList<Dictionary<string, string>> rows)
    {
        if (rows.Sum(row => row.Values.Sum(value => (long)value.Length)) > 1_048_576)
            throw new InvalidOperationException("La página supera la capacidad de lectura. Reduzca su tamaño o solicite la exportación completa.");
    }

    private static IReadOnlyDictionary<string, string> BoundedListKpis(int total) => new Dictionary<string, string>
    {
        ["Filas"] = total.ToString(CultureInfo.InvariantCulture), ["Identidades"] = "0", ["Cuentas"] = "0",
        ["Privilegiadas"] = "0", ["Plataformas Técnicas"] = "0"
    };

    private async Task<string> ExportListReportAsync(ReportRun report, string title, IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        if (_db.Database.IsSqlServer() && _db.Database.CurrentTransaction is { } existing
            && existing.GetDbTransaction().IsolationLevel != IsolationLevel.Snapshot)
            throw new InvalidOperationException("La exportación requiere una transacción Snapshot para conservar el mismo corte en sus datos e indicadores.");
        async Task<string> Write(CancellationToken token)
        {
            if (report.Format is not ("CSV" or "EXCEL"))
            {
                var document = await ReadListDocumentAsync(report.ReportCode, report.Format, filters, token);
                return await WriteDocumentArtifactAsync(report, title, document, token);
            }
            var summary = await ReadListWindowAsync(report.ReportCode, filters, 1, 1, token);
            var columns = ResolveReportColumns(report.ReportCode, summary.Rows, ReadSelectedColumns(filters));
            return await WriteBulkArtifactAsync(report, title, columns, summary.Kpis ?? BoundedListKpis(summary.Total),
                ReadListRowsAsync(report.ReportCode, filters, token, summary), token);
        }
        return _db.Database.IsSqlServer() && report.Format is "CSV" or "EXCEL"
            ? await SataxisEfTransaction.ExecuteReadOnlyAsync(_db, Write, ct, IsolationLevel.Snapshot, retryOperation: false)
            : await Write(ct);
    }

    private Task<BoundedReportDocument> ReadListDocumentAsync(string code, string format, IReadOnlyDictionary<string, string> filters, CancellationToken ct)
    {
        async Task<BoundedReportDocument> Read(CancellationToken token)
        {
            var summary = await ReadListWindowAsync(code, filters, 1, 1, token);
            var columns = ResolveReportColumns(code, summary.Rows, ReadSelectedColumns(filters));
            ReportExportCapacity.EnsureAvailable(format, summary.Total, columns.Count);
            var rows = new List<Dictionary<string, string>>();
            long characters = 0;
            await foreach (var row in ReadListRowsAsync(code, filters, token, summary))
            {
                characters += row.Values.Sum(value => (long)value.Length);
                if (characters > 1_048_576) throw new InvalidOperationException("El documento supera la capacidad de lectura. Seleccione CSV o Excel.");
                rows.Add(row);
                ReportExportCapacity.EnsureAvailable(format, rows.Count, columns.Count);
            }
            return new(rows, columns, summary.Kpis ?? BoundedListKpis(summary.Total));
        }
        return _db.Database.IsSqlServer()
            ? SataxisEfTransaction.ExecuteReadOnlyAsync(_db, Read, ct, IsolationLevel.Snapshot)
            : Read(ct);
    }
}
