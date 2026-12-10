using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

internal static class NotificationFollowUpQuery
{
    internal static async Task ApplyAsync(SataxisDbContext db, IReadOnlyCollection<NotificationOccurrence> occurrences,
        Dictionary<Guid, NotificationEventStateDto> result, CancellationToken ct)
    {
        var ids = occurrences.Select(x => x.Id).ToArray();
        var changes = await db.NotificationFollowUps.AsNoTracking().Where(x => ids.Contains(x.NotificationOccurrenceId))
            .OrderBy(x => x.OccurredAt).ThenBy(x => x.Id).ToListAsync(ct);
        foreach (var occurrence in occurrences)
        {
            var history = changes.Where(x => x.NotificationOccurrenceId == occurrence.Id).ToArray();
            var change = history.FirstOrDefault(x => x.IsFinal) ?? history.LastOrDefault();
            if (change is null) continue;
            var state = change.State switch
            {
                "RequirementResolved" => new NotificationEventStateDto("RequirementResolved", "Requisito de Cuenta cerrado", "Success", "La necesidad lógica quedó cerrada. Sus accesos conservan el resultado de la operación de origen."),
                "Reassigned" => new NotificationEventStateDto("Reassigned", "Intervención reasignada", "Information", "Esta intervención pasó a otro responsable. El requisito conserva su seguimiento y puede seguir pendiente."),
                "Retrying" => new NotificationEventStateDto("Retrying", "En reintento", "Information", "Se está reintentando la misma operación que originó este aviso."),
                "Recovered" => new("Recovered", "Recuperación confirmada", "Success", "Una ejecución vinculada confirmó la recuperación de este fallo. El error original se conserva."),
                "CompletedAfterRetry" => new("CompletedAfterRetry", "Completado tras reintento", "Success", "La misma operación terminó correctamente tras el fallo original. La verificación del acceso tiene su propio resultado."),
                "Verified" => new("Verified", "Verificado", "Success", "Se verificó el resultado del mismo ciclo de la solicitud de acceso."),
                "Cancelled" => new("Cancelled", "Cancelado", "Information", "Se canceló el seguimiento de esta operación; no acredita recuperación ni reversión de efectos externos."),
                "Rejected" => new("Rejected", "Rechazado", "Warning", "La operación terminó con un rechazo; no acredita recuperación ni reversión de efectos externos."),
                "Warning" => new("Warning", "Con advertencias", "Warning", "El reintento terminó con advertencias; no se acreditó la recuperación completa."),
                _ => new("Failed", "Error", "Error", "La misma operación volvió a fallar. Se conserva el diagnóstico original de este aviso.")
            };
            result[occurrence.PublicId] = state with { ChangedAt = change.OccurredAt, ResolutionEventId = change.EvidenceEventId };
        }
    }
}
