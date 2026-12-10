using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Common;
using SATAxis.Application.Operations;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

public sealed partial class TechnicalCatalogLifecycleService
{
    private async Task WriteTechnicalDeletionAuditAsync(string action, Guid publicId, string entityType,
        object? oldValues, object? newValues, string message, long? executionQueueItemId, CancellationToken ct)
    {
        if (executionQueueItemId.HasValue)
        {
            var task = await ExecutionQueueDependencyQuery.ReadCommitted(_db).AsNoTracking().IgnoreQueryFilters()
                .Where(item => item.Id == executionQueueItemId.Value)
                .Select(item => new { item.PublicId, item.PayloadJson }).SingleAsync(ct);
            var context = OperationReasonContextStorage.ReadReused(task.PayloadJson, task.PublicId);
            if (context is not null)
            {
                using var payload = JsonDocument.Parse(task.PayloadJson);
                var reason = payload.RootElement.TryGetProperty("reason", out var saved) && saved.ValueKind == JsonValueKind.String
                    ? saved.GetString() ?? string.Empty : string.Empty;
                await _audit.WriteOperationReasonAsync(action, entityType, publicId, oldValues, newValues,
                    reason, context, ct, module: "IAM", category: "Catálogo técnico", message: message);
                return;
            }
            throw new InvalidOperationException("La tarea no conserva la procedencia del Motivo de la baja técnica.");
        }
        await WriteAuditAsync(action, publicId, entityType, oldValues, newValues, message, ct);
    }

    private Task<UseCaseResponse> GuardTechnicalDefinitionDeleteAsync(Guid id, bool role, CancellationToken cancellationToken, string? operationReason)
        => SataxisEfTransaction.ExecuteAsync(_db, async ct =>
        {
            await ExecutionQueueModelRegistration.AcquireRegistrationLockAsync(_db, ct);
            var applicationId = role
                ? await _db.TechnicalRoles.Where(x => x.PublicId == id).Select(x => x.BusinessApplicationId).SingleOrDefaultAsync(ct)
                : await _db.TechnicalPermissions.Where(x => x.PublicId == id).Select(x => (long?)x.BusinessApplicationId).SingleOrDefaultAsync(ct);
            if (applicationId.HasValue) await BusinessApplicationPendingChanges.RequireAvailableAsync(_db, applicationId.Value, ct);
            return role ? await PrepareGovernedTechnicalRoleDeleteAsync(id, ct, operationReason)
                : await PrepareGovernedTechnicalPermissionDeleteAsync(id, ct, operationReason);
        }, cancellationToken, IsolationLevel.Serializable);

    private async Task<UseCaseResponse> DeleteTechnicalRoleInDefinitionAsync(Guid id, BusinessApplicationDefinitionExecution scope, CancellationToken ct)
    {
        var entity = await _db.TechnicalRoles.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id
            && x.BusinessApplication != null && x.BusinessApplication.PublicId == scope.ApplicationId, ct)
            ?? throw new InvalidOperationException("El Rol que debe retirarse no pertenece a la definición aprobada.");
        return await ApplyDeleteTechnicalRoleAsync(entity.Id, scope.TaskId, ct);
    }
    private async Task<UseCaseResponse> DeleteTechnicalPermissionInDefinitionAsync(Guid id, BusinessApplicationDefinitionExecution scope, CancellationToken ct)
    {
        var entity = await _db.TechnicalPermissions.AsNoTracking().SingleOrDefaultAsync(x => x.PublicId == id
            && x.BusinessApplication != null && x.BusinessApplication.PublicId == scope.ApplicationId, ct)
            ?? throw new InvalidOperationException("El Permiso que debe retirarse no pertenece a la definición aprobada.");
        return await ApplyDeleteTechnicalPermissionAsync(entity.Id, scope.TaskId, ct);
    }
}
