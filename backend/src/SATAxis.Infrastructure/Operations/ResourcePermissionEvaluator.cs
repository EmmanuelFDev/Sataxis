using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Auth;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static class CatalogResourcePermissions
{
    internal static IEnumerable<string> ForLogicalAccountDecisions(IReadOnlyList<LogicalAccountRequirementDecision>? decisions)
    {
        if (decisions is null || !decisions.Any(decision => decision.Mode != LogicalAccountDecisionMode.Deferred))
            yield break;
        yield return AccountPermissions.Read;
        yield return AccountPermissions.ManageRecipients;
        if (decisions.Any(decision => decision.Mode is LogicalAccountDecisionMode.Automatic or LogicalAccountDecisionMode.Manual))
            yield return AccountPermissions.Create;
        if (decisions.Any(decision => decision.ManualAccount?.IsMainAccount == true))
            yield return AccountPermissions.UpdateMainAccount;
    }

    internal static async Task<IReadOnlyList<string>?> RequireAsync(IResourcePermissionEvaluator? evaluator, string resource,
        IEnumerable<string> operations, CancellationToken ct)
    {
        if (evaluator is null) return null;
        var keys = operations.Select(operation => ResourcePermissionCatalog.Key(resource, operation))
            .Prepend(ResourcePermissionCatalog.Key(resource, "Read")).Distinct(StringComparer.Ordinal).ToArray();
        await evaluator.RequireAsync(keys, ct);
        return keys;
    }
}

internal sealed class ResourcePermissionEvaluator(SataxisDbContext db, ICurrentSysUserService current) : IResourcePermissionEvaluator
{
    private Task<IReadOnlyList<string>>? _currentPermissions;

    public Task<IReadOnlyList<string>> ReadCurrentAsync(CancellationToken cancellationToken) =>
        _currentPermissions ??= ReadForSessionAsync(current, cancellationToken);

    public async Task RequireAsync(IEnumerable<string> keys, CancellationToken cancellationToken)
    {
        var granted = await ReadForSessionAsync(current, cancellationToken);
        if (keys.Any(key => !granted.Contains(key, StringComparer.Ordinal)))
            throw new UnauthorizedAccessException("No tenés permiso para realizar todos los cambios solicitados.");
    }

    public async Task<IReadOnlyList<string>> ReadForSessionAsync(ICurrentSysUserService actor, CancellationToken cancellationToken)
    {
        if (actor.SysUserPublicId is not { } userPublicId) return [];
        var user = await db.SysUsers.AsNoTracking()
            .Where(user => user.IsActive && user.PublicId == userPublicId)
            .Select(user => new { user.Id, user.ExternalObjectId, user.ExternalSecurityIdentifier })
            .SingleOrDefaultAsync(cancellationToken);
        if (user is null) return [];

        var identity = actor.DirectoryAuthorizationSessionId.HasValue
            ? DirectoryAuthorizationSessions.Identity(user.ExternalObjectId, user.ExternalSecurityIdentifier)
            : string.Empty;
        var groups = await DirectoryAuthorizationSessions.ForSessionAsync(db, user.Id, identity, actor, cancellationToken);
        return await ReadForActorAsync(db, user.Id, groups, cancellationToken);
    }

    internal static async Task<IReadOnlyList<string>> ReadForRequesterAsync(SataxisDbContext db, long userId, CancellationToken ct)
    {
        var actor = await db.SysUsers.AsNoTracking().Where(user => user.Id == userId && user.IsActive)
            .Select(user => new { user.AuthenticationSource, user.UserType }).SingleOrDefaultAsync(ct);
        if (actor is null) return [];
        var groups = actor.AuthenticationSource == SysAuthenticationSources.ActiveDirectory || actor.UserType == SysUserTypes.ExternalAd
            ? await DirectoryAuthorizationSessions.ForLatestSignInAsync(db, userId, ct)
            : [];
        return await ReadForActorAsync(db, userId, groups, ct);
    }

    private static async Task<IReadOnlyList<string>> ReadForActorAsync(SataxisDbContext db, long userId,
        IReadOnlyCollection<string> groups, CancellationToken cancellationToken)
    {
        var roles = await new NotificationAccessPolicy(db).RolesAsync(userId, cancellationToken, requireExternalRoleClaim: false,
            verifiedExternalGroups: groups, loadTaskPermissions: false);
        var roleIds = roles.Select(role => role.Id).ToArray();
        if (roleIds.Length == 0) return [];

        var keys = await db.SysRoleResourcePermissions.AsNoTracking()
            .Where(grant => roleIds.Contains(grant.SysRoleId))
            .Select(grant => grant.PermissionKey).Distinct().ToArrayAsync(cancellationToken);
        return keys.Where(ResourcePermissionCatalog.IsAssignable).Order(StringComparer.Ordinal).ToArray();
    }
}
