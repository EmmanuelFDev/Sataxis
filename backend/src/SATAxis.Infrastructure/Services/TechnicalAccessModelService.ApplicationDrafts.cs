using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Application.TechnicalAccess;

namespace SATAxis.Infrastructure.Services;

public sealed partial class TechnicalAccessModelService
{
    private readonly HashSet<long> _applicationDraftPermissionIds = [];
    private readonly HashSet<long> _applicationDraftRoleIds = [];
    private IReadOnlyList<Guid>? _applicationDraftDependencies;

    public async Task<IReadOnlyList<Guid>> SaveApplicationDraftsAsync(Guid applicationId,
        IReadOnlyList<ApplicationPermissionDraftChange> permissions,
        IReadOnlyList<ApplicationRoleDraftChange> roles, string reason, CancellationToken cancellationToken = default)
    {
        if (permissions.Count + roles.Count == 0) return [];
        if (_db.Database.CurrentTransaction is null)
            throw new InvalidOperationException("El borrador técnico requiere la transacción de la Aplicación.");
        var permissionMap = permissions.Where(x => x.Id.HasValue).ToDictionary(x => x.Key, x => x.Id!.Value);
        var roleMap = roles.Where(x => x.Id.HasValue).ToDictionary(x => x.Key, x => x.Id!.Value);
        var dependencyTasks = new Dictionary<Guid, Guid>();
        try
        {
            foreach (var change in permissions.Where(x => x.Operation == "Save"))
            {
                var definition = change.Definition! with { BusinessApplicationId = applicationId,
                    Reason = reason, RowVersion = change.RowVersion };
                var saved = await SaveTechnicalPermissionAsync(change.Id, definition, cancellationToken);
                permissionMap[change.Key] = saved.Id;
                if (definition.Status == "Active") _applicationDraftPermissionIds.Add(saved.InternalId);
                if (saved.ModelChangeTaskId.HasValue) dependencyTasks[change.Key] = saved.ModelChangeTaskId.Value;
            }
            var remaining = roles.Where(x => x.Operation == "Save").ToList();
            while (remaining.Count > 0)
            {
                var next = remaining.FirstOrDefault(change => (change.Definition!.RoleRelations ?? [])
                    .All(relation => !remaining.Any(other => other.Key == relation.ContributingTechnicalRoleId)));
                if (next is null) throw new InvalidOperationException("La composición del borrador contiene un ciclo entre Roles Técnicos.");
                var request = next.Definition!;
                var targets = (request.TechnicalPermissionIds ?? []).Concat((request.RoleRelations ?? [])
                    .Select(x => x.ContributingTechnicalRoleId)).ToArray();
                foreach (var target in targets)
                {
                    var permission = permissions.FirstOrDefault(x => x.Key == target);
                    var role = roles.FirstOrDefault(x => x.Key == target);
                    if (permission is { Operation: "Delete" } || role is { Operation: "Delete" }
                        || (permission?.Definition is { Status: not "Active" })
                        || (role?.Definition is { Status: not "Active" }))
                        throw new InvalidOperationException("Un Rol no puede incluir accesos eliminados o inactivos del borrador.");
                }
                _applicationDraftDependencies = targets.Where(dependencyTasks.ContainsKey)
                    .Select(key => dependencyTasks[key]).Distinct().ToArray();
                var definition = request with { BusinessApplicationId = applicationId, Reason = reason,
                    RowVersion = next.RowVersion,
                    Operations = request.Operations ?? [],
                    TechnicalPermissionIds = (request.TechnicalPermissionIds ?? []).Select(id => permissionMap.GetValueOrDefault(id, id)).ToArray(),
                    RoleRelations = (request.RoleRelations ?? []).Select(relation => relation with {
                        ContributingTechnicalRoleId = roleMap.GetValueOrDefault(relation.ContributingTechnicalRoleId, relation.ContributingTechnicalRoleId)
                    }).ToArray() };
                var saved = await SaveTechnicalRoleAsync(next.Id, definition, cancellationToken);
                roleMap[next.Key] = saved.Id;
                if (definition.Status == "Active") _applicationDraftRoleIds.Add(saved.InternalId);
                if (saved.ModelChangeTaskId.HasValue) dependencyTasks[next.Key] = saved.ModelChangeTaskId.Value;
                remaining.Remove(next);
            }
            return dependencyTasks.Values.Distinct().ToArray();
        }
        finally
        {
            _applicationDraftDependencies = null;
            _applicationDraftPermissionIds.Clear();
            _applicationDraftRoleIds.Clear();
        }
    }
}
