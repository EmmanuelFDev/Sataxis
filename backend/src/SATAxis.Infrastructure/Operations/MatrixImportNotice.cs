using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

/// <summary>La confirmación atómica conserva su intento real, incluso si se revierte.</summary>
internal static class MatrixImportNotice
{
    internal sealed record Attempt(Guid Id, Guid MatrixId, string Name, DateTimeOffset StartedAt, Dictionary<long, string> Recipients);

    internal static async Task<Attempt?> BeginAsync(SataxisDbContext db, SecurityMatrix matrix, CancellationToken ct)
    {
        if (NotificationPublicationScope.IsSuppressed) return null;
        var recipients = await CatalogResponsibilityNotice.RecipientsAsync(db, null,
            await CatalogResponsibilityNotice.ReadAsync(db, matrix, ct), ct);
        if (db.CurrentActorId.HasValue) CatalogResponsibilityNotice.Merge(recipients, new() { [db.CurrentActorId.Value] = "Solicitante de la importación de Matriz" });
        var attempt = new Attempt(Guid.NewGuid(), matrix.PublicId, matrix.Name, DateTimeOffset.UtcNow, recipients);
        await PublishAsync(db, attempt, "started", ct);
        return attempt;
    }

    internal static Task FinishAsync(SataxisDbContext db, Attempt attempt, CancellationToken ct) => PublishAsync(db, attempt, "Completed", ct);

    internal static Task FailedAsync(SataxisDbContext db, Attempt attempt, bool cancelled)
        => SataxisEfTransaction.ExecuteAsync(db, async ct =>
        {
            await PublishAsync(db, attempt, "started", ct);
            await PublishAsync(db, attempt, cancelled ? "Cancelled" : "Failed", ct);
            await db.SaveChangesAsync(ct);
        }, CancellationToken.None);

    private static async Task PublishAsync(SataxisDbContext db, Attempt attempt, string outcome, CancellationToken ct)
    {
        var started = outcome == "started";
        var completed = outcome == "Completed";
        if (!started && !await OperationFinalNotice.CanPublishAsync(db, attempt.Id, outcome, false, ct)) return;
        await new NotificationPublisher(db).PublishAsync(new NotificationOccurrence
        {
            SourceType = CatalogModelNotice.SourceType, SourceId = attempt.Id,
            EventKey = $"catalog:{attempt.Id:D}:" + (started ? "started" : "result:" + outcome + ":1"),
            Kind = started ? "ProcessStarted" : "ProcessResult", ResourceType = nameof(SecurityMatrix), ResourceId = attempt.MatrixId,
            Reference = attempt.Name, PermissionModule = "security-matrices", OccurredAt = started ? attempt.StartedAt : DateTimeOffset.UtcNow,
            Title = "Importación de Matriz " + (started ? "iniciada" : completed ? "confirmada" : outcome == "Cancelled" ? "cancelada" : "finalizada con errores"),
            Summary = attempt.Name + ". " + (started ? "Comenzó la confirmación de las filas validadas. Todavía no acredita una nueva versión."
                : completed ? "Se confirmó la importación y su versión cargada. Su publicación y los accesos físicos conservan operaciones independientes."
                : "La confirmación no se aplicó. La Matriz y sus versiones conservan su estado anterior; consultá el origen para revisar el intento."),
            Severity = started ? "Information" : completed ? "Success" : outcome == "Cancelled" ? "Warning" : "Error"
        }, attempt.Recipients.Keys, "Participante de la importación", ct, attempt.Recipients);
    }
}
