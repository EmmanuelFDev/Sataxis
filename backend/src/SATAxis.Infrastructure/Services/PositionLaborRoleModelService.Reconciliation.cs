using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class PositionLaborRoleModelService
{
    private async Task<IReadOnlyList<long>> ConfirmPositionReconciliationAsync(ExecutionQueueItem task, CancellationToken ct)
    {
        var populations = new ModelPopulationReconciliationCheckpointService(_db);
        var (_, snapshot) = await populations.ReadCommandAsync(task.Id, nameof(Position), task.EntityId!.Value, ct);
        var command = await GovernedCommandApplicationCheckpoint.ReadAsync(_db, task.Id, nameof(Position), task.EntityId.Value,
            ExecutionQueueTypes.PositionModelApplication, snapshot.AfterJson, [ExecutionOperationTypes.UpdateAttributes], ct);
        command.RequireOperations([ExecutionOperationTypes.UpdateAttributes]);
        if (command.Applied) return ModelPopulationReconciliationCheckpointService.RequireAppliedScope(task, snapshot).PersonScopes.Keys.Order().ToArray();
        var position = await _db.Positions.AsNoTracking().SingleAsync(x => x.Id == task.EntityId, ct);
        if (position.Status == "Pending") throw new InvalidOperationException("La Posición no tiene un modelo efectivo para reconciliar.");
        // No se escribe Posición: un cambio descriptivo o de configuración no invalida una conciliación con los mismos destinos.
        await populations.ResolveAsync(task, snapshot, ct);
        var people = ModelPopulationReconciliationCheckpointService.RequireAppliedScope(task, snapshot).PersonScopes.Keys.Order().ToArray();
        await command.CompleteAsync(_db, people, ct);
        await _audit.WriteAsync("ConfirmPositionReconciliation", nameof(Position), position.PublicId, JsonNode.Parse(snapshot.BeforeJson),
            new { Definition = JsonNode.Parse(snapshot.AfterJson), People = people, CurrentVersion = Convert.ToBase64String(position.RowVersion) },
            cancellationToken: ct, module: "Organización formal", category: "Modelo de acceso",
            message: "Se confirmó la población y el alcance del modelo vigente de Posición; no se modificaron atributos ni relaciones.");
        return people;
    }
}
