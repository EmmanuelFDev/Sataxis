using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;
using System.Runtime.CompilerServices;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private async Task<BoundedListPage> ReadPersonsListPageAsync(IReadOnlyDictionary<string, string> filters,
        int page, int size, CancellationToken ct, bool enforcePageCapacity = true)
    {
        var crud = _personCrud ?? throw new InvalidOperationException("La consulta canónica de Identidades no está disponible para el reporte.");
        var boundary = _personBoundary ?? throw new InvalidOperationException("La proyección pública de Identidades no está disponible para el reporte.");
        var listFilters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["isDeleted"] = "false" };
        var status = OptionalReportFilter(filters, "employmentStatus") ?? OptionalReportFilter(filters, "estado");
        if (!string.IsNullOrWhiteSpace(status) && !status.Equals("all", StringComparison.OrdinalIgnoreCase)) listFilters["employmentStatus"] = status;
        var position = OptionalReportFilter(filters, PersonPrimaryPositionQueries.FilterName);
        if (!string.IsNullOrWhiteSpace(position)) listFilters[PersonPrimaryPositionQueries.FilterName] = position;
        foreach (var filter in filters.Where(x => PersonOrganizationScopeQueries.IsScopeFilter(x.Key)))
            listFilters[filter.Key] = filter.Value;
        var direction = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase) ? "desc" : "asc";
        var result = await crud.ListAsync(new PagedRequest(page, size, OptionalReportFilter(filters, "search"),
            PersonListSortField(OptionalReportFilter(filters, "sortBy") ?? ""), direction, listFilters), ct);
        var people = await boundary.ToResponsesAsync(result.Items, ct);
        var rows = people.Select(person => new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["__sort_id"] = person.Id.ToString(), ["nombre"] = person.FullName, ["notas"] = person.Notes,
            ["posicion_principal"] = person.PrimaryPosition?.Name ?? "Sin posición principal", ["legajo"] = person.EmployeeNumber,
            ["email"] = person.Email, ["tareas_pendientes"] = string.Join("\u001F", person.PendingOperations
                .Select(GovernedOperationPresentation.Label).Where(label => !string.IsNullOrWhiteSpace(label)).Distinct(StringComparer.OrdinalIgnoreCase)),
            ["estado"] = StatusLabel(person.EmploymentStatus)
        }).ToList();
        if (enforcePageCapacity) EnsureListCharacters(rows);
        return new(rows, result.Total, result.Page, SourcePageSize: result.PageSize);
    }

    private async IAsyncEnumerable<Dictionary<string, string>> ReadPersonExportRowsAsync(IReadOnlyDictionary<string, string> filters,
        [EnumeratorCancellation] CancellationToken ct)
    {
        const int maximumSize = 512; // CrudService admite hasta 1.000; el presupuesto de bytes sigue vigente.
        long offset = 0;
        var size = maximumSize;
        while (true)
        {
            using var budget = ReportReadBudget.Begin();
            BoundedListPage result;
            try
            {
                result = await ReadPersonsListPageAsync(filters, checked((int)(offset / size) + 1), size, ct, enforcePageCapacity: false);
            }
            catch (InvalidOperationException) when (budget.WindowExceeded && size > 1)
            {
                size /= 2;
                continue;
            }
            if (result.SourcePageSize != size)
                throw new InvalidOperationException("El proveedor de Identidades cambió el tamaño solicitado de lectura. No se puede garantizar una exportación completa.");
            if (result.Rows.Count == 0) yield break;
            var characters = result.Rows.Sum(row => row.Values.Sum(value => (long)value.Length));
            if (characters > 1_048_576 && size > 1)
            {
                size /= 2;
                continue;
            }
            foreach (var row in result.Rows)
            {
                if (row.Values.Sum(value => (long)value.Length) > 4_194_304)
                    throw new InvalidOperationException("Un registro del reporte supera la capacidad de lectura.");
                yield return row;
            }
            offset += result.Rows.Count;
            if (offset >= result.Total) yield break;
            // Potencias de dos y alineación conservan el ordinal al cambiar de
            // tamaño. Una ventana descartada aún no escribió ninguna fila.
            if (size < maximumSize && offset % (size * 2) == 0 && budget.HasSpareCapacity && characters <= 262_144)
                size *= 2;
        }
    }
}
