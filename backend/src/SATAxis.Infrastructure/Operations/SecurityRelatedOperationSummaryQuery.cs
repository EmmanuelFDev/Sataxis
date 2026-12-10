using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Cambios explícitos de membresía; no propaga permisos heredados ni bajas que conservan vínculos.</summary>
internal static class SecurityRelatedOperationSummaryQuery
{
    internal static bool Supports(string type) => type is nameof(SysUser) or nameof(SysGroup) or nameof(SysRole);
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed record Assignments(Guid[]? SysUserIds, Guid[]? SysGroupIds, Guid[]? SysRoleIds);
    private sealed record Proposal(long Id, string EntityType, long EntityId, string Before, string After);

    internal static async Task<IReadOnlyDictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>> LoadAsync(
        SataxisDbContext db, string type, IReadOnlyDictionary<long, Guid> owners, CancellationToken ct)
    {
        if (owners.Count == 0) return new Dictionary<long, IReadOnlyList<GovernedOperationSummaryDto>>();
        var manualMembershipOwners = type == nameof(SysGroup)
            ? await db.SysGroups.IgnoreQueryFilters().AsNoTracking()
                .Where(group => owners.Keys.Contains(group.Id) && group.GroupSource == SysGroupSources.Internal)
                .Select(group => group.Id).ToArrayAsync(ct)
            : [];
        var byPublicId = owners.ToDictionary(owner => owner.Value, owner => owner.Key);
        var families = type switch
        {
            nameof(SysUser) => new[] { nameof(SysGroup), nameof(SysRole) },
            nameof(SysGroup) => new[] { nameof(SysUser), nameof(SysRole) },
            _ => new[] { nameof(SysUser), nameof(SysGroup) }
        };
        var property = type switch
        {
            nameof(SysUser) => nameof(Assignments.SysUserIds),
            nameof(SysGroup) => nameof(Assignments.SysGroupIds),
            _ => nameof(Assignments.SysRoleIds)
        };
        var publicIds = byPublicId.Keys.Select(id => id.ToString("D")).ToArray();
        var query = Scope(db, families, property, publicIds);
        var jobs = GovernedExecutionQueueJobTypes.All.ToArray();
        var proposals = await (from task in query.IgnoreQueryFilters().AsNoTracking()
            join snapshot in db.AccessChangeEntitySnapshots.IgnoreQueryFilters().AsNoTracking() on task.Id equals snapshot.ExecutionQueueItemId
            where !task.IsDeleted && !snapshot.IsDeleted && EF.Constant(jobs).Contains(task.JobType)
                && task.EntityId == snapshot.EntityId && task.EntityType == snapshot.EntityType
                && EF.Constant(families).Contains(snapshot.EntityType)
            select new Proposal(task.Id, task.EntityType, snapshot.EntityId, snapshot.BeforeJson, snapshot.AfterJson)).ToArrayAsync(ct);
        var links = new List<(long OwnerId, Proposal Task)>();
        foreach (var task in proposals)
        {
            if (type is nameof(SysUser) or nameof(SysGroup)
                && !RelatedProposalVisibility.OnlyProperties(task.Before, task.After,
                    nameof(Assignments.SysUserIds), nameof(Assignments.SysGroupIds), nameof(Assignments.SysRoleIds))) continue;
            Assignments? before, after;
            try { before = JsonSerializer.Deserialize<Assignments>(task.Before, Json); after = JsonSerializer.Deserialize<Assignments>(task.After, Json); }
            catch (JsonException) { continue; }
            if (before is null || after is null) continue;
            var oldIds = AssignmentIds(before, type);
            var newIds = AssignmentIds(after, type);
            foreach (var id in oldIds.Except(newIds).Concat(newIds.Except(oldIds)).Distinct())
            {
                if (!byPublicId.TryGetValue(id, out var owner)) continue;
                // La membresía AD no se administra desde Usuario. Sus Roles sí admiten asignación explícita.
                if (type == nameof(SysGroup) && task.EntityType == nameof(SysUser) && !manualMembershipOwners.Contains(owner)) continue;
                links.Add((owner, task));
            }
        }
        var subjects = new List<RelatedOperationSubject>();
        var userIds = links.Where(link => link.Task.EntityType == nameof(SysUser)).Select(link => link.Task.EntityId).Distinct().ToArray();
        var users = await db.SysUsers.IgnoreQueryFilters().AsNoTracking().Where(user => userIds.Contains(user.Id))
            .Select(user => new { user.Id, user.PublicId, user.Username }).ToDictionaryAsync(user => user.Id, ct);
        var groupIds = links.Where(link => link.Task.EntityType == nameof(SysGroup)).Select(link => link.Task.EntityId).Distinct().ToArray();
        var groups = await db.SysGroups.IgnoreQueryFilters().AsNoTracking().Where(group => groupIds.Contains(group.Id))
            .Select(group => new { group.Id, group.PublicId, group.Name }).ToDictionaryAsync(group => group.Id, ct);
        var roleIds = links.Where(link => link.Task.EntityType == nameof(SysRole)).Select(link => link.Task.EntityId).Distinct().ToArray();
        var roles = await db.SysRoles.IgnoreQueryFilters().AsNoTracking().Where(role => roleIds.Contains(role.Id))
            .Select(role => new { role.Id, role.PublicId, role.Name }).ToDictionaryAsync(role => role.Id, ct);
        foreach (var link in links)
        {
            var task = link.Task;
            if (task.EntityType == nameof(SysUser) && users.TryGetValue(task.EntityId, out var user))
                subjects.Add(new(link.OwnerId, nameof(SysUser), user.Id, user.PublicId, "Usuario del Sistema", "Usuario " + user.Username) { OnlyTaskId = task.Id });
            if (task.EntityType == nameof(SysGroup) && groups.TryGetValue(task.EntityId, out var group))
                subjects.Add(new(link.OwnerId, nameof(SysGroup), group.Id, group.PublicId, "Grupo del Sistema", "Grupo " + group.Name) { OnlyTaskId = task.Id });
            if (task.EntityType == nameof(SysRole) && roles.TryGetValue(task.EntityId, out var role))
                subjects.Add(new(link.OwnerId, nameof(SysRole), role.Id, role.PublicId, "Rol del Sistema", "Rol " + role.Name) { OnlyTaskId = task.Id });
        }
        return await RelatedOperationSummaryQuery.LoadAsync(db, type, subjects, ct);
    }

