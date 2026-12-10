using Microsoft.EntityFrameworkCore;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Operations;

internal static class OperationFinalNotice
{
    internal static async Task LockAsync(SataxisDbContext db, Guid operationId, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
            await RegistrationSqlLock.AcquireAsync(db, "SATAxis.OperationFinalNotice:" + operationId.ToString("D"), ct);
    }

    // Incluye las claves históricas, aunque contuvieran fechas o versiones variables.
    // Sólo una recuperación completa puede agregar un éxito después del primer final.
    internal static async Task<bool> CanPublishAsync(SataxisDbContext db, Guid operationId,
        string outcome, bool warnings, CancellationToken ct)
    {
        await LockAsync(db, operationId, ct);
        var notices = await db.NotificationOccurrences.AsNoTracking().Where(x => x.SourceId == operationId
            && (x.Kind == "ProcessResult" || x.Kind == "ConnectorFailure" || x.Kind == "ConnectorRecovery"
                || x.Kind == SATAxis.Application.Notifications.OrganizationalNoticeContext.Kind
                    && (x.EventKey.Contains(":result:") || x.EventKey.Contains(":unapplied:") || x.EventKey.Contains(":applied:"))))
            .ToListAsync(ct);
        notices.AddRange(db.NotificationOccurrences.Local.Where(x => x.SourceId == operationId
            && (x.Kind is "ProcessResult" or "ConnectorFailure" or "ConnectorRecovery"
                || x.Kind == SATAxis.Application.Notifications.OrganizationalNoticeContext.Kind
                    && (x.EventKey.Contains(":result:", StringComparison.Ordinal) || x.EventKey.Contains(":unapplied:", StringComparison.Ordinal) || x.EventKey.Contains(":applied:", StringComparison.Ordinal)))));
        // Verificación humana y anotaciones de certificación son hechos independientes.
        notices.RemoveAll(x => x.EventKey.Contains(":verified:", StringComparison.Ordinal)
            || x.EventKey.Contains(":annotation:", StringComparison.Ordinal));
        return notices.Count == 0 || outcome == "Completed" && !warnings
            && notices.All(x => x.Severity == "Error");
    }
}
