using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

internal static class AccountDisplayOrdering
{
    public static IQueryable<Account> Apply(
        IQueryable<Account> query, SataxisDbContext db, string field, string? direction)
    {
        var descending = string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase);
        // IgnoreQueryFilters de los joins no debe incluir Cuentas eliminadas en el listado.
        query = query.Where(x => !x.IsDeleted);
        if (string.Equals(field, "accountType", StringComparison.OrdinalIgnoreCase)
            || string.Equals(field, "status", StringComparison.OrdinalIgnoreCase))
        {
            var labels = string.Equals(field, "accountType", StringComparison.OrdinalIgnoreCase)
                ? query.Select(x => new { Account = x, Label =
                    x.AccountType == "Named" ? "Personal" : x.AccountType == "Technical" ? "Técnica" :
                    x.AccountType == "Service" ? "Servicio" : x.AccountType == "Privileged" ? "Privilegiada" :
                    x.AccountType == "Shared" ? "Compartida" : x.AccountType })
                : query.Select(x => new { Account = x, Label =
                    x.Status == "Active" ? "Activo" : x.Status == "Inactive" ? "Inactivo" :
                    x.Status == "Disabled" ? "Deshabilitado" : x.Status == "Blocked" ? "Bloqueado" : x.Status });
            return (descending
                ? labels.OrderBy(x => x.Label == null || x.Label == "").ThenByDescending(x => x.Label ?? "").ThenBy(x => x.Account.Id)
                : labels.OrderBy(x => x.Label == null || x.Label == "").ThenBy(x => x.Label ?? "").ThenBy(x => x.Account.Id))
                .Select(x => x.Account);
        }
        if (string.Equals(field, "username", StringComparison.OrdinalIgnoreCase))
        {
            return descending
                ? query.OrderBy(x => x.Username == null || x.Username == "").ThenByDescending(x => x.Username)
                    .ThenBy(x => x.Domain == null || x.Domain == "").ThenByDescending(x => x.Domain ?? "").ThenBy(x => x.Id)
                : query.OrderBy(x => x.Username == null || x.Username == "").ThenBy(x => x.Username)
                    .ThenBy(x => x.Domain == null || x.Domain == "").ThenBy(x => x.Domain ?? "").ThenBy(x => x.Id);
        }

        // Las referencias conservadas resuelven la misma etiqueta en la respuesta y en el orden.
        var isPerson = string.Equals(field, "person", StringComparison.OrdinalIgnoreCase);
        var isEmployeeNumber = string.Equals(field, "personEmployeeNumber", StringComparison.OrdinalIgnoreCase);
        var identities = isPerson || isEmployeeNumber
            ? from account in query
              join person in db.Persons.IgnoreQueryFilters() on account.PersonId equals (long?)person.Id into people
              from person in people.DefaultIfEmpty()
              select new
              {
                  Account = account,
                  Name = person == null ? null : (isEmployeeNumber
                      ? person.EmployeeNumber
                      : ((person.LastName ?? "") + " " + (person.FirstName ?? "")).Trim()),
                  Code = person == null ? null : (isEmployeeNumber
                      ? ((person.LastName ?? "") + " " + (person.FirstName ?? "")).Trim()
                      : person.EmployeeNumber)
              }
            : from account in query
              join platform in db.TechnicalPlatforms.IgnoreQueryFilters() on account.TechnicalPlatformId equals platform.Id into platforms
              from platform in platforms.DefaultIfEmpty()
              select new
              {
                  Account = account,
                  Name = platform == null ? null : platform.Name,
                  Code = platform == null ? null : platform.Code
              };

        var ordered = descending
            ? identities.OrderBy(x => x.Name == null || x.Name == "").ThenByDescending(x => x.Name ?? "")
                .ThenBy(x => x.Code == null || x.Code == "").ThenByDescending(x => x.Code ?? "").ThenBy(x => x.Account.Id)
            : identities.OrderBy(x => x.Name == null || x.Name == "").ThenBy(x => x.Name ?? "")
                .ThenBy(x => x.Code == null || x.Code == "").ThenBy(x => x.Code ?? "").ThenBy(x => x.Account.Id);
        return ordered.Select(x => x.Account);
    }
}
