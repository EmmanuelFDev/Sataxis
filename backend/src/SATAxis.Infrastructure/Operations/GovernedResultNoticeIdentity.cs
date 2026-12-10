using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;

namespace SATAxis.Infrastructure.Operations;

/// <summary>Un éxito pertenece a su solicitud causal; intentos internos o evidencia posterior no lo reabren.</summary>
internal static class GovernedResultNoticeIdentity
{
    internal static string CompletedKey(ExecutionQueueItem task) =>
        $"governedresult:{task.PublicId:D}:completed";

    internal static bool IsCompletedOperation(NotificationOccurrence notice, ExecutionQueueItem task) =>
        notice.Kind == "ProcessResult" && notice.SourceType == "Model" && notice.SourceId == task.PublicId
        && (notice.EventKey == CompletedKey(task)
            || notice.EventKey.StartsWith($"governedresult:{task.PublicId:D}:", StringComparison.Ordinal)
                && notice.Severity == "Success");

    internal static async Task<bool> WasCompletedAsync(SataxisDbContext db, ExecutionQueueItem task, CancellationToken ct)
    {
        if (db.NotificationOccurrences.Local.Any(notice => IsCompletedOperation(notice, task))) return true;
        var key = CompletedKey(task);
        var prefix = $"governedresult:{task.PublicId:D}:";
        return await db.NotificationOccurrences.AnyAsync(notice => notice.Kind == "ProcessResult"
            && notice.SourceType == "Model" && notice.SourceId == task.PublicId
            && (notice.EventKey == key || notice.EventKey.StartsWith(prefix)
                && notice.Severity == "Success"), ct);
    }
}
