using SATAxis.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Comprueba que cada nivel pueda recibir una decisión de una persona distinta dentro del mismo flujo.</summary>
internal static class ApprovalWorkflowCapacity
{
    internal static async Task RequireCompletableAsync(SataxisDbContext db, string sourceType,
        IReadOnlyList<ApprovalLevelDefinition> levels, long? requesterId, bool allowSelfApproval,
        IReadOnlySet<long> usedUserIds, CancellationToken ct)
    {
        if (levels.Count == 0) return;
        var candidates = await ReadEligibleAsync(db, sourceType, levels, requesterId, allowSelfApproval, usedUserIds, ct);
        if (!CanAssignDistinct(candidates)) throw InsufficientApprovers();
    }

    internal static async Task<long[][]> ReadEligibleAsync(SataxisDbContext db, string sourceType,
        IReadOnlyList<ApprovalAssigneeDefinition> approvers, long? requesterId, bool allowSelfApproval,
        IReadOnlySet<long> usedUserIds, CancellationToken ct)
    {
        if (approvers.Count == 0) return [];
        var groupPublicIds = approvers.Select(x => x.GroupId).OfType<Guid>().Distinct().ToArray();
        var groups = await db.SysGroups.AsNoTracking().Where(x => groupPublicIds.Contains(x.PublicId)).ToListAsync(ct);
        foreach (var entry in db.ChangeTracker.Entries<SysGroup>().Where(x => groupPublicIds.Contains(x.Entity.PublicId)
                     && x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            groups.RemoveAll(x => x.PublicId == entry.Entity.PublicId);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted) groups.Add(entry.Entity);
        }
        var groupIds = groups.Where(x => x.IsActive && x.GroupSource == SysGroupSources.Internal).Select(x => x.Id).ToArray();
        var memberships = await db.SysUserGroups.AsNoTracking().Where(x => groupIds.Contains(x.SysGroupId) && x.Source == SysGroupSources.Internal).ToListAsync(ct);
        foreach (var entry in db.ChangeTracker.Entries<SysUserGroup>().Where(x =>
                     x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            memberships.RemoveAll(x => x.Id > 0 && x.Id == entry.Entity.Id);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted && entry.Entity.Source == SysGroupSources.Internal
                && groupIds.Contains(entry.Entity.SysGroupId))
                memberships.Add(entry.Entity);
        }
        var externalGroups = groups.Where(group => group.IsActive && group.GroupSource == SysGroupSources.ActiveDirectory).ToArray();
        if (externalGroups.Length > 0)
        {
            foreach (var (userId, accounts) in await DirectoryAuthorizationSessions.LatestVerifiedGroupsAsync(db, ct))
            {
                if (accounts.Count == 0) continue;
                var verified = accounts.ToHashSet(StringComparer.OrdinalIgnoreCase);
                foreach (var group in externalGroups.Where(group => AuthService.MatchesExternalGroup(group, verified)))
                    memberships.Add(new SysUserGroup { SysUserId = userId, SysGroupId = group.Id, Source = SysGroupSources.ActiveDirectory });
            }
        }

        var memberIds = memberships.Select(x => x.SysUserId).Distinct().ToArray();
        var userPublicIds = approvers.Select(x => x.UserId).OfType<Guid>().Distinct().ToArray();
        var users = await db.SysUsers.AsNoTracking()
            .Where(x => memberIds.Contains(x.Id) || userPublicIds.Contains(x.PublicId)).ToListAsync(ct);
        foreach (var entry in db.ChangeTracker.Entries<SysUser>().Where(x =>
                     (memberIds.Contains(x.Entity.Id) || userPublicIds.Contains(x.Entity.PublicId))
                     && x.State is EntityState.Added or EntityState.Modified or EntityState.Deleted))
        {
            users.RemoveAll(x => x.PublicId == entry.Entity.PublicId);
            if (entry.State != EntityState.Deleted && !entry.Entity.IsDeleted) users.Add(entry.Entity);
        }
        var eligible = new HashSet<long>();
        foreach (var user in users.Where(x => x.IsActive && !usedUserIds.Contains(x.Id)
                     && (allowSelfApproval || requesterId != x.Id)))
            if (await HasActiveIdentityAsync(db, user.PersonId, ct))
                eligible.Add(user.Id);

        return approvers.Select(level => level.UserId.HasValue
            ? users.Where(x => x.PublicId == level.UserId && eligible.Contains(x.Id)).Select(x => x.Id).ToArray()
            : memberships.Where(x => eligible.Contains(x.SysUserId)
                    && groups.Any(group => group.Id == x.SysGroupId && group.PublicId == level.GroupId && group.IsActive))
                .Select(x => x.SysUserId).Distinct().ToArray()).ToArray();
    }

    internal static async Task<bool> HasActiveIdentityAsync(SataxisDbContext db, long? personId, CancellationToken ct)
    {
        if (personId is not long id) return true;
        var tracked = db.ChangeTracker.Entries<Person>().FirstOrDefault(entry => entry.Entity.Id == id
            && entry.State is EntityState.Added or EntityState.Modified or EntityState.Deleted);
        if (tracked is not null)
            return tracked.State != EntityState.Deleted && !tracked.Entity.IsDeleted && !tracked.Entity.CreationPending
                && PersonEmploymentStatuses.IsActive(tracked.Entity.EmploymentStatus);

        var person = await db.Persons.AsNoTracking().Where(person => person.Id == id)
            .Select(person => new { person.EmploymentStatus }).SingleOrDefaultAsync(ct);
        return person is not null && PersonEmploymentStatuses.IsActive(person.EmploymentStatus);
    }

    internal static InvalidOperationException InsufficientApprovers() =>
        new("No hay aprobadores elegibles distintos suficientes para completar los niveles de esta política. Revise usuarios, grupos y autoaprobación.");

    internal static bool CanAssignDistinct(IReadOnlyList<long[]> candidates)
    {
        var assigned = new Dictionary<long, int>();
        for (var level = 0; level < candidates.Count; level++)
            if (!TryAssign(level, new HashSet<long>()))
                return false;
        return true;

        // Reasigna un candidato anterior cuando otro nivel sólo puede ser aprobado por esa persona.
        // Contar la unión de usuarios o elegir siempre el primero deja pasar flujos imposibles.
        bool TryAssign(int level, HashSet<long> visited)
        {
            foreach (var userId in candidates[level])
            {
                if (!visited.Add(userId)) continue;
                if (assigned.TryGetValue(userId, out var previous) && !TryAssign(previous, visited)) continue;
                assigned[userId] = level;
                return true;
            }
            return false;
        }
    }
}
