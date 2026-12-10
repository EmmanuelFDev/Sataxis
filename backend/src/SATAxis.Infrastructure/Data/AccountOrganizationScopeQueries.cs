using Microsoft.EntityFrameworkCore;
using SATAxis.Application.DynamicQueries;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Data;

public static class AccountOrganizationScopeQueries
{
    public const string PersonFilterName = "personId";
    public const string TechnicalPlatformFilterName = "technicalPlatformId";

    public static bool IsAccountFilter(string name) =>
        PersonOrganizationScopeQueries.IsScopeFilter(name)
        || string.Equals(name, PersonFilterName, StringComparison.OrdinalIgnoreCase)
        || string.Equals(name, TechnicalPlatformFilterName, StringComparison.OrdinalIgnoreCase);

    public static async Task<IQueryable<Account>> ApplyAsync(
        IQueryable<Account> accounts,
        SataxisDbContext db,
        IReadOnlyDictionary<string, string> filters,
        DateTimeOffset instant,
        CancellationToken cancellationToken)
    {
        var personFilter = filters.FirstOrDefault(filter =>
            string.Equals(filter.Key, PersonFilterName, StringComparison.OrdinalIgnoreCase)).Value;
        if (!string.IsNullOrWhiteSpace(personFilter))
        {
            var personPublicId = ParsePublicId(personFilter, PersonFilterName);
            var personIds = db.Persons.AsNoTracking()
                .Where(person => !person.IsDeleted && person.PublicId == personPublicId)
                .Select(person => person.Id);
            accounts = accounts.Where(account => account.PersonId.HasValue
                && personIds.Contains(account.PersonId.Value));
        }

        var platformFilter = filters.FirstOrDefault(filter =>
            string.Equals(filter.Key, TechnicalPlatformFilterName, StringComparison.OrdinalIgnoreCase)).Value;
        if (!string.IsNullOrWhiteSpace(platformFilter))
        {
            var platformPublicId = ParsePublicId(platformFilter, TechnicalPlatformFilterName);
            var platformIds = db.TechnicalPlatforms.AsNoTracking()
                .Where(platform => !platform.IsDeleted && platform.PublicId == platformPublicId)
                .Select(platform => platform.Id);
            accounts = accounts.Where(account => platformIds.Contains(account.TechnicalPlatformId));
        }

        if (!filters.Keys.Any(PersonOrganizationScopeQueries.IsScopeFilter)) return accounts;
        var people = await PersonOrganizationScopeQueries.ApplyAsync(
            db.Persons.AsNoTracking(), db, filters, instant, cancellationToken);
        var scopedPersonIds = people.Select(person => person.Id);
        return accounts.Where(account => !account.IsDeleted
            && account.PersonId.HasValue && scopedPersonIds.Contains(account.PersonId.Value));
    }

    private static Guid ParsePublicId(string rawValue, string filterName)
    {
        if (Guid.TryParse(rawValue, out var publicId) && publicId != Guid.Empty) return publicId;
        throw DynamicEntityQueryException.BadRequest(
            "PUBLIC_IDENTIFIER_INVALID",
            $"El filtro '{filterName}' debe recibir un identificador público válido.",
            $"filter.{filterName}");
    }
}
