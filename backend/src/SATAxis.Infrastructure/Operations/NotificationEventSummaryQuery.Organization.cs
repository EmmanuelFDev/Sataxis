using SATAxis.Application.Notifications;
using SATAxis.Application.Operations;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal sealed partial class NotificationEventSummaryQuery
{
    internal static NotificationEventSummaryDto OrganizationalSummary(NotificationOccurrence source, ExecutionQueueItem? task,
        OrganizationalNoticeContext? captured = null)
    {
        var applied = captured ?? (task is null ? null : OrganizationalNoticeMetadata.Read(task));
        var context = applied ?? (task is null ? null : OrganizationalNoticeMetadata.ReadProposal(task));
        var facts = new List<NotificationEventFactDto>();
        if (context is not null)
        {
            facts.Add(new("Modalidad", context.Automatic ? "Automático" : "Manual"));
            if (context.Origin is { } origin) facts.Add(new("Origen", $"{origin.UnitName} / {origin.PositionName}"));
            if (context.Destination is { } target) facts.Add(new(context.Action == "Close" && context.MovementId.HasValue
                ? "Retorno previsto cancelado" : context.IsCancellation ? "Ámbito relacionado" : "Destino", $"{target.UnitName} / {target.PositionName}"));
            facts.Add(new(applied is null ? "Fecha de solicitud" : "Fecha efectiva", context.EffectiveAt.ToString("O"), "DateTime"));
            if (applied is not null && context.Action is "CancelReturn" or "CancelClosure")
            {
                facts.Add(context.RestoredValidTo.HasValue
                    ? new("Fin restablecido", context.RestoredValidTo.Value.ToString("O"), "DateTime")
                    : new("Vigencia restablecida", "Sin fin programado"));
                if (context.RestoredReturnAt.HasValue) facts.Add(new("Retorno restablecido", context.RestoredReturnAt.Value.ToString("O"), "DateTime"));
            }
        }
        var outcome = source.EventKey.Contains(":result:", StringComparison.Ordinal) ? OrganizationalNoticeMetadata.ResultOutcome(source) switch
        {
            ExecutionQueueStatuses.Failed => "Finalizado con errores",
            ExecutionQueueStatuses.Rejected => "Rechazado",
            ExecutionQueueStatuses.Cancelled => "Cancelado",
            _ => source.Severity == "Warning" ? "Finalizado con advertencias" : "Finalizado correctamente"
        } : source.Severity == "Error" ? "Con errores" : source.EventKey.Contains(":attention:", StringComparison.Ordinal) ? "Requiere atención" : "";
        return new(context?.Label ?? source.Title, context?.PersonName ?? source.Reference, facts, Outcome: outcome);
    }
}
