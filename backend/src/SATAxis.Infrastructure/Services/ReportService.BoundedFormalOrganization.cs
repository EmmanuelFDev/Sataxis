using System.Data;
using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ReportService
{
    private static bool IsBoundedFormalList(string code) => code.ToUpperInvariant() is
        "LIST_ORGANIZATION_UNITS" or "LIST_ORGANIZATION_UNIT_TYPES" or "LIST_BUSINESS_PROCESSES"
        or "LIST_COST_CENTERS" or "LIST_POSITIONS" or "LIST_LABOR_ROLES";

    private sealed class FormalListRecord
    {
        public long Id { get; init; }
        public Guid PublicId { get; init; }
        public string Name { get; init; } = "";
        public string Code { get; init; } = "";
        public string Description { get; init; } = "";
        public string Status { get; init; } = "";
        public string TypeName { get; init; } = "";
        public string ResponsibleName { get; init; } = "";
        public string Criticality { get; init; } = "";
        public DateTimeOffset ModifiedAt { get; init; }
    }

    private IQueryable<FormalListRecord> FormalListQuery(string code) => code.ToUpperInvariant() switch
    {
        "LIST_ORGANIZATION_UNITS" =>
            from unit in _db.OrganizationUnits.IgnoreQueryFilters().AsNoTracking()
            where !unit.IsDeleted
            join type in _db.OrganizationUnitTypes.IgnoreQueryFilters().AsNoTracking()
                on unit.OrganizationUnitTypeId equals type.Id into types
            from type in types.DefaultIfEmpty()
            join person in _db.Persons.IgnoreQueryFilters().AsNoTracking()
                on unit.ResponsiblePersonId equals person.Id into people
            from person in people.DefaultIfEmpty()
            select new FormalListRecord { Id = unit.Id, PublicId = unit.PublicId, Name = unit.Name, Code = unit.Code,
                Description = unit.Description, Status = unit.Status, TypeName = type == null ? "" : type.Name,
                ResponsibleName = person == null ? "" : (person.FirstName + " " + person.LastName).Trim() },
        "LIST_ORGANIZATION_UNIT_TYPES" => _db.OrganizationUnitTypes.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted)
            .Select(x => new FormalListRecord { Id = x.Id, PublicId = x.PublicId, Name = x.Name, Code = x.Code,
                Description = x.Description, Status = x.Status }),
        "LIST_BUSINESS_PROCESSES" => _db.BusinessProcesses.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted)
            .Select(x => new FormalListRecord { Id = x.Id, PublicId = x.PublicId, Name = x.Name, Code = x.Code,
                Description = x.Description, Status = x.Status }),
        "LIST_COST_CENTERS" => _db.CostCenters.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted)
            .Select(x => new FormalListRecord { Id = x.Id, PublicId = x.PublicId, Name = x.Name, Code = x.Code, Status = x.Status }),
        "LIST_POSITIONS" =>
            from position in _db.Positions.IgnoreQueryFilters().AsNoTracking()
            where !position.IsDeleted
            join person in _db.Persons.IgnoreQueryFilters().AsNoTracking()
                on position.ResponsiblePersonId equals person.Id into people
            from person in people.DefaultIfEmpty()
            select new FormalListRecord { Id = position.Id, PublicId = position.PublicId, Name = position.Name, Code = position.Code,
                Description = position.Description, Status = position.Status, Criticality = position.Criticality,
                ResponsibleName = person == null ? "" : (person.FirstName + " " + person.LastName).Trim() },
        "LIST_LABOR_ROLES" => _db.LaborRoles.IgnoreQueryFilters().AsNoTracking().Where(x => !x.IsDeleted)
            .Select(x => new FormalListRecord { Id = x.Id, PublicId = x.PublicId, Name = x.Name, Code = x.Code,
                Description = x.Description, Status = x.Status, Criticality = x.Criticality, ModifiedAt = x.UpdatedAt ?? x.CreatedAt }),
        _ => throw new ArgumentException("El listado de Organización Formal no está disponible.")
    };

    private async Task<BoundedListPage> ReadFormalListPageAsync(string code, IReadOnlyDictionary<string, string> filters,
        int requestedPage, int size, CancellationToken ct, BoundedListPage? knownSummary = null)
    {
        var query = FormalListQuery(code);
        var status = NormalizeFormalOrgStatusFilter(filters);
        if (!string.IsNullOrWhiteSpace(status)) query = query.Where(x => x.Status == status);
        var term = OptionalReportFilter(filters, "search")?.Trim();
        var units = code.Equals("LIST_ORGANIZATION_UNITS", StringComparison.OrdinalIgnoreCase);
        if (units && OptionalReportFilter(filters,"catalogScope") == "table")
            query = query.Where(row => _db.OrganizationUnits.IgnoreQueryFilters().Any(unit => unit.Id == row.Id
                && _db.OrganizationUnitTypes.IgnoreQueryFilters().Any(type => type.Id == unit.OrganizationUnitTypeId && !type.IsDeleted)));
        if (units && Guid.TryParse(OptionalReportFilter(filters, "organizationUnitTypeId"), out var organizationUnitTypeId))
            query = query.Where(row => _db.OrganizationUnits.IgnoreQueryFilters().Any(unit => unit.Id == row.Id
                && _db.OrganizationUnitTypes.IgnoreQueryFilters().Any(type => type.Id == unit.OrganizationUnitTypeId
                    && type.PublicId == organizationUnitTypeId)));
        if (units && Guid.TryParse(OptionalReportFilter(filters, "responsiblePersonId"), out var responsiblePersonId))
            query = query.Where(row => _db.OrganizationUnits.IgnoreQueryFilters().Any(unit => unit.Id == row.Id
                && _db.Persons.IgnoreQueryFilters().Any(person => person.Id == unit.ResponsiblePersonId
                    && person.PublicId == responsiblePersonId)));
        if (!string.IsNullOrWhiteSpace(term))
        {
            query = _db.Database.IsSqlServer()
                ? query.Where(x => EF.Functions.Collate(x.Name, "Modern_Spanish_100_CI_AI").Contains(term)
                    || EF.Functions.Collate(x.Code, "Modern_Spanish_100_CI_AI").Contains(term)
                    || EF.Functions.Collate(x.Description, "Modern_Spanish_100_CI_AI").Contains(term)
                    || units && EF.Functions.Collate(x.TypeName, "Modern_Spanish_100_CI_AI").Contains(term))
                : query.Where(x => ContainsInsensitive(x.Name, term) || ContainsInsensitive(x.Code, term)
                    || ContainsInsensitive(x.Description, term) || units && ContainsInsensitive(x.TypeName, term));
        }
        var total = knownSummary?.Total ?? await query.CountAsync(ct);
        var page = Math.Clamp(requestedPage, 1, Math.Max(1, (int)Math.Ceiling(total / (double)size)));
        IReadOnlyDictionary<string, string> kpis = knownSummary?.Kpis ?? BoundedListKpis(total);
        if (knownSummary is null && code.Contains("ORGANIZATION", StringComparison.OrdinalIgnoreCase))
        {
            var active = await query.CountAsync(x => x.Status == "Active" || x.Status == "Activo", ct);
            var companies = units ? await query.CountAsync(x => x.TypeName == "Empresa", ct) : 0;
            kpis = new Dictionary<string, string>
            {
                ["Filas"] = total.ToString(CultureInfo.InvariantCulture), ["Activos"] = active.ToString(CultureInfo.InvariantCulture),
                ["Empresas"] = companies.ToString(CultureInfo.InvariantCulture),
                ["Unidades organizativas"] = (total - companies).ToString(CultureInfo.InvariantCulture), ["Personas"] = "0"
            };
        }
        var sort = (OptionalReportFilter(filters, "sortBy") ?? "name").Trim().ToLowerInvariant();
        var descending = string.Equals(OptionalReportFilter(filters, "sortDir"), "desc", StringComparison.OrdinalIgnoreCase);
        var ordered = OrderFormalList(query, code, sort, descending);
        // Description interviene en búsqueda, pero no se transporta al proceso.
        var records = await ordered.Skip(checked((page - 1) * size)).Take(size).Select(x => new FormalListRecord
        {
            Id = x.Id, PublicId = x.PublicId, Name = x.Name, Code = x.Code, Status = x.Status,
            TypeName = x.TypeName, ResponsibleName = x.ResponsibleName, Criticality = x.Criticality, ModifiedAt = x.ModifiedAt
        }).ToListAsync(ct);
        var entity = code.ToUpperInvariant() switch
        {
            "LIST_ORGANIZATION_UNITS" => nameof(OrganizationUnit), "LIST_ORGANIZATION_UNIT_TYPES" => nameof(OrganizationUnitType),
            "LIST_BUSINESS_PROCESSES" => nameof(BusinessProcess), "LIST_COST_CENTERS" => nameof(CostCenter),
            "LIST_POSITIONS" => nameof(Position), _ => nameof(LaborRole)
        };
        var pending = await LoadVisiblePendingOperationsAsync(entity, records.ToDictionary(x => x.Id, x => x.PublicId), ct);
        var rows = records.Select(x =>
        {
            var row = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["__sort_id"] = x.Id.ToString(CultureInfo.InvariantCulture), ["nombre"] = x.Name, ["codigo"] = x.Code,
                ["estado"] = StatusLabel(x.Status), ["tareas_pendientes"] = pending.GetValueOrDefault(x.Id) ?? ""
            };
            if (units)
            {
                row["tipo"] = string.IsNullOrWhiteSpace(x.TypeName) ? "—" : x.TypeName;
                row["responsable"] = string.IsNullOrWhiteSpace(x.ResponsibleName) ? "Sin responsable" : x.ResponsibleName;
            }
            if (code.Equals("LIST_POSITIONS", StringComparison.OrdinalIgnoreCase))
                row["responsable"] = string.IsNullOrWhiteSpace(x.ResponsibleName) ? "Sin asignar" : x.ResponsibleName;
            if (code.ToUpperInvariant() is "LIST_POSITIONS" or "LIST_LABOR_ROLES") row["criticidad"] = SeverityLabel(x.Criticality);
            if (code.Equals("LIST_LABOR_ROLES", StringComparison.OrdinalIgnoreCase)) row["modificado"] = FormatDate(x.ModifiedAt);
            return row;
        }).ToList();
        EnsureListCharacters(rows);
        return new(rows, total, page, kpis);
    }

    private IOrderedQueryable<FormalListRecord> OrderFormalList(IQueryable<FormalListRecord> query, string code, string sort, bool descending)
    {
        var positions = code.Equals("LIST_POSITIONS", StringComparison.OrdinalIgnoreCase);
        var laborRoles = code.Equals("LIST_LABOR_ROLES", StringComparison.OrdinalIgnoreCase);
        IOrderedQueryable<FormalListRecord> ordered;
        if ((positions || laborRoles) && sort is "criticality" or "criticidad")
        {
            Expression<Func<FormalListRecord, int>> rank = x => x.Criticality.ToLower() == "low" || x.Criticality.ToLower() == "baja" ? 1
                : x.Criticality.ToLower() == "medium" || x.Criticality.ToLower() == "media" ? 2
                : x.Criticality.ToLower() == "high" || x.Criticality.ToLower() == "alta" ? 3
                : x.Criticality.ToLower() == "critical" || x.Criticality.ToLower() == "crítica" || x.Criticality.ToLower() == "critica" ? 4 : 0;
            ordered = descending ? query.OrderByDescending(rank) : query.OrderBy(rank);
        }
        else if (laborRoles && sort is "updatedat" or "modificado")
            ordered = descending ? query.OrderByDescending(x => x.ModifiedAt) : query.OrderBy(x => x.ModifiedAt);
        else
        {
            Expression<Func<FormalListRecord, string>> key = sort switch
            {
                "code" or "codigo" => x => x.Code,
                "typename" or "tipo" when code.Equals("LIST_ORGANIZATION_UNITS", StringComparison.OrdinalIgnoreCase) => x => x.TypeName,
                "responsiblepersonid" or "responsable" when code.Equals("LIST_ORGANIZATION_UNITS", StringComparison.OrdinalIgnoreCase) => x => x.ResponsibleName,
                "responsiblepersonname" or "responsable" when positions => x => x.ResponsibleName,
                "status" or "estado" => x => x.Status == "Active" ? "Activo" : x.Status == "Inactive" ? "Inactivo"
                    : x.Status == "Terminated" ? "Baja" : x.Status == "Closed" ? "Cerrado" : x.Status == "Completed" ? "Completado"
                    : x.Status == "Running" ? "En ejecución" : x.Status == "Pending" ? "Pendiente" : x.Status,
                _ => x => x.Name
            };
            var trimmed = Expression.Lambda<Func<FormalListRecord, string>>(Expression.Call(key.Body, nameof(string.Trim), Type.EmptyTypes), key.Parameters);
            var absent = Expression.Lambda<Func<FormalListRecord, bool>>(
                Expression.OrElse(Expression.Equal(key.Body, Expression.Constant(null, typeof(string))),
                    Expression.Equal(trimmed.Body, Expression.Constant(""))), key.Parameters);
            ordered = query.OrderBy(absent);
            var text = FormalListTextKey(trimmed);
            ordered = descending ? ordered.ThenByDescending(text) : ordered.ThenBy(text);
        }
        return ordered.ThenBy(FormalListTextKey(x => x.Name.Trim())).ThenBy(x => x.Id);
    }

    private Expression<Func<FormalListRecord, string>> FormalListTextKey(Expression<Func<FormalListRecord, string>> key)
    {
        if (!_db.Database.IsSqlServer()) return key;
        var method = typeof(RelationalDbFunctionsExtensions).GetMethods().Single(x => x.Name == nameof(RelationalDbFunctionsExtensions.Collate)
            && x.IsGenericMethodDefinition).MakeGenericMethod(typeof(string));
        return Expression.Lambda<Func<FormalListRecord, string>>(Expression.Call(method, Expression.Constant(EF.Functions),
            key.Body, Expression.Constant("Modern_Spanish_100_CI_AI")), key.Parameters);
    }
}
