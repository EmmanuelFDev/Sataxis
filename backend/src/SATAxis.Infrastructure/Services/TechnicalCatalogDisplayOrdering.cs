using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class TechnicalCatalogDisplayOrdering
{
    public static IQueryable<TechnicalPlatform> ApplyPlatform(
        IQueryable<TechnicalPlatform> query, SataxisDbContext db, string field, string? direction)
    {
        var descending = string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(field, "status", StringComparison.OrdinalIgnoreCase))
            return descending
                ? query.OrderByDescending(x => x.Status == "Active" ? "Activo" : "Inactivo").ThenBy(x => x.Id)
                : query.OrderBy(x => x.Status == "Active" ? "Activo" : "Inactivo").ThenBy(x => x.Id);

        if (string.Equals(field, "type", StringComparison.OrdinalIgnoreCase))
        {
            var types = query.Select(x => new
            {
                Entity = x,
                Label = x.Type == "Directory" ? "Directorio" : x.Type == "Database" ? "Base de datos"
                    : x.Type == "CoreBanking" ? "Core bancario" : x.Type == "Legacy" ? "Sistema legado"
                    : x.Type == "Application" ? "Aplicación" : x.Type == "Infrastructure" ? "Infraestructura" : x.Type
            });
            return (descending ? types.OrderByDescending(x => x.Label).ThenBy(x => x.Entity.Id)
                : types.OrderBy(x => x.Label).ThenBy(x => x.Entity.Id)).Select(x => x.Entity);
        }

        var technical = string.Equals(field, "technicalOwnerPersonId", StringComparison.OrdinalIgnoreCase);
        var security = string.Equals(field, "securityOwnerPersonId", StringComparison.OrdinalIgnoreCase);
        var rows = from entity in query
                   join person in db.Persons.IgnoreQueryFilters()
                       on (technical ? entity.TechnicalOwnerPersonId : security ? entity.SecurityOwnerPersonId : entity.FunctionalOwnerPersonId)
                       equals (long?)person.Id into owners
                   from person in owners.DefaultIfEmpty()
                   select new
                   {
                       Entity = entity,
                       Name = person == null ? "" : ((person.FirstName ?? "") + " " + (person.LastName ?? "")).Trim(),
                       EmployeeNumber = person == null ? "" : (person.EmployeeNumber ?? "").Trim(),
                   };
        return (descending
            ? rows.OrderBy(x => x.Name == "").ThenByDescending(x => x.Name)
                .ThenBy(x => x.EmployeeNumber == "").ThenByDescending(x => x.EmployeeNumber).ThenBy(x => x.Entity.Id)
            : rows.OrderBy(x => x.Name == "").ThenBy(x => x.Name)
                .ThenBy(x => x.EmployeeNumber == "").ThenBy(x => x.EmployeeNumber).ThenBy(x => x.Entity.Id))
            .Select(x => x.Entity);
    }

    public static IQueryable<SoDRule> ApplyRule(
        IQueryable<SoDRule> query, SataxisDbContext db, string field, string? direction)
    {
        var descending = string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase);
        if (string.Equals(field, "status", StringComparison.OrdinalIgnoreCase))
            return ApplyStatus(query, db, "SoDRule", descending, inactiveFallback: false);

        var rows = from entity in query
                   join platform in db.TechnicalPlatforms.IgnoreQueryFilters() on entity.TechnicalPlatformId equals (long?)platform.Id into platforms
                   from platform in platforms.DefaultIfEmpty()
                   select new
                   {
                       Entity = entity,
                       Name = !entity.TechnicalPlatformId.HasValue ? "Todos" : platform == null ? "" : (platform.Name ?? "").Trim(),
                       Code = platform == null ? "" : (platform.Code ?? "").Trim(),
                   };
        return (descending
            ? rows.OrderBy(x => x.Name == "").ThenByDescending(x => x.Name)
                .ThenBy(x => x.Code == "").ThenByDescending(x => x.Code).ThenBy(x => x.Entity.Id)
            : rows.OrderBy(x => x.Name == "").ThenBy(x => x.Name)
                .ThenBy(x => x.Code == "").ThenBy(x => x.Code).ThenBy(x => x.Entity.Id))
            .Select(x => x.Entity);
    }

    private static IQueryable<TEntity> ApplyStatus<TEntity>(IQueryable<TEntity> query, SataxisDbContext db,
        string entityType, bool descending, bool inactiveFallback) where TEntity : BaseEntity
    {
        var pending = CatalogDeletionDisplayQuery.Pending(db, entityType);
        var rows = query.Select(entity => new
        {
            Entity = entity,
            Label = pending.Any(task => task.EntityId == entity.Id) ? "Eliminación pendiente"
                : EF.Property<string>(entity, "Status") == "Active" ? "Activo"
                : inactiveFallback || EF.Property<string>(entity, "Status") == "Inactive" ? "Inactivo"
                : (EF.Property<string>(entity, "Status") ?? "").Trim(),
        });
        return (descending ? rows.OrderBy(x => x.Label == "").ThenByDescending(x => x.Label).ThenBy(x => x.Entity.Id)
            : rows.OrderBy(x => x.Label == "").ThenBy(x => x.Label).ThenBy(x => x.Entity.Id)).Select(x => x.Entity);
    }
}
