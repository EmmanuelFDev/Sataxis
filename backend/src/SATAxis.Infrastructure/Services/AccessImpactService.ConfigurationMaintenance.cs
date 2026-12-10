using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

public sealed partial class AccessImpactService
{
    private static string ObservationConfigurationVersion(Connector connector)
        => Convert.ToBase64String(connector.RowVersion) + ":" + Convert.ToBase64String(connector.TechnicalConnection.RowVersion);

    private async Task<string> ReadObservationConfigurationVersionAsync(long connectorId, CancellationToken ct)
    {
        var connector = await _db.Connectors.AsNoTracking().Include(x => x.TechnicalConnection)
            .SingleAsync(x => x.Id == connectorId, ct);
        var operations = await _db.ConnectorOperationConfigurations.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.ConnectorId == connectorId).OrderBy(x => x.Id).Select(x => new { x.Id, x.RowVersion }).ToArrayAsync(ct);
        var parameters = await _db.TechnicalConnectionParameters.AsNoTracking().IgnoreQueryFilters()
            .Where(x => x.TechnicalConnectionId == connector.TechnicalConnectionId).OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.RowVersion }).ToArrayAsync(ct);
        return JsonSerializer.Serialize(new { Configuration = ObservationConfigurationVersion(connector), operations, parameters });
    }

    private async Task RequireObservationConfigurationAsync(long connectorId, string version, CancellationToken ct)
    {
        if (await ReadObservationConfigurationVersionAsync(connectorId, ct) != version)
            throw new InvalidOperationException("La configuración cambió durante esta consulta. Vuelva a consultar con la configuración vigente; las aprobaciones y el historial se conservan.");
    }

    private async Task<string?> RefreshEffectiveOperationAsync(AccessRemediationTask task,
        (string Json, string Hash) current, CancellationToken ct)
    {
        current = OdbcOperationDestination.Preserve(task.EffectiveOperationSnapshotJson, current);
        if (task.EffectiveOperationHash == current.Hash) return null;
        var previousHash = task.EffectiveOperationHash;
        var sameIntent = AccessOperationAuthorization.HasSameIntent(task.EffectiveOperationSnapshotJson, current.Json);
        if (!sameIntent && task.RequiredApprovalCount > 0)
        {
            var contextual = await _db.ApprovalWorkflows.SingleOrDefaultAsync(x => x.SourceType == "Access"
                && x.SourceId == task.PublicId && x.IsCurrent && x.ResolutionJson != null, ct);
            if (contextual?.Resolution is { } resolution)
            {
                const string reason = "Cambió el acceso o su alcance aprobado. Retire la solicitud y presente una nueva.";
                contextual.Resolution = resolution with { BlockReason = reason };
                task.Status = AccessRemediationStatuses.Created;
                task.ErrorMessage = reason;
                return reason;
            }
        }
        task.EffectiveOperationHash = current.Hash;
        task.EffectiveOperationSnapshotJson = current.Json;
        var requiresApproval = !sameIntent && task.RequiredApprovalCount > 0;
        if (requiresApproval)
        {
            var workflow = await _db.ApprovalWorkflows.AsNoTracking().SingleOrDefaultAsync(x =>
                x.SourceType == "Access" && x.SourceId == task.PublicId && x.IsCurrent, ct);
            if (workflow is not null) task.ApprovalLevelsForNewWorkflow = workflow.Levels.ToList();
            await ApprovalWorkflowPersistence.SupersedeAsync(_db, "Access", task.PublicId, ct);
            foreach (var approval in await _db.AccessRemediationApprovals
                .Where(x => x.AccessRemediationTaskId == task.Id).ToListAsync(ct))
            {
                approval.IsDeleted = true;
                approval.DeletedAt = DateTimeOffset.UtcNow;
            }
            task.ApprovalCount = 0;
            task.WorkerDispatchMetadataJson = "{}";
            task.Status = AccessRemediationStatuses.PendingApproval;
        }
        await _audit.WriteAsync(!sameIntent ? "RemediationAccessIntentChanged" : "RemediationTechnicalConfigurationRefreshed",
            nameof(AccessRemediationTask), task.PublicId,
            oldValues: new { EffectiveOperationHash = previousHash },
            newValues: new { task.EffectiveOperationHash, AuthorizationPreserved = sameIntent, task.ApprovalCount },
            cancellationToken: ct,
            message: sameIntent
                ? "Se actualizó el plan técnico con la configuración vigente; se conservaron las aprobaciones de la misma intención de acceso."
                : requiresApproval ? "Cambió la intención del acceso; se solicitó una nueva aprobación."
                : "Se actualizó la definición de acceso sin aprobaciones requeridas.");
        return requiresApproval
            ? "Cambió el acceso o su alcance aprobado. La tarea requiere una nueva aprobación; una corrección técnica por sí sola no la invalida."
            : null;
    }
}
