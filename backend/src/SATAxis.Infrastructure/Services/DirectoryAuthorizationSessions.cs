using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Services;

public static class DirectoryAuthorizationSessions
{
    internal static async Task RecordAsync(SataxisDbContext db, Guid id, SysUser user, string revision,
        IEnumerable<string> verifiedGroups, DateTimeOffset verifiedAt, DateTimeOffset expiresAt, CancellationToken ct)
    {
        db.SysDirectoryAuthorizationSessions.Add(new SysDirectoryAuthorizationSession
        {
            Id = id,
            SysUserId = user.Id,
            DirectoryRevision = revision,
            DirectoryIdentity = Identity(user.ExternalObjectId, user.ExternalSecurityIdentifier),
            VerifiedAt = verifiedAt,
            ExpiresAt = expiresAt,
            VerifiedGroupsJson = JsonSerializer.Serialize(verifiedGroups.Order(StringComparer.OrdinalIgnoreCase))
        });
        await db.SaveChangesAsync(ct);
    }

    internal static async Task<IReadOnlyCollection<string>> ForSessionAsync(SataxisDbContext db,
        long userId, string identity, ICurrentSysUserService actor, CancellationToken ct)
    {
        if (actor.DirectoryAuthorizationSessionId is not Guid sessionId)
            return actor.ExternalGroupAccountNames;

        var configuration = await ExternalDirectoryConfiguration.ReadStateAsync(db, ct);
        if (!configuration.Enabled || !configuration.ResolveGroups || configuration.ConnectionId is null
            || !string.Equals(configuration.SessionRevision, actor.DirectoryAuthorizationRevision, StringComparison.Ordinal))
            return [];

        var session = await db.SysDirectoryAuthorizationSessions.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == sessionId && row.SysUserId == userId, ct);
        return ReadGroups(session, actor.DirectoryAuthorizationRevision, identity, DateTimeOffset.UtcNow);
    }

    internal static Task<IReadOnlyCollection<string>> ForActorAsync(SataxisDbContext db, SysUser user,
        ICurrentSysUserService? actor, CancellationToken ct)
    {
        if (actor?.SysUserPublicId == user.PublicId)
            return ForSessionAsync(db, user.Id, Identity(user.ExternalObjectId, user.ExternalSecurityIdentifier), actor, ct);
        return user.UserType == SysUserTypes.ExternalAd || user.AuthenticationSource == SysAuthenticationSources.ActiveDirectory
            ? ForLatestSignInAsync(db, user.Id, ct)
            : Task.FromResult<IReadOnlyCollection<string>>([]);
    }

    internal static async Task<IReadOnlyCollection<string>> ForLatestSignInAsync(SataxisDbContext db,
        long userId, CancellationToken ct)
    {
        var configuration = await ExternalDirectoryConfiguration.ReadStateAsync(db, ct);
        if (!configuration.Enabled || !configuration.ResolveGroups || configuration.ConnectionId is null) return [];

        var user = await db.SysUsers.AsNoTracking().Where(user => user.Id == userId)
            .Select(user => new { user.LastDirectorySyncAt, user.ExternalObjectId, user.ExternalSecurityIdentifier }).SingleOrDefaultAsync(ct);
        if (user?.LastDirectorySyncAt is not DateTimeOffset lastVerification) return [];
        var session = await db.SysDirectoryAuthorizationSessions.AsNoTracking()
            .Where(row => row.SysUserId == userId && row.VerifiedAt == lastVerification)
            .OrderByDescending(row => row.Id).FirstOrDefaultAsync(ct);
        return ReadGroups(session, configuration.SessionRevision,
            Identity(user.ExternalObjectId, user.ExternalSecurityIdentifier), DateTimeOffset.UtcNow);
    }

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyCollection<string>>> LatestVerifiedGroupsAsync(
        SataxisDbContext db, CancellationToken ct)
    {
        var configuration = await ExternalDirectoryConfiguration.ReadStateAsync(db, ct);
        if (!configuration.Enabled || !configuration.ResolveGroups || configuration.ConnectionId is null)
            return new Dictionary<long, IReadOnlyCollection<string>>();

        var now = DateTimeOffset.UtcNow;
        var rows = await (from user in db.SysUsers.AsNoTracking()
                          where user.IsActive && (user.UserType == SysUserTypes.ExternalAd
                              || user.AuthenticationSource == SysAuthenticationSources.ActiveDirectory)
                          from session in db.SysDirectoryAuthorizationSessions.AsNoTracking()
                              .Where(session => session.SysUserId == user.Id && session.VerifiedAt == user.LastDirectorySyncAt)
                              .OrderByDescending(session => session.Id).Take(1)
                          select new { user.Id, user.ExternalObjectId, user.ExternalSecurityIdentifier, Session = session })
            .ToListAsync(ct);
        return rows.ToDictionary(row => row.Id, row => ReadGroups(row.Session, configuration.SessionRevision,
            Identity(row.ExternalObjectId, row.ExternalSecurityIdentifier), now));
    }

    public static async Task RemoveExpiredAsync(SataxisDbContext db, DateTimeOffset now, CancellationToken ct)
    {
        const int batchSize = 256;
        await db.SysDirectoryAuthorizationSessions.Where(session => session.ExpiresAt <= now)
            .OrderBy(session => session.ExpiresAt).ThenBy(session => session.Id).Take(batchSize).ExecuteDeleteAsync(ct);
    }

    private static IReadOnlyCollection<string> ReadGroups(SysDirectoryAuthorizationSession? session,
        string? revision, string identity, DateTimeOffset now)
    {
        if (session is null || session.ExpiresAt <= now
            || !string.Equals(session.DirectoryRevision, revision, StringComparison.Ordinal)
            || !string.Equals(session.DirectoryIdentity, identity, StringComparison.Ordinal))
            return [];
        try
        {
            return JsonSerializer.Deserialize<string[]>(session.VerifiedGroupsJson) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    internal static string Identity(string? objectId, string? securityIdentifier)
    {
        var value = $"{objectId?.Trim().ToUpperInvariant()}\n{securityIdentifier?.Trim().ToUpperInvariant()}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }
}

internal sealed class DirectoryAuthorizationSessionRetention(SataxisDbContext db) : IDirectoryAuthorizationSessionRetention
{
    public Task RemoveExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
        DirectoryAuthorizationSessions.RemoveExpiredAsync(db, now, cancellationToken);
}
