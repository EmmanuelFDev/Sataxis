using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Services;

namespace SATAxis.Infrastructure.Operations;

/// <summary>El estado de Persona afecta sus fuentes vigentes, nunca el inventario observado ajeno.</summary>
internal sealed class PersonStateReconciliationCheckpointService(SataxisDbContext db)
{
    public async Task<PolicyAccessReconciliationScope> BuildAsync(long personId, bool activate,
        CancellationToken cancellationToken)
    {
        var calculator = new EffectiveAccessCalculationService(db);
        var calculation = await calculator.CalculateForPersonStateAsync(
                personId,
                DateTimeOffset.UtcNow,
                personIsActive: true,
                cancellationToken)
            ?? throw new InvalidOperationException("No se pudo obtener el acceso de la Identidad antes de registrar su cambio de estado.");
        if (!calculation.PersonIsActive)
            throw new InvalidOperationException("El alcance del cambio debe capturarse cuando las fuentes de la Identidad todavía pueden evaluarse.");
        var scope = await new PolicyAccessReconciliationScopeMaterializer(db).MaterializeAsync(new(
            calculation.Roles.Where(x => x.Expected).Select(x => x.AccessId).ToArray(), [],
            calculation.Permissions.Where(x => x.Expected).Select(x => x.AccessId).ToArray()), cancellationToken);
        return scope with
        {
            ReconcileRemovedTargets = !activate,
            ReconcileAccountSelection = activate,
            GrantTechnicalRoleIds = activate ? scope.TechnicalRoleIds : [],
            GrantTechnicalPermissionIds = activate ? scope.TechnicalPermissionIds : [],
            RemovedTechnicalRoleIds = activate ? [] : scope.TechnicalRoleIds,
            RemovedTechnicalPermissionIds = activate ? [] : scope.TechnicalPermissionIds
        };
    }

    public async Task CaptureAsync(ExecutionQueueItem queue, long personId,
        PolicyAccessReconciliationScope scope, CancellationToken cancellationToken)
    {
        if (queue.EntityId != personId || PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson) is not null)
            throw new InvalidOperationException("El cambio de Identidad no permite reemplazar su alcance original.");
        queue.ResultJson = new PolicyAccessReconciliationCheckpoint(queue.EntityType, personId,
            new Dictionary<long, PolicyAccessReconciliationScope> { [personId] = scope }).Write(queue.ResultJson);
        if (queue.OperationType == ExecutionOperationTypes.Activate)
            await TemporalAccessDestinationBinding.CaptureAsync(db, queue, cancellationToken);
        else
            await db.SaveChangesAsync(cancellationToken);
    }
}
