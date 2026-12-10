using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

internal static class AdditionalLaborRoleModelRegistration
{
    internal static async Task<AccessChangeTaskDto> PrepareAsync(SataxisDbContext db, IAccessChangeTaskApplicationService tasks,
        IAuditWriter audit, Person person, LaborRole role, DateTimeOffset from, string reason, CancellationToken ct,
        IReadOnlyList<AccessChangeExecutionResource>? resources = null,
        IReadOnlyList<AcceptedLogicalAccountDecision>? accountDecisions = null)
    {
        await RequireAvailablePeriodAsync(db, person.Id, role.Id, from, ct);
        var requirements = await OperationReasonPolicyResolver.ResolveAsync(db,
            [new(nameof(PersonAdditionalLaborRoleAssignment), ExecutionOperationTypes.AssignRelation)], false, ct);
        reason = OperationReasonRules.NormalizeAndValidate(reason, requirements.EffectiveMode) ?? string.Empty;
        var scope = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(
            await new PolicyAccessReconciliationScopeService(db).ForAdditionalLaborRoleAsync(person.Id, 0, role.Id, ct), ct);
        scope = scope with { ReconcileRemovedTargets = false, RemovedRequestedTechnicalRoleIds = [],
            RemovedTechnicalRoleIds = [], RemovedTechnicalPermissionIds = [], GrantTechnicalRoleIds = scope.TechnicalRoleIds,
            GrantTechnicalPermissionIds = scope.TechnicalPermissionIds };
        var definition = new AdditionalLaborRoleCreationDefinition(person.PublicId, role.PublicId, from, reason, accountDecisions);
        var task = await PersonDefinitionModelCommand.PrepareAsync(db, tasks, person, person.Id,
            PersonDefinitionModelCommand.AdditionalRole, definition, "{}",
            JsonSerializer.Serialize(new PersonAssignmentDefinitionEvidence(
                await PersonDefinitionDependencies.AssignmentAsync(db, person.Id, null, role.PublicId, ct), scope), PersonDefinitionModelCommand.Json),
            [new(nameof(PersonAdditionalLaborRoleAssignment), ExecutionOperationTypes.AssignRelation)], "Asignar Rol Laboral adicional", ct, resources, reason);
        var root = db.ExecutionQueueItems.Local.Single(x => x.PublicId == task.Id);
        root.ResultJson = new PolicyAccessReconciliationCheckpoint(nameof(Person), person.Id,
            new Dictionary<long, PolicyAccessReconciliationScope> { [person.Id] = scope }).Write(root.ResultJson);
        await db.SaveChangesAsync(ct);
        await audit.WriteCapturedOperationReasonAsync("RequestAdditionalLaborRole", nameof(Person), person.PublicId,
            newValues: new { definition, TaskId = task.Id }, justification: reason,
            required: requirements.EffectiveMode == OperationReasonMode.Required,
            cancellationToken: ct, message: "Se solicitó el Rol Laboral adicional; no se aplicará antes de completar sus aprobaciones.");
        return task;
    }
    internal static async Task RequireAvailablePeriodAsync(SataxisDbContext db, long personId, long roleId, DateTimeOffset from, CancellationToken ct)
    {
        await PersonEmploymentTermination.RequireCanAssignAsync(db, personId, ct);
        if (await db.PersonAdditionalLaborRoleAssignments.AnyAsync(x => x.PersonId == personId && x.LaborRoleId == roleId
            && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
            && (!x.ValidTo.HasValue || x.ValidTo > from), ct))
            throw new ResourceVersionConflictException("El Rol Laboral ya tiene una asignación vigente o futura que se superpone; revise sus vigencias antes de asignarlo otra vez.");
    }

}
