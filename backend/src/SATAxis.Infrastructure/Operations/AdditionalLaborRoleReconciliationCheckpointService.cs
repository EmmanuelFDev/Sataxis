using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Conserva los derivados del adicional antes de esperar su aplicación o retiro.</summary>
internal sealed class AdditionalLaborRoleReconciliationCheckpointService(SataxisDbContext db)
{
    public async Task CaptureAsync(ExecutionQueueItem queue, CancellationToken cancellationToken)
    {
        if (PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson) is not null) return;
        if (queue.EntityId is not > 0 || string.IsNullOrWhiteSpace(queue.EntityType))
            throw new InvalidOperationException("La solicitud adicional debe identificar la entidad de su cambio.");
        using var payload = JsonDocument.Parse(queue.PayloadJson);
        long Id(string name)
        {
            foreach (var property in payload.RootElement.EnumerateObject())
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt64(out var id))
                    return id;
            return 0;
        }
        var personId = Id("personId");
        if (personId <= 0 || !await db.Persons.IgnoreQueryFilters().AnyAsync(x => x.Id == personId && !x.IsDeleted, cancellationToken))
            throw new InvalidOperationException("La solicitud adicional no identifica una Identidad disponible.");
        var removal = queue.JobType == ExecutionQueueTypes.LaborRoleRemoval;
        var assignmentId = Id("assignmentId");
        var laborRoleId = Id("laborRoleId");
        if (removal)
        {
            laborRoleId = await db.PersonAdditionalLaborRoleAssignments.IgnoreQueryFilters()
                .Where(x => x.Id == assignmentId && x.PersonId == personId && !x.IsDeleted)
                .Select(x => x.LaborRoleId).SingleOrDefaultAsync(cancellationToken);
        }
        var role = await db.LaborRoles.IgnoreQueryFilters().AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == laborRoleId && !x.IsDeleted, cancellationToken)
            ?? throw new InvalidOperationException("La solicitud adicional no identifica un Rol Laboral disponible de esa asignación.");
        if ((queue.EntityType == nameof(Person) && queue.EntityId != personId)
            || (queue.EntityType == nameof(LaborRole) && queue.EntityId != laborRoleId)
            || (queue.EntityType == nameof(PersonAdditionalLaborRoleAssignment) && queue.EntityId != assignmentId))
            throw new InvalidOperationException("La entidad de la solicitud adicional no coincide con la Identidad, el Rol o la asignación del cambio.");
        var source = new PolicyAccessReconciliationScopeService(db);
        var scope = removal ? await source.ForAdditionalLaborRoleAsync(personId, assignmentId, laborRoleId, cancellationToken)
            : EffectiveAccessCalculationService.IsActive(role.Status)
                ? await source.ForLaborRoleModelAsync(laborRoleId, cancellationToken) : PolicyAccessReconciliationScope.Empty;
        if (!removal) scope = scope with { ReconcileRemovedTargets = false };
        scope = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(scope, cancellationToken);
        scope = scope with
        {
            ReconcileRemovedTargets = removal, RemovedRequestedTechnicalRoleIds = [],
            RemovedTechnicalRoleIds = removal ? scope.TechnicalRoleIds : [],
            RemovedTechnicalPermissionIds = removal ? scope.TechnicalPermissionIds : [],
            GrantTechnicalRoleIds = removal ? [] : scope.TechnicalRoleIds,
            GrantTechnicalPermissionIds = removal ? [] : scope.TechnicalPermissionIds
        };
        queue.ResultJson = new PolicyAccessReconciliationCheckpoint(queue.EntityType, queue.EntityId.Value,
            new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = scope }).Write(queue.ResultJson);
        await db.SaveChangesAsync(cancellationToken);
    }
}
