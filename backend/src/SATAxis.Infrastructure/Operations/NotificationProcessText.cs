using SATAxis.Application.Operations;
using SATAxis.Application.Notifications;
using SATAxis.Domain.Entities;

namespace SATAxis.Infrastructure.Operations;

internal static class NotificationProcessText
{
    internal const string RemovedExplanation = "Se conservan las reservas, la evidencia y las verificaciones que requieran recuperación segura; este resultado no revierte el cambio ni acredita efectos externos correctos.";

    internal static bool Applies(NotificationOccurrence notice) =>
        (notice.Kind is "ProcessStarted" or "ProcessResult")
            && (notice.SourceType is "Catalog" or "Model" or "Execution" or "ConnectorProcess")
        || notice.Kind == OrganizationalNoticeContext.Kind;

    internal static string Summary(NotificationOccurrence notice, ExecutionQueueItem? origin, NotificationEventStateDto state)
    {
        if (state.ChangedAt.HasValue) state=NotificationEventStateQuery.HistoricalState(notice);
        var warnings=state.Code=="Warning" || state.Severity=="Warning" && state.Code=="Completed";
        if (notice.Kind == OrganizationalNoticeContext.Kind)
        {
            if (!notice.EventKey.Contains(":effective",StringComparison.Ordinal)
                && !notice.EventKey.Contains(":result:",StringComparison.Ordinal)) return notice.Title;
            return ForChange(notice.ResourceType, null, notice.Reference,
                !notice.EventKey.Contains(":result:",StringComparison.Ordinal),state.Code,warnings);
        }
        return ForChange(notice.ResourceType, origin?.OperationType, notice.Reference,
            notice.Kind == "ProcessStarted", state.Code, warnings,
            notice.SourceType==CatalogModelNotice.SourceType && CatalogModelNotice.IsCatalog(notice));
    }

    internal static string ForChange(string resourceType, string? operation, string name, bool started,
        string? outcome, bool warnings, bool applied = true)
    {
        var result = outcome switch
        {
            "Failed" => "finalizó con errores.", "Rejected" => "finalizó con tareas rechazadas.",
            "Cancelled" => "finalizó con tareas canceladas.",
            _ when warnings => "finalizó con advertencias.", _ => "finalizó."
        };
        if (applied && resourceType == nameof(Person) && operation is ExecutionOperationTypes.Activate or ExecutionOperationTypes.Deactivate)
            return $"{name} quedó {(operation == ExecutionOperationTypes.Activate ? "activa" : "inactiva")}"
                + (started ? ". Comenzó la revisión de sus accesos." : " y la revisión de sus accesos " + result);
        if (operation == ExecutionOperationTypes.SynchronizeAccess)
            return started ? "Comenzó la sincronización de accesos." : "La sincronización de accesos " + result;
        return started ? applied ? "El cambio se aplicó. Comenzó la revisión de sus accesos." : "El proceso comenzó."
            : applied ? outcome == "Completed" && !warnings ? "El cambio se aplicó." : "El cambio se aplicó. La revisión de accesos " + result
            : "El proceso " + result;
    }

    internal static string? Details(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var cleaned = value.Replace(RemovedExplanation, "", StringComparison.Ordinal).Trim();
        return cleaned.Length == 0 ? null : cleaned;
    }

    internal static string? WithoutObsoleteCancellation(NotificationOccurrence notice)
    {
        const string suffix=" con cancelaciones";
        var index=notice.Title.LastIndexOf(suffix,StringComparison.Ordinal);
        if(index<0) return null;
        var prefix=notice.Title[..index];
        if(!prefix.EndsWith("finalizada",StringComparison.Ordinal) && !prefix.EndsWith("finalizado",StringComparison.Ordinal)) return null;
        if(index+suffix.Length==notice.Title.Length) return prefix;
        var current = NotificationEventTitles.Reference(prefix + suffix, notice.Reference);
        var reference = NotificationEventTitles.Text(notice.Reference, 180);
        string HistoricalReference(string title, string separator, string closing = "")
            => string.IsNullOrWhiteSpace(reference) ? title
                : NotificationEventTitles.Text(title, NotificationEventTitles.MaximumLength - separator.Length - closing.Length - reference.Length)
                    + separator + reference + closing;
        var colon = HistoricalReference(prefix + suffix, ": ");
        var hyphen = HistoricalReference(prefix + suffix, " - ");
        var dash = HistoricalReference(prefix + suffix, " — ");
        if (notice.Title == current) return NotificationEventTitles.Reference(prefix, notice.Reference);
        if (notice.Title == colon) return HistoricalReference(prefix, ": ");
        if (notice.Title == hyphen) return HistoricalReference(prefix, " - ");
        if (notice.Title == dash) return HistoricalReference(prefix, " — ");
        return null;
    }
}
