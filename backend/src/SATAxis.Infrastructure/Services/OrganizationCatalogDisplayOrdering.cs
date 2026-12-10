using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class OrganizationCatalogDisplayOrdering
{
    public static IQueryable<TEntity> Apply<TEntity>(
        IQueryable<TEntity> query, SataxisDbContext db, string field, string? direction, string entityType)
        where TEntity : BaseEntity
    {
        var descending = string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(field, "criticality", StringComparison.OrdinalIgnoreCase))
            return CatalogLevelDisplayOrdering.Apply(query, "Criticality", descending, indicatorLabels: true);

        if (string.Equals(field, "name", StringComparison.OrdinalIgnoreCase))
        {
            var rows = query.Select(entity => new
            {
                Entity = entity,
                Name = (EF.Property<string>(entity, "Name") ?? "").Trim(),
                Code = (EF.Property<string>(entity, "Code") ?? "").Trim(),
            });
            return (descending
                ? rows.OrderBy(x => x.Name == "").ThenByDescending(x => x.Name)
                    .ThenBy(x => x.Code == "").ThenByDescending(x => x.Code).ThenBy(x => x.Entity.Id)
                : rows.OrderBy(x => x.Name == "").ThenBy(x => x.Name)
                    .ThenBy(x => x.Code == "").ThenBy(x => x.Code).ThenBy(x => x.Entity.Id))
                .Select(x => x.Entity);
        }

        if (string.Equals(field, "companyId", StringComparison.OrdinalIgnoreCase))
        {
            var rows = from entity in query
                       join company in db.Companies on EF.Property<long?>(entity, "CompanyId") equals (long?)company.Id into companies
                       from company in companies.DefaultIfEmpty()
                       select new { Entity = entity, Name = company == null ? "" : (company.Name ?? "").Trim() };
            return (descending ? rows.OrderBy(x => x.Name == "").ThenByDescending(x => x.Name).ThenBy(x => x.Entity.Id)
                : rows.OrderBy(x => x.Name == "").ThenBy(x => x.Name).ThenBy(x => x.Entity.Id)).Select(x => x.Entity);
        }

        var deletionOnly = string.Equals(field, "deletionPending", StringComparison.OrdinalIgnoreCase);
        if (deletionOnly || entityType is "CostCenter" or "BusinessProcess" or "OrganizationUnitType")
        {
            var pending = CatalogDeletionDisplayQuery.Pending(db, entityType);
            var rows = query.Select(entity => new
            {
                Entity = entity,
                Label = pending.Any(task => task.EntityId == entity.Id) ? "Eliminación pendiente"
                    : deletionOnly ? "Sin cambios" : EF.Property<string>(entity, "Status") == "Active" ? "Activo" : "Inactivo",
            });
            return (descending ? rows.OrderByDescending(x => x.Label).ThenBy(x => x.Entity.Id)
                : rows.OrderBy(x => x.Label).ThenBy(x => x.Entity.Id)).Select(x => x.Entity);
        }

        // En Posiciones y Roles Laborales el Estado es independiente de la solicitud de baja.
        var statuses = query.Select(entity => new
        {
            Entity = entity,
            Label = EF.Property<string>(entity, "Status") == "Active" ? "Activo" : "Inactivo",
        });
        return (descending ? statuses.OrderByDescending(x => x.Label).ThenBy(x => x.Entity.Id)
            : statuses.OrderBy(x => x.Label).ThenBy(x => x.Entity.Id)).Select(x => x.Entity);
    }
}