    private static Guid[] AssignmentIds(Assignments value, string type) => type switch
    {
        nameof(SysUser) => value.SysUserIds ?? [],
        nameof(SysGroup) => value.SysGroupIds ?? [],
        _ => value.SysRoleIds ?? []
    };

    private static IQueryable<ExecutionQueueItem> Scope(SataxisDbContext db, string[] families, string property, string[] publicIds)
    {
        if (!db.Database.IsSqlServer()) return ExecutionQueueDependencyQuery.ReadCommitted(db).Where(task => families.Contains(task.EntityType));
        var typesJson = JsonSerializer.Serialize(families);
        var idsJson = JsonSerializer.Serialize(publicIds);
        var pathsJson = JsonSerializer.Serialize(new[] { "$[0]." + property, "$[0]." + JsonNamingPolicy.CamelCase.ConvertName(property) });
        var empty = "{}";
        return ExecutionQueueDependencyQuery.ReadCommittedProposalReferences(db, $"""
            SELECT q.* FROM [sataxis].[ExecutionQueueItem] q WITH (READCOMMITTED, FORCESEEK, INDEX(IX_ExecutionQueueItem_EntityIdentity))
            WHERE q.EntityType IN (SELECT value FROM OPENJSON({typesJson}) WITH (value nvarchar(200) '$'))
              AND EXISTS (
                SELECT 1 FROM [sataxis].[AccessChangeEntitySnapshot] s
                CROSS APPLY (VALUES (s.BeforeJson),(s.AfterJson)) document(Json)
                CROSS APPLY OPENJSON({pathsJson}) path
                CROSS APPLY OPENJSON('[' + CASE WHEN ISJSON(document.Json)=1 THEN document.Json ELSE {empty} END + ']',path.value) reference
                CROSS APPLY OPENJSON({idsJson}) requested
                WHERE s.ExecutionQueueItemId=q.Id AND s.EntityId=q.EntityId AND s.EntityType=q.EntityType AND s.IsDeleted=0
                  AND reference.value COLLATE Latin1_General_100_CI_AS=requested.value COLLATE Latin1_General_100_CI_AS
              )
            """);
    }
}
