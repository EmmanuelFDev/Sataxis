using System.Data;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Abstractions;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Batch;
using SATAxis.Infrastructure.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private Task<ExecutionQueueItemDto> EnqueueFormalRelationshipRemovalAsync(EnqueueExecutionRequest request, CancellationToken ct)
        => SataxisEfTransaction.ExecuteAsync(_db, async token =>
        {
            if (_currentSysUser is null || _audit is null || request.InternalEntityId is not > 0
                || ResolveOperationType(request.JobType, request.OperationType) != ExecutionOperationTypes.Delete
                || request.InternalParentExecutionQueueItemId.HasValue)
                throw new InvalidOperationException("El retiro formal requiere una relación resuelta, solicitante, auditoría y una operación de baja independiente.");
            using var document = JsonDocument.Parse(request.PayloadJson);
            var payload = document.RootElement;
            if (payload.TryGetProperty("execute", out var execute) && !execute.GetBoolean()
                || payload.TryGetProperty("dryRun", out var dryRun) && dryRun.GetBoolean())
                return await EnqueueCoreAsync(request, token);
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, token);
            var entityId = request.InternalEntityId.Value;
            if (await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().AnyAsync(x => !x.IsDeleted
                && x.EntityType == request.EntityType && x.EntityId == entityId
                && (x.Status == ExecutionQueueStatuses.Queued || x.Status == ExecutionQueueStatuses.Paused
                    || x.Status == ExecutionQueueStatuses.Scheduled || x.Status == ExecutionQueueStatuses.Retry
                    || x.Status == ExecutionQueueStatuses.Running || x.Status == ExecutionQueueStatuses.Failed), token))
                throw new InvalidOperationException("La relación ya tiene una propuesta pendiente o fallida; resuelva esa tarea antes de retirarla.");
            JsonObject before;
            IReadOnlyList<long> people;
            if (request.EntityType == nameof(PositionLaborRole))
            {
                var row = await _db.PositionLaborRoles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == entityId, token)
                    ?? throw new InvalidOperationException("La relación de Rol Laboral de la Posición no está disponible.");
                before = FormalOrganizationRelationshipLifecycleService.DeletionSnapshot(row, FormalOrganizationRelationshipLifecycleService.Snapshot);
                people = (await new AccessImpactPopulationQuery(_db).GetForPositionByInternalIdAsync(row.PositionId, token))?.PersonIds ?? [];
            }
            else
            {
                var row = await _db.OrganizationUnitPositionLaborRoles.AsNoTracking().SingleOrDefaultAsync(x => x.Id == entityId, token)
                    ?? throw new InvalidOperationException("La relación contextual de Rol Laboral no está disponible.");
                before = FormalOrganizationRelationshipLifecycleService.DeletionSnapshot(row, FormalOrganizationRelationshipLifecycleService.Snapshot);
                people = (await new AccessImpactPopulationQuery(_db).GetForOrganizationUnitPositionByInternalIdAsync(row.OrganizationUnitPositionId, token))?.PersonIds ?? [];
            }
            var reason = payload.TryGetProperty("reason", out var value) ? value.GetString() : "Retiro formal desde la cola";
            var response = await new AccessChangeTaskApplicationService(_db, _currentSysUser, audit: _audit).PrepareEntityAsync(
                new(request.EntityType!, entityId, ExecutionQueueTypes.FormalOrganizationLifecycle, ExecutionOperationTypes.Delete,
                    "Retirar relación de Rol Laboral", reason, before.ToJsonString(), before.ToJsonString(), people,
                    BaseRowVersion: before["RowVersion"]!.GetValue<string>(),
                    Resources: request.Resources?.Select(x => new AccessChangeExecutionResource(x.ResourceKey, x.SafeDescription)).ToArray(),
                    AvailableAt: request.AvailableAt), token);
            if ((int)response.Status >= 400 || response.Value is not AccessChangeTaskDto task)
                throw new InvalidOperationException("No se pudo registrar el retiro gobernado; la relación se conservó.");
            return ToDto(await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().SingleAsync(x => x.PublicId == task.Id, token));
        }, ct, IsolationLevel.Serializable);
}
