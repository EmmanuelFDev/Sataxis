using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Persistence;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal sealed record ReportUserIdentity(long InternalId, Guid Id, string Username, string PersonName, string Email)
{
    internal string AccountDisplayName { get; init; } = string.Empty;
}

/// <summary>Identidad de los actores de reportes; no resuelve Cuentas técnicas ni nombres libres.</summary>
internal static class ReportUserPresentation
{
    internal static bool IsUserColumn(string column) => column.ToLowerInvariant() is
        "usuario" or "solicitante" or "solicitado_por" or "autor_motivo" or "decisor" or "designado";

    internal static Task<List<ReportUserIdentity>> ReadAsync(SataxisDbContext db,
        IEnumerable<long?>? internalIds = null, IEnumerable<Guid>? publicIds = null,
        IEnumerable<string>? usernames = null, CancellationToken ct = default)
        => ReadAsync(new EfApplicationDataSession(db), internalIds, publicIds, usernames, ct);

    internal static async Task<List<ReportUserIdentity>> ReadAsync(IApplicationDataSession db,
        IEnumerable<long?>? internalIds = null, IEnumerable<Guid>? publicIds = null,
        IEnumerable<string>? usernames = null, CancellationToken ct = default)
    {
        var ids = (internalIds ?? []).Where(x => x.HasValue).Select(x => x!.Value).Distinct().ToArray();
        var publicKeys = (publicIds ?? []).Distinct().ToArray();
        var names = (usernames ?? []).Where(x => !string.IsNullOrWhiteSpace(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        if (ids.Length == 0 && publicKeys.Length == 0 && names.Length == 0) return [];
        var users = db.QueryAll<SysUser>().AsNoTracking();
        // No enviar criterios vacíos unidos con OR: SQL puede recorrer Usuarios
        // y reevaluar OPENJSON para cada fila. Unir sólo claves de criterios reales.
        IQueryable<long>? matchingIds = null;
        if (ids.Length > 0) matchingIds = users.Where(user => ids.Contains(user.Id)).Select(user => user.Id);
        if (publicKeys.Length > 0)
        {
            var matches = users.Where(user => publicKeys.Contains(user.PublicId)).Select(user => user.Id);
            matchingIds = matchingIds is null ? matches : matchingIds.Union(matches);
        }
        if (names.Length > 0)
        {
            var matches = users.Where(user => names.Contains(user.Username)).Select(user => user.Id);
            matchingIds = matchingIds is null ? matches : matchingIds.Union(matches);
        }
        return await (from user in users.Where(user => matchingIds!.Contains(user.Id))
            join person in db.QueryAll<Person>().AsNoTracking() on user.PersonId equals (long?)person.Id into persons
            from person in persons.DefaultIfEmpty()
            select new ReportUserIdentity(user.Id, user.PublicId, user.Username,
                person == null ? string.Empty : (person.FirstName + " " + person.LastName).Trim(), user.Email)
            {
                AccountDisplayName = user.DisplayName
            })
            .ToListAsync(ct);
    }

    internal static string Format(string? username, string? personName, string fallback = "—")
    {
        var user = SingleLine(username);
        if (user.Length == 0) return fallback;
        var person = SingleLine(personName);
        return person.Length == 0 || person.Equals(user, StringComparison.OrdinalIgnoreCase)
            ? user : user + "\n" + person;
    }

    internal static string Join(IEnumerable<string> users) => string.Join("\n\n", users
        .Where(x => !string.IsNullOrWhiteSpace(x) && x != "—").Distinct(StringComparer.OrdinalIgnoreCase));

    private static string SingleLine(string? value) => (value ?? string.Empty).Replace('\r', ' ').Replace('\n', ' ').Trim();
}
