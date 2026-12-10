using SATAxis.Application.Persistence;
using SATAxis.Domain.Common;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Querying;

namespace SATAxis.Infrastructure.Operations;

internal static class SysRoleAssignmentSynchronizer
{
    public static async Task<(
        IReadOnlySet<long> SelectedRoleIds,
        string? ValidationError
    )> ResolveSelectedRoleIdsAsync(
        IApplicationDataSession data,
        IReadOnlyCollection<Guid> requestedRolePublicIds,
        CancellationToken cancellationToken
    )
    {
        var distinctRolePublicIds = requestedRolePublicIds
            .Distinct()
            .ToHashSet();
        if (distinctRolePublicIds.Contains(Guid.Empty))
        {
            return (
                new HashSet<long>(),
                "Los Roles de acceso del Sistema deben identificarse mediante PublicId válido."
            );
        }

        var selectedRoleIds = await data.Query<SysRole>()
            .Where(role => distinctRolePublicIds.Contains(role.PublicId))
            .Select(role => role.Id)
            .ToListAsync(cancellationToken);
        if (selectedRoleIds.Count != distinctRolePublicIds.Count)
        {
            return (
                new HashSet<long>(),
                "Uno o más Roles de acceso del Sistema no existen o ya no están disponibles."
            );
        }

        return (
            selectedRoleIds.ToHashSet(),
            null
        );
    }

    public static (
        List<TAssignment> AssignmentsToRemove,
        List<TAssignment> AssignmentsToAdd,
        long[] ChangedRoleIds,
        bool RemovesSystemAssignment
    ) CreatePlan<TAssignment>(
        IReadOnlyCollection<TAssignment> existingAssignments,
        IReadOnlySet<long> selectedRoleIds,
        Func<TAssignment, long> getRoleId,
        Func<TAssignment, bool> isSystemAssignment,
        Func<long, TAssignment> createAssignment
    )
    {
        var removesSystemAssignment = existingAssignments.Any(assignment =>
            isSystemAssignment(assignment) &&
            !selectedRoleIds.Contains(getRoleId(assignment))
        );
        var assignmentsToRemove = existingAssignments
            .Where(assignment =>
                !isSystemAssignment(assignment) &&
                !selectedRoleIds.Contains(getRoleId(assignment)))
            .ToList();
        var existingRoleIds = existingAssignments
            .Select(getRoleId)
            .ToHashSet();
        var assignmentsToAdd = selectedRoleIds
            .Where(roleId => !existingRoleIds.Contains(roleId))
            .Select(createAssignment)
            .ToList();
        var changedRoleIds = assignmentsToRemove
            .Select(getRoleId)
            .Concat(assignmentsToAdd.Select(getRoleId))
            .Distinct()
            .ToArray();

        return (
            assignmentsToRemove,
            assignmentsToAdd,
            changedRoleIds,
            removesSystemAssignment
        );
    }

    public static async Task ApplyAsync<TAssignment>(
        IApplicationDataSession data,
        IReadOnlyCollection<TAssignment> assignmentsToRemove,
        IReadOnlyCollection<TAssignment> assignmentsToAdd,
        CancellationToken cancellationToken
    ) where TAssignment : BaseEntity
    {
        await data.HardDeleteAsync<TAssignment>(
            assignmentsToRemove
                .Select(assignment => assignment.Id)
                .ToArray(),
            cancellationToken
        );
        data.AddRange(assignmentsToAdd);
        await data.SaveChangesAsync(cancellationToken);
    }

    public static Task<Dictionary<long, Guid>> GetRolePublicIdsAsync(
        IApplicationDataSession data,
        IReadOnlyCollection<long> roleIds,
        CancellationToken cancellationToken
    )
    {
        return data.Query<SysRole>()
            .Where(role => roleIds.Contains(role.Id))
            .ToDictionaryAsync(
                role => role.Id,
                role => role.PublicId,
                cancellationToken
            );
    }
}
