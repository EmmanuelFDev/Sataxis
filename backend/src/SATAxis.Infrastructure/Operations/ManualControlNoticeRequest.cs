using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

// Intención durable, sin entrega personal. La pausa se comunica al confirmarse,
// no al solicitarla, y su identidad no depende del log técnico ni de una fecha.
internal static class ManualControlNoticeRequest
{
    internal const string SourceType = "WorkerControl";
    internal const string PauseKind = "ManualPauseRequested";
    internal const string ResumeKind = "ManualResumeRequested";

    internal static void Add(SataxisDbContext db, ExecutionQueueItem item, Guid commandId, bool resume)
    {
        if (NotificationPublicationScope.IsSuppressed) return;
        db.NotificationOccurrences.Add(new NotificationOccurrence
        {
            EventKey = $"manualcontrol:{commandId:D}:{item.PublicId:D}:{(resume ? "resume" : "pause")}",
            Kind = resume ? ResumeKind : PauseKind, SourceType = SourceType, SourceId = commandId,
            ExecutionId = item.PublicId, ResourceType = nameof(ExecutionQueueItem), ResourceId = item.PublicId,
            Title = resume ? "Solicitud interna de reanudación" : "Solicitud interna de pausa",
            Summary = "Intención interna de control; su confirmación conserva un aviso independiente.",
            Severity = "Information", PermissionModule = "access-change-tasks", OccurredAt = DateTimeOffset.UtcNow
        });
    }

    internal static async Task<NotificationOccurrence?> ReadAsync(SataxisDbContext db, Guid itemId, bool resume, CancellationToken ct)
    {
        var kind = resume ? ResumeKind : PauseKind;
        // Local no garantiza orden cronológico y puede conservar intenciones de
        // órdenes anteriores. La orden todavía sin guardar tiene prioridad; para
        // un reconocimiento posterior se lee la última identidad persistida.
        var local = db.ChangeTracker.Entries<NotificationOccurrence>()
            .Where(entry => entry.State == EntityState.Added).Select(entry => entry.Entity)
            .SingleOrDefault(row => row.SourceType == SourceType && row.ExecutionId == itemId && row.Kind == kind);
        return local ?? await db.NotificationOccurrences.AsNoTracking().Where(row => row.SourceType == SourceType
                && row.ExecutionId == itemId && row.Kind == kind)
            .OrderByDescending(row => row.Id).FirstOrDefaultAsync(ct);
    }
}
