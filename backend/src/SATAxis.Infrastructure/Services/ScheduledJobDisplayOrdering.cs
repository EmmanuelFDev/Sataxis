using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;
using SATAxis.Infrastructure.Data;
using SATAxis.Infrastructure.Persistence;

namespace SATAxis.Infrastructure.Services;

internal static class ScheduledJobDisplayOrdering
{
    internal static IQueryable<CatalogDeletionDisplayQuery.PendingChange> PendingDeletions(SataxisDbContext db) =>
        CatalogDeletionDisplayQuery.Pending(db, ModelActionExecutionPolicies.ScheduledJobEntityType);

    internal static IQueryable<ScheduledJob> Apply(
        IQueryable<ScheduledJob> query, SataxisDbContext db, string field, string? direction)
    {
        Expression<Func<ScheduledJob, string>> label;
        if (string.Equals(field, "scheduleType", StringComparison.OrdinalIgnoreCase))
        {
            label = x => x.ScheduleType == "Daily" ? "Diaria"
                : x.ScheduleType == "Hourly" ? "Por hora"
                : x.ScheduleType == "Once" ? "Una vez"
                : x.ScheduleType == "Weekly" ? "Semanal"
                : x.ScheduleType == "Monthly" ? "Mensual"
                : x.ScheduleType == "Quarterly" ? "Trimestral"
                : x.ScheduleType == "Cron" ? "Programación avanzada"
                : x.ScheduleType ?? "Manual";
        }
        else if (string.Equals(field, "module", StringComparison.OrdinalIgnoreCase))
        {
            label = x => x.Code == "CONNECTOR_READ_ALL" ? "Conectores y accesos efectivos"
                : x.Code == "IDENTITY_SOURCE_IMPORT" ? "Conectores y Identidades"
                : x.Code == "ACCESS_RECONCILIATION" || x.Code == "CERTIFICATION_EXECUTION" ? "Centro de certificación"
                : x.Code == "REPORT_GENERATION" ? "Reportes y auditoría"
                : x.Code == "EVIDENCE_RETENTION" ? "Auditoría y evidencias"
                : x.JobType == "ConnectorRead" ? "Conectores"
                : x.JobType == "IdentityImport" ? "Identidades"
                : x.JobType == "Reconciliation" || x.JobType == "Certification" ? "Centro de certificación"
                : x.JobType == "Report" ? "Reportes y auditoría"
                : x.JobType == "EvidenceRetention" ? "Auditoría y evidencias"
                : "Configuración";
        }
        else
        {
            var pending = PendingDeletions(db);
            label = x => pending.Any(task => task.EntityId == x.Id) ? "Eliminación pendiente"
                : !x.IsEnabled ? "Deshabilitado"
                : x.Status == "Idle" || x.Status == null ? "En espera"
                : x.Status == "Queued" ? "En cola"
                : x.Status == "Scheduled" ? "Programado"
                : x.Status == "Ready" ? "Listo para ejecutar"
                : x.Status == "Running" ? "En ejecución"
                : x.Status == "Completed" ? "Completado"
                : x.Status == "CompletedWithWarnings" ? "Completado con advertencias"
                : x.Status == "Failed" ? "Fallido"
                : x.Status == "Paused" ? "Pausado"
                : x.Status == "Disabled" ? "Deshabilitado"
                : x.Status == "Cancelled" ? "Cancelado"
                : x.Status == "Retry" ? "En reintento"
                : x.Status;
        }

        var missing = Expression.Lambda<Func<ScheduledJob, bool>>(
            Expression.OrElse(Expression.Equal(label.Body, Expression.Constant(null, typeof(string))),
                Expression.Equal(label.Body, Expression.Constant(string.Empty))), label.Parameters);
        var ordered = query.OrderBy(missing);
        return (string.Equals(direction, "desc", StringComparison.OrdinalIgnoreCase)
            ? ordered.ThenByDescending(label) : ordered.ThenBy(label)).ThenBy(x => x.Id);
    }
}
