using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    private async Task<AccessImpactResultDto?> ContinueAppliedLaborRoleAsync(long personId, long roleId, AccessImpactRequest request, CancellationToken ct)
    {
        var queue = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == request.InternalOriginExecutionQueueItemId && !x.IsDeleted, ct);
        if (queue is null || queue.JobType != ExecutionQueueTypes.LaborRoleAssignment || queue.Status != ExecutionQueueStatuses.Running
            || queue.CancelRequested)
            throw new InvalidOperationException("El reintento no conserva un trabajo de asignación en ejecución.");
        var intent = JsonSerializer.Deserialize<AdditionalLaborRoleQueueIntent>(queue.PayloadJson, PersonDefinitionModelCommand.Json);
        if (intent is null || intent.PersonId != personId || intent.LaborRoleId != roleId)
            throw new InvalidOperationException("El reintento no corresponde a la Identidad y al Rol Laboral del trabajo original.");
        var now = DateTimeOffset.UtcNow;
        var count = await _db.PersonAdditionalLaborRoleAssignments.CountAsync(x => x.PersonId == personId && x.LaborRoleId == roleId
            && (x.Status == "Active" || x.Status == "Activo" || x.Status == "")
            && (!x.ValidFrom.HasValue || x.ValidFrom <= now) && (!x.ValidTo.HasValue || x.ValidTo > now), ct);
        if (count != 1)
            throw new InvalidOperationException("La continuación técnica necesita una única asignación ya efectiva. Solicite el alta o corrija sus vigencias desde la Identidad.");
        var checkpoint = PolicyAccessReconciliationCheckpoint.Read(queue.ResultJson);
        if (checkpoint is null || checkpoint.EntityType != queue.EntityType || checkpoint.EntityId != queue.EntityId
            || !checkpoint.PersonScopes.TryGetValue(personId, out var scope))
            throw new InvalidOperationException("El trabajo original no conserva sus destinos técnicos; no puede ampliar el alcance al reintentarlo.");
        var recipients = _applicationConnectorAccountRecipientAccess
            ?? throw new InvalidOperationException("El servicio de Cuentas receptoras es obligatorio para continuar los accesos de la asignación aplicada.");
        var result = await recipients.ReconcilePolicyAccountsByInternalIdAsync(personId, request.Reason, ct,
            internalOriginExecutionQueueItemId: queue.Id, reconciliationScope: scope);
        await _audit.WriteAsync("ContinueAppliedLaborRoleAccess", nameof(Person),
            await _db.Persons.Where(x => x.Id == personId).Select(x => (Guid?)x.PublicId).SingleAsync(ct),
            newValues: new { TaskId = queue.PublicId, result.GeneratedTasks }, cancellationToken: ct,
            message: "Se continuaron los accesos del Rol ya aplicado con los destinos originales; no se modificó la asignación.");
        return BuildResult(true, result.Message, [], new Dictionary<string, object?> { ["generatedTasks"] = result.GeneratedTasks })
            with { Reconciliation = result };
    }
}
