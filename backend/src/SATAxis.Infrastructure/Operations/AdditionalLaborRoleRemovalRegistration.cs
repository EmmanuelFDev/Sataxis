using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class AdditionalLaborRoleRemovalRegistration
{
    internal const string ExpirationVariant = "AdditionalLaborRoleExpiration";
    internal const string ExpirationSource = "SATAxis.FormalOrganizationExpiration";

    internal static async Task<UseCaseResponse> PrepareAsync(SataxisDbContext db,
        IAccessChangeTaskApplicationService tasks, PersonAdditionalLaborRoleAssignment assignment,
        string reason, CancellationToken ct, IReadOnlyList<AccessChangeExecutionResource>? resources = null,
        DateTimeOffset? availableAt = null)
    {
        if (!await db.Persons.AnyAsync(x => x.Id == assignment.PersonId, ct)
            || !await db.LaborRoles.AnyAsync(x => x.Id == assignment.LaborRoleId, ct))
            return UseCaseResponse.NotFound("La Identidad o el Rol Laboral no están disponibles para solicitar la baja.");
        await PersonDefinitionModelCommand.RequireNoPendingAsync(db, assignment.PersonId, ct);
        var before = JsonSerializer.Serialize(Snapshot(assignment));
        return await tasks.PrepareEntityAsync(new(nameof(PersonAdditionalLaborRoleAssignment), assignment.Id,
            ExecutionQueueTypes.FormalOrganizationLifecycle, ExecutionOperationTypes.Delete,
            "Eliminar asignación adicional de Rol Laboral", reason, before, before, [assignment.PersonId],
            Resources: resources, BaseRowVersion: Convert.ToBase64String(assignment.RowVersion), AvailableAt: availableAt), ct);
    }

    internal static object Snapshot(PersonAdditionalLaborRoleAssignment entity) => new
    {
        entity.Id, entity.PublicId, entity.PersonId, entity.LaborRoleId,
        entity.PersonOrganizationalAssignmentId, entity.ValidFrom, entity.ValidTo,
        entity.AssignmentSource, entity.SourceMatrixVersionId, entity.AssignmentReason,
        entity.Status, entity.Notes, entity.IsDeleted, entity.DeletedAt, entity.RowVersion
    };
}
