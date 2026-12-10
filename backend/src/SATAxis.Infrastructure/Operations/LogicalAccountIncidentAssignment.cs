using SATAxis.Infrastructure.Services;
using SATAxis.Application.Auth;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal sealed class LogicalAccountIncidentAssignment(SataxisDbContext db)
{
    internal async Task<IQueryable<SysUser>> EligibleUsersAsync(CancellationToken ct)
    {
        var roleGrants = db.SysRoleResourcePermissions.AsNoTracking()
            .Where(grant => grant.PermissionKey == AccessDeviationPermissions.Read
                || grant.PermissionKey == AccessDeviationPermissions.ResolveRecipient)
            .Where(grant => db.SysRoles.Any(role => role.Id == grant.SysRoleId && role.IsActive));
        var direct = from link in db.SysUserRoles.AsNoTracking()
                     join grant in roleGrants on link.SysRoleId equals grant.SysRoleId
                     select new { UserId = link.SysUserId, grant.PermissionKey };
        var local = from member in db.SysUserGroups.AsNoTracking()
                    join accessGroup in db.SysGroups.AsNoTracking() on member.SysGroupId equals accessGroup.Id
                    join link in db.SysGroupRoles.AsNoTracking() on accessGroup.Id equals link.SysGroupId
                    join grant in roleGrants on link.SysRoleId equals grant.SysRoleId
                    where member.Source == SysGroupSources.Internal && accessGroup.IsActive
                        && accessGroup.GroupSource == SysGroupSources.Internal
                    select new { UserId = member.SysUserId, grant.PermissionKey };
        var localGrants = await direct.Union(local).ToArrayAsync(ct);
        var permissions = localGrants.ToLookup(grant => grant.UserId, grant => grant.PermissionKey)
            .ToDictionary(group => group.Key, group => group.ToHashSet(StringComparer.Ordinal));

        var external = await (from directoryGroup in db.SysGroups.AsNoTracking()
                              where directoryGroup.IsActive && directoryGroup.GroupSource == SysGroupSources.ActiveDirectory
                              join link in db.SysGroupRoles.AsNoTracking() on directoryGroup.Id equals link.SysGroupId
                              join grant in roleGrants on link.SysRoleId equals grant.SysRoleId
                              select new { Group = directoryGroup, grant.PermissionKey }).ToArrayAsync(ct);
        if (external.Length > 0)
        {
            foreach (var (userId, accounts) in await DirectoryAuthorizationSessions.LatestVerifiedGroupsAsync(db, ct))
            {
                if (accounts.Count == 0) continue;
                var verified = accounts.ToHashSet(StringComparer.OrdinalIgnoreCase);
                var grants = external.Where(link => AuthService.MatchesExternalGroup(link.Group, verified))
                    .Select(link => link.PermissionKey);
                if (!permissions.TryGetValue(userId, out var keys)) permissions[userId] = keys = new(StringComparer.Ordinal);
                keys.UnionWith(grants);
            }
        }

        var ids = permissions.Where(entry => entry.Value.Contains(AccessDeviationPermissions.Read)
                && entry.Value.Contains(AccessDeviationPermissions.ResolveRecipient))
            .Select(entry => entry.Key).ToArray();
        return db.SysUsers.AsNoTracking().Where(user => user.IsActive && ids.Contains(user.Id));
    }

    internal async Task<LogicalAccountRequirementUserDto?> ReadApplicationTechnicalOwnerAsync(BusinessApplication application, CancellationToken ct)
    {
        if (application.TechnicalOwnerPersonId is not long owner) return null;
        var user = await db.SysUsers.AsNoTracking().Where(user => user.IsActive && user.PersonId == owner)
            .Select(user => new { user.Id, user.PublicId, user.Username }).FirstOrDefaultAsync(ct);
        return user is not null && await CanResolveAsync(user.Id, ct) ? new(user.PublicId, user.Username) : null;
    }

    internal async Task<long?> FindEligibleAsync(Guid publicId, CancellationToken ct)
    {
        var id = await db.SysUsers.AsNoTracking().Where(user => user.IsActive && user.PublicId == publicId)
            .Select(user => (long?)user.Id).SingleOrDefaultAsync(ct);
        return id.HasValue && await CanResolveAsync(id.Value, ct) ? id : null;
    }

    internal async Task<bool> CanResolveAsync(long userId, CancellationToken ct)
    {
        var grants = await ResourcePermissionEvaluator.ReadForRequesterAsync(db, userId, ct);
        return grants.Contains(AccessDeviationPermissions.Read, StringComparer.Ordinal)
            && grants.Contains(AccessDeviationPermissions.ResolveRecipient, StringComparer.Ordinal);
    }

    internal async Task<LogicalAccountIncidentAssignmentEvidence> AssignAsync(
        AccessDeviation incident, BusinessApplication application, Connector connector, CancellationToken ct,
        AcceptedLogicalAccountDecision? decision = null)
    {
        var deferred = decision?.Mode == LogicalAccountDecisionMode.Deferred;
        if ((!deferred || incident.Status == AccessDeviationStatuses.InReview)
            && incident.AssignedSysUserId is long existingId && await CanResolveAsync(existingId, ct))
            return new(existingId);
        if (incident.AssignedSysUserId is null && incident.Status == AccessDeviationStatuses.InReview)
            return new(null);

        var policy = await db.SystemParameters.AsNoTracking()
            .Where(parameter => parameter.Key == LogicalAccountRecipientPolicy.PrimaryKey || parameter.Key == LogicalAccountRecipientPolicy.FallbackKey)
            .ToDictionaryAsync(parameter => parameter.Key, parameter => parameter.Value, StringComparer.OrdinalIgnoreCase, ct);
        var primary = deferred
            ? (Source: decision!.AssignedUserId.HasValue ? LogicalAccountRecipientSource.ExplicitUser : LogicalAccountRecipientSource.ApplicationTechnicalOwner,
                UserId: decision.AssignedUserId)
            : ReadSource(LogicalAccountRecipientPolicy.PrimaryKey, LogicalAccountRecipientPolicy.DefaultPrimary);
        var fallback = ReadSource(LogicalAccountRecipientPolicy.FallbackKey, LogicalAccountRecipientPolicy.DefaultFallback);
        var platformId = connector.TechnicalConnection.TechnicalPlatformId;
        var platform = await db.TechnicalPlatforms.AsNoTracking().SingleOrDefaultAsync(platform => platform.Id == platformId, ct);
        var selected = await ResolveAsync(primary, ct);
        if (selected is null && primary != fallback)
            selected = await ResolveAsync(fallback, ct);
        incident.AssignedSysUserId = selected?.UserId;
        return selected ?? new(null, PrimaryUnavailable: primary.Source);

        (LogicalAccountRecipientSource Source, Guid? UserId) ReadSource(string key, LogicalAccountRecipientSource defaultSource)
            => LogicalAccountRecipientPolicy.ReadRecipient(policy.GetValueOrDefault(key)) ?? (defaultSource, null);

        async Task<LogicalAccountIncidentAssignmentEvidence?> ResolveAsync(
            (LogicalAccountRecipientSource Source, Guid? UserId) recipient, CancellationToken ct)
        {
            var (source, explicitUserId) = recipient;
            var unavailable = recipient == primary ? (LogicalAccountRecipientSource?)null : primary.Source;
            if (explicitUserId.HasValue)
            {
                var id = await FindEligibleAsync(explicitUserId.Value, ct);
                return id.HasValue ? new(id, source, id, unavailable) : null;
            }
            var (personId, entityId) = source switch
            {
                LogicalAccountRecipientSource.ApplicationTechnicalOwner => (application.TechnicalOwnerPersonId, application.Id),
                LogicalAccountRecipientSource.ApplicationFunctionalOwner => (application.FunctionalOwnerPersonId, application.Id),
                LogicalAccountRecipientSource.PlatformTechnicalOwner => (platform?.TechnicalOwnerPersonId, platformId),
                LogicalAccountRecipientSource.PlatformFunctionalOwner => (platform?.FunctionalOwnerPersonId, platformId),
                LogicalAccountRecipientSource.PlatformSecurityOwner => (platform?.SecurityOwnerPersonId, platformId),
                LogicalAccountRecipientSource.ConnectorTechnicalOwner => (connector.TechnicalOwnerPersonId, connector.Id),
                _ => (null, 0L)
            };
            if (!personId.HasValue) return null;
            var userId = await db.SysUsers.AsNoTracking().Where(user => user.IsActive && user.PersonId == personId)
                .Select(user => (long?)user.Id).SingleOrDefaultAsync(ct);
            return userId.HasValue && await CanResolveAsync(userId.Value, ct)
                ? new(userId, source, entityId, unavailable) : null;
        }
    }
}

internal sealed record LogicalAccountIncidentAssignmentEvidence(
    long? UserId, LogicalAccountRecipientSource? Source = null, long? EntityId = null,
    LogicalAccountRecipientSource? PrimaryUnavailable = null);
