using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Services;

public sealed partial class ExecutionQueueService
{
    private async Task<(bool Blocked, bool Changed)> WaitForApplicationModelDependenciesAsync(
        ExecutionQueueItem item, DateTimeOffset now, CancellationToken ct)
    {
        if (!IsModelChangeJob(item.JobType)) return (false, false);
        using var payload = JsonDocument.Parse(item.PayloadJson);
        if (payload.RootElement.ValueKind != JsonValueKind.Object || !payload.RootElement.TryGetProperty("modelDependencyTaskIds", out var value)
            || value.ValueKind == JsonValueKind.Null) return (false, false);
        var dependencies = value.Deserialize<Guid[]>() ?? [];
        foreach (var publicId in dependencies)
        {
            var dependency = await _db.ExecutionQueueItems.AsNoTracking().IgnoreQueryFilters()
                .SingleOrDefaultAsync(x => x.PublicId == publicId && !x.IsDeleted, ct);
            if (dependency?.Status == ExecutionQueueStatuses.Completed) continue;
            var message = dependency is null
                ? "No se encontró una propuesta requerida por la composición. Revise los cambios de la Aplicación."
                : $"En espera de la propuesta {dependency.PublicId} requerida por la composición del Rol. Resuelva su aprobación o ejecución para continuar.";
            var changed = item.WaitingForExecutionQueueItemId != dependency?.Id || item.ProgressMessage != message
                || item.WaitingReasonCode != ExecutionQueueWaitingReasonCodes.ModelDependencyPending;
            if (changed)
            {
                item.WaitingForExecutionQueueItemId = dependency?.Id;
                item.WaitingForResource = "propuesta de acceso incluida";
                item.WaitingReasonCode = ExecutionQueueWaitingReasonCodes.ModelDependencyPending;
                item.ProgressMessage = message;
                item.LastProgressAt = now;
                await AddLogAsync(item.Id, "Information", message, "{}", ct);
            }
            return (true, changed);
        }
        return (false, false);
    }
}
